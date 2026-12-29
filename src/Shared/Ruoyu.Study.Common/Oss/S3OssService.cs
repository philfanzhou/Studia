using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Minio;
using Minio.DataModel.Args;

namespace Ruoyu.Study.Common.Oss;

public enum OssBucket
{
    Uploads,      // uploads/
    Mistakes,     // mistakes/
    Questions,    // questions/
    Documents,    // documents/
}

public interface IOssService
{
    Task<string> UploadAsync(Stream stream, string fileName, string contentType, OssBucket bucket = OssBucket.Uploads, string? folder = null);
    Task<string> UploadAsync(byte[] data, string fileName, string contentType, OssBucket bucket = OssBucket.Uploads, string? folder = null);
    Task<Stream> DownloadAsync(string objectPath);
    Task CopyObjectAsync(string sourcePath, string destPath);
    Task<bool> ObjectExistsAsync(string objectPath);
    Task<bool> DeleteAsync(string objectPath);
    // Idempotent cleanup: missing objects are successful; storage failures remain failures.
    Task<bool> DeleteIfExistsAsync(string objectPath) => DeleteAsync(objectPath);
    Task<int> DeleteManyAsync(IEnumerable<string> objectPaths);
    Task<string> GetPresignedUrlAsync(string objectPath, int expirySeconds = 3600);
    Task<List<OssObjectInfo>> ListObjectsAsync(string? prefix = null);
}

public class OssObjectInfo
{
    public string ObjectPath { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTimeOffset? LastModified { get; set; }
    public bool IsZombie { get; set; }
}

public interface IStreamingObjectReader
{
    Task<long?> GetLengthAsync(string objectPath, CancellationToken ct);
    Task ReadAsync(string objectPath, Func<Stream, CancellationToken, Task> consume, CancellationToken ct);
}

public static class ObjectReader
{
    public static async Task ReadObjectAsync(this IOssService storage, string key,
        Func<Stream, CancellationToken, Task> consume, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (storage is IStreamingObjectReader reader)
        {
            await reader.ReadAsync(key, consume, ct);
            return;
        }

        await using var source = await storage.DownloadAsync(key);
        await consume(source, ct);
    }
}

public class S3OssService : IOssService, IStreamingObjectReader
{
    private readonly bool _dedicatedBucket;
    private readonly IMinioClient _internalClient;
    private readonly IMinioClient _presignClient;
    private readonly string _bucketName;
    private readonly SemaphoreSlim? _downloads;
    private readonly PathPrefixValidator? _prefixValidator;
    private readonly Uri? _publicBaseUri;

    public S3OssService(OssOptions options, string[]? allowedPrefixes = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.DownloadConcurrency is int limit)
            _downloads = new SemaphoreSlim(limit, limit);
        _bucketName = options.BucketName;
        _dedicatedBucket = options.DedicatedBucket;
        _prefixValidator = allowedPrefixes != null ? new PathPrefixValidator(allowedPrefixes) : null;
        _internalClient = BuildClient(
            options.InternalEndpoint,
            options.AccessKey,
            options.SecretKey,
            options.InternalSecure);

        _publicBaseUri = ParsePublicBaseUri(options.PublicBaseUrl);
        _presignClient = _publicBaseUri == null
            ? _internalClient
            : BuildClient(
                _publicBaseUri.Authority,
                options.AccessKey,
                options.SecretKey,
                string.Equals(_publicBaseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
    }

    private static IMinioClient BuildClient(string endpoint, string accessKey, string secretKey, bool secure)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new ArgumentException("The S3 endpoint is required.", nameof(endpoint));
        }

        return new MinioClient()
            .WithEndpoint(endpoint)
            .WithCredentials(accessKey, secretKey)
            .WithSSL(secure)
            .Build();
    }

    public async Task<string> UploadAsync(Stream stream, string fileName, string contentType, OssBucket bucket = OssBucket.Uploads, string? folder = null)
    {
        var objectPath = GenerateObjectPath(fileName, bucket, folder);
        _prefixValidator?.ValidateWritePath(objectPath);

        await PutObjectAsync(objectPath, stream, contentType);

        return objectPath;
    }

    public async Task<string> UploadAsync(byte[] data, string fileName, string contentType, OssBucket bucket = OssBucket.Uploads, string? folder = null)
    {
        using var stream = new MemoryStream(data);
        return await UploadAsync(stream, fileName, contentType, bucket, folder);
    }

