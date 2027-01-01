using Microsoft.EntityFrameworkCore;
using Minio;
using Minio.DataModel.Args;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using System.Security.Cryptography;

namespace ImageProcessing;

internal sealed class OrientationFiles(StudentDbContext db, IOssService store, OssOptions options, IConfiguration config)
{
    public async Task<string> SignAsync(ImageAttempt a, int seconds, CancellationToken ct)
    {
        if (!a.Key.StartsWith("uploads/originals/", StringComparison.Ordinal)) throw new IOException();
        var origin = new Uri(config["Orientation:S3Origin"] ?? $"{(options.InternalSecure ? "https" : "http")}://{options.InternalEndpoint}");
        using var signer = new MinioClient().WithEndpoint(origin.Authority)
            .WithCredentials(options.AccessKey,options.SecretKey).WithSSL(origin.Scheme == "https").WithRegion("us-east-1").Build();
        return await signer.PresignedGetObjectAsync(new PresignedGetObjectArgs()
            .WithBucket(options.BucketName).WithObject(a.Key).WithExpiry(seconds)).WaitAsync(ct);
    }

    public async Task<Guid> StageAsync(ImageAttempt a, OutputInfo output, byte[] bytes, CancellationToken ct)
    {
        var dims = GuardedImageDecoder.InspectDimensions(bytes);
        if (dims.Width != output.Width || dims.Height != output.Height || SharedOriginalStore.DetectMime(bytes) != output.MediaType)
            throw new IOException("Inconsistent output.");
        var file = Guid.NewGuid();
        var name = file.ToString("N") + (output.MediaType == "image/jpeg" ? ".jpg" : ".png");
        var key = "uploads/originals/" + name;
        // Unpublished files are already eligible for the existing delayed cleanup after a crash.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO image_file(file_id,image_id,object_key,content_sha256,mime_type,byte_length,width,height,retired_at)
            VALUES({file},{a.Id},{key},{output.Sha256},{output.MediaType},{bytes.Length},{output.Width},{output.Height},now())
            """, ct);
        if (await store.UploadAsync(bytes,name,output.MediaType,OssBucket.Uploads,"originals").WaitAsync(ct) != key)
            throw new IOException("Unexpected candidate key.");
        await store.ReadObjectAsync(key, async (stream, token) =>
        {
            var actual = await SharedOriginalStore.ReadBoundedAsync(stream,SharedOriginalStore.MaxBytes,token,bytes.Length);
            if (Convert.ToHexStringLower(SHA256.HashData(actual)) != output.Sha256) throw new IOException("Verification failed.");
        },ct);
        return file;
    }
}