    public async Task<Stream> DownloadAsync(string objectPath)
    {
        var content = new MemoryStream();
        await ReadAsync(objectPath, (source, token) => source.CopyToAsync(content, token), CancellationToken.None);
        content.Position = 0;
        return content;
    }

    public async Task ReadAsync(string objectPath, Func<Stream, CancellationToken, Task> consume, CancellationToken ct)
    {
        var completed = false;
        var args = new GetObjectArgs().WithBucket(_bucketName).WithObject(objectPath)
            .WithCallbackStream(async (source, sdkToken) =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, sdkToken);
                await consume(source, linked.Token);
                completed = true;
            });
        if (_downloads != null) await _downloads.WaitAsync(ct);
        try { await _internalClient.GetObjectAsync(args, ct); }
        finally { _downloads?.Release(); }
        ct.ThrowIfCancellationRequested();
        if (!completed) throw new IOException("Object transfer did not complete.");
    }

    public async Task CopyObjectAsync(string sourcePath, string destPath)
    {
        _prefixValidator?.ValidateWritePath(destPath);
        // Staging keys are immutable. SeaweedFS can retain source metadata on a server-side
        // copy, so only use it when the original already has the required type.
        var stat = await _internalClient.StatObjectAsync(
            new StatObjectArgs().WithBucket(_bucketName).WithObject(sourcePath));
        if (string.Equals(stat.ContentType, "image/jpeg", StringComparison.OrdinalIgnoreCase))
        {
            var source = new CopySourceObjectArgs().WithBucket(_bucketName).WithObject(sourcePath);
            var copy = new CopyObjectArgs().WithBucket(_bucketName).WithObject(destPath)
                .WithCopyObjectSource(source);
            await _internalClient.CopyObjectAsync(copy);
            return;
        }

        await ReadAsync(sourcePath, async (stream, ct) =>
        {
            var put = new PutObjectArgs().WithBucket(_bucketName).WithObject(destPath)
                .WithStreamData(stream).WithObjectSize(stat.Size).WithContentType("image/jpeg");
            await _internalClient.PutObjectAsync(put, ct);
        }, CancellationToken.None);
    }

    public async Task<bool> ObjectExistsAsync(string objectPath) =>
        await GetLengthAsync(objectPath, CancellationToken.None) is not null;

    public Task<long?> GetLengthAsync(string objectPath, CancellationToken ct) =>
        ProbeLengthAsync(_internalClient, _bucketName, objectPath, ct);

    internal static async Task<long?> ProbeLengthAsync(IMinioClient client, string bucket, string objectPath, CancellationToken ct)
    {
        try
        {
            var statArgs = new StatObjectArgs()
                .WithBucket(bucket)
                .WithObject(objectPath);

            var stat = await client.StatObjectAsync(statArgs, ct);
            return stat?.Size ?? throw new IOException("Missing S3 object metadata.");
        }
        catch (Minio.Exceptions.ObjectNotFoundException)
        {
            // A missing bucket can also produce a 404 on HEAD. Never infer key absence from that.
            if (!await client.BucketExistsAsync(new BucketExistsArgs().WithBucket(bucket), ct))
                throw new IOException("Cannot confirm the configured S3 bucket.");
            return null;
        }
    }

    public async Task<bool> DeleteAsync(string objectPath)
    {
        try
        {
            _prefixValidator?.ValidateWritePath(objectPath);

            // 如果不是缩略图路径，先删除关联缩略图
            if (!ThumbnailHelper.IsThumbnailPath(objectPath))
            {
                var thumbnailPaths = ThumbnailHelper.GetAllThumbnailPaths(objectPath);
                foreach (var thumbPath in thumbnailPaths)
                {
                    try
                    {
                        var removeThumbArgs = new RemoveObjectArgs()
                            .WithBucket(_bucketName)
                            .WithObject(thumbPath);
                        await _internalClient.RemoveObjectAsync(removeThumbArgs);
                    }
                    catch
                    {
                        // 缩略图不存在时忽略
                    }
                }
            }

            var removeObjectArgs = new RemoveObjectArgs()
                .WithBucket(_bucketName)
                .WithObject(objectPath);

            await _internalClient.RemoveObjectAsync(removeObjectArgs);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<int> DeleteManyAsync(IEnumerable<string> objectPaths)
    {
        var count = 0;
        foreach (var path in objectPaths)
        {
            if (await DeleteAsync(path))
            {
                count++;
            }
        }
        return count;
    }

    public async Task<string> GetPresignedUrlAsync(string objectPath, int expirySeconds = 3600)
    {
        var presignedGetObjectArgs = new PresignedGetObjectArgs()
            .WithBucket(_bucketName)
            .WithObject(objectPath)
            .WithExpiry(expirySeconds);

        var url = await _presignClient.PresignedGetObjectAsync(presignedGetObjectArgs);

        if (_publicBaseUri != null && !string.IsNullOrEmpty(url))
        {
            url = PresignedUrlPathPrefixer.AddPrefix(url, _publicBaseUri);
        }

        return url;
    }

    public async Task<List<OssObjectInfo>> ListObjectsAsync(string? prefix = null)
    {
        var objects = new List<OssObjectInfo>();

        try
        {
            var listArgs = new ListObjectsArgs()
                .WithBucket(_bucketName)
                .WithPrefix(prefix)
                .WithRecursive(true);

            await foreach (var item in _internalClient.ListObjectsEnumAsync(listArgs))
            {
                objects.Add(new OssObjectInfo
                {
                    ObjectPath = item.Key,
                    Size = (long)item.Size,
                    LastModified = string.IsNullOrEmpty(item.LastModified) ? null : DateTimeOffset.TryParse(item.LastModified, out var dt) ? (DateTimeOffset?)dt : null,
                    IsZombie = false
                });
            }
        }
        catch
        {
            // 忽略错误，返回空列表
        }

        return objects;
    }

    private async Task PutObjectAsync(string objectPath, Stream stream, string contentType)
    {
        await EnsureBucketExistsAsync();

        var putObjectArgs = new PutObjectArgs()
            .WithBucket(_bucketName)
            .WithObject(objectPath)
            .WithStreamData(stream)
            .WithObjectSize(stream.Length)
            .WithContentType(contentType);

        await _internalClient.PutObjectAsync(putObjectArgs);
    }

    private async Task EnsureBucketExistsAsync()
    {
        var beArgs = new BucketExistsArgs().WithBucket(_bucketName);
        if (!await _internalClient.BucketExistsAsync(beArgs))
        {
            if (_dedicatedBucket) throw new IOException("Provision the dedicated bucket before enabling writes.");
            var mbArgs = new MakeBucketArgs().WithBucket(_bucketName);
            await _internalClient.MakeBucketAsync(mbArgs);
        }
    }

    private static Uri? ParsePublicBaseUri(string? publicBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(publicBaseUrl))
        {
            return null;
        }

        if (!Uri.TryCreate(publicBaseUrl.TrimEnd('/'), UriKind.Absolute, out var publicBaseUri) ||
            (publicBaseUri.Scheme != Uri.UriSchemeHttp && publicBaseUri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(publicBaseUri.Query) ||
            !string.IsNullOrEmpty(publicBaseUri.Fragment) ||
            !string.IsNullOrEmpty(publicBaseUri.UserInfo))
        {
            throw new ArgumentException(
                "Oss:PublicBaseUrl must be an absolute HTTP or HTTPS URL without query, fragment, or user information.",
                nameof(publicBaseUrl));
        }

        return publicBaseUri;
    }

    private static string GenerateObjectPath(string fileName, OssBucket bucket, string? folder = null)
    {
        var prefix = bucket switch
        {
            OssBucket.Uploads => "uploads",
            OssBucket.Mistakes => "mistakes",
            OssBucket.Questions => "questions",
            OssBucket.Documents => "documents",
            _ => "others"
        };

        if (!string.IsNullOrWhiteSpace(folder))
        {
            return $"{prefix}/{folder}/{fileName}";
        }

        var now = DateTime.UtcNow;
        return $"{prefix}/{now.Year}/{now.Month:D2}/{now.Day:D2}/{Guid.NewGuid():N}/{fileName}";
    }
}

public class OssOptions
{
    public bool DedicatedBucket { get; set; }
    public int? DownloadConcurrency { get; set; }
    public string InternalEndpoint { get; set; } = "localhost:8333";
    public bool InternalSecure { get; set; }
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string BucketName { get; set; } = "ruoyu-study";
    public string? PublicBaseUrl { get; set; }
}
