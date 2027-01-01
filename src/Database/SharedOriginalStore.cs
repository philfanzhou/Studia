using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Oss;

namespace Ruoyu.Study.Student.Database;

internal sealed record OriginalDescriptor(Guid ImageId, string Sha256, string ObjectKey, string MimeType, int ByteLength,
    string UploadSha256, long Revision, int? Width, int? Height);

internal sealed partial class SharedOriginalStore(StudentDbContext db, IOssService oss, Microsoft.Extensions.Configuration.IConfiguration? config = null)
{
    internal bool Orient => string.Equals(config?["Orientation:Enabled"], "true", StringComparison.OrdinalIgnoreCase);
    internal const int InputLimit = 30 * 1024 * 1024;
    internal const int MaxBytes = 15 * 1024 * 1024;

    /// <summary>The size of the block read from the source stream while an original is buffered.</summary>
    private const int ReadBufferBytes = 65536;

    /// <summary>The byte length of the RIFF header and the WebP form type a WebP file starts with.</summary>
    private const int WebpHeaderBytes = 12;

    /// <summary>The offset of the WebP form type inside the RIFF header.</summary>
    private const int WebpFormTypeOffset = 8;

    /// <summary>The length of the RIFF and WebP form type signatures.</summary>
    private const int FormTypeLength = 4;

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    internal static string? DetectMime(byte[] bytes) => bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}) ? "image/png" :
        bytes.AsSpan().StartsWith(new byte[]{255,216,255}) ? "image/jpeg" : bytes.Length >= WebpHeaderBytes && bytes.AsSpan(0,FormTypeLength).SequenceEqual("RIFF"u8) && bytes.AsSpan(WebpFormTypeOffset,FormTypeLength).SequenceEqual("WEBP"u8) ? "image/webp" :
        bytes.AsSpan().StartsWith("BM"u8) ? "image/bmp" : DetectContainer(bytes);

    private static string? DetectContainer(byte[] bytes)
    {
        if (bytes.Length < 16 || !bytes.AsSpan(4,4).SequenceEqual("ftyp"u8)) return null;
        return System.Text.Encoding.ASCII.GetString(bytes,8,4) switch
        {
            "heic" or "heix" => "image/heic",
            "mif1" => "image/heif",
            "avif" => "image/avif",
            _ => null
        };
    }

    internal static async Task<byte[]> ReadBoundedAsync(Stream stream, int limit, CancellationToken ct, long? length = null)
    {
        if (length is long expected)
        {
            if (expected < 0 || expected > limit) throw new ArgumentException("Image exceeds the byte limit.");
            var bytes = new byte[(int)expected];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
            if (count != bytes.Length || await stream.ReadAsync(new byte[1], ct) != 0)
                throw new ArgumentException("Unexpected image length.");
            return bytes;
        }

        using var buffer = new MemoryStream();
        var block = new byte[ReadBufferBytes];
        int read;
        while ((read = await stream.ReadAsync(block, ct)) != 0)
        {
            if (buffer.Length + read > limit) throw new ArgumentException("Image exceeds the byte limit.");
            buffer.Write(block, 0, read);
        }
        return buffer.ToArray();
    }

    private Task LockStudentAsync(string student, CancellationToken ct) => SourceObjectLocks.AcquireAsync(db, ["shared-original/student/" + student], ct);

    private async Task VerifyAsync(string key, byte[] expected, CancellationToken ct)
    {
        await oss.ReadObjectAsync(key, async (stream, token) =>
        {
            var block = new byte[ReadBufferBytes];
            var offset = 0;
            int read;
            while ((read = await stream.ReadAsync(block, token)) != 0)
            {
                if (read > expected.Length - offset || !block.AsSpan(0, read).SequenceEqual(expected.AsSpan(offset, read)))
                    throw new IOException("Original content mismatch.");
                offset += read;
            }
            if (offset != expected.Length) throw new IOException("Original content mismatch.");
        }, ct);
    }

    internal async Task<OriginalDescriptor> HoldAsync(string student, string kind, Guid owner, byte[] bytes, CancellationToken ct, Guid? requestId = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var image = await HoldInTransactionAsync(student, kind, owner, bytes, ct, requestId);
        await tx.CommitAsync(ct);
        return image;
    }

    // The tutoring admission owns this transaction, including the execution and all image positions.
    internal async Task<OriginalDescriptor> HoldInTransactionAsync(string student, string kind, Guid owner, byte[] bytes, CancellationToken ct, Guid? requestId = null)
    {
        if (db.Database.CurrentTransaction == null) throw new InvalidOperationException("An original hold requires a transaction.");
        await LockStudentAsync(student, ct);
        var digest = Hash(bytes);
        if (requestId is Guid request)
        {
            var receipt = await db.Database.SqlQuery<Guid>($"""
                SELECT image_id AS "Value" FROM image_request WHERE student_id={student} AND request_id={request}
                """).ToListAsync(ct);
            if (receipt.Count != 0)
            {
                var exact = await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS(SELECT FROM image_request WHERE student_id={student} AND request_id={request}
                        AND kind={kind} AND owner_id={owner}) AS "Value"
                    """).SingleAsync(ct);
                var held = exact ? await HeldAsync(student, kind, owner, receipt.Single(), ct) : null;
                if (held?.UploadSha256 != digest) throw new OriginalConflict("request_conflict");
                return held;
            }
        }
        if (await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT FROM image WHERE student_id={student} AND upload_sha256={digest}) AS "Value"
            """).SingleAsync(ct)) throw new OriginalConflict("duplicate_upload");
        var image = await WriteFileAsync(student, Guid.NewGuid(), digest, 1, bytes, ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO original_hold(image_id,kind,owner_id) VALUES ({image.ImageId},{kind},{owner})
            """, ct);
        if (requestId.HasValue)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO image_request(student_id,request_id,kind,owner_id,image_id)
                VALUES ({student},{requestId.Value},{kind},{owner},{image.ImageId})
                """, ct);
        return image;
    }

    internal Task<OriginalDescriptor?> HeldAsync(string student, string kind, Guid owner, Guid id, CancellationToken ct) => db.Database.SqlQuery<OriginalDescriptor>($"""
        SELECT o.image_id AS "ImageId", o.sha256 AS "Sha256", o.object_key AS "ObjectKey", o.mime_type AS "MimeType", o.byte_length AS "ByteLength",
               o.upload_sha256 AS "UploadSha256",o.revision AS "Revision",o.width AS "Width",o.height AS "Height"
          FROM shared_original o JOIN original_hold h ON h.image_id=o.image_id
          WHERE o.student_id={student} AND h.kind={kind} AND h.owner_id={owner} AND o.image_id={id}
        """).SingleOrDefaultAsync(ct);

    internal Task<string?> ProcessingAsync(string student, Guid image, long revision, CancellationToken ct) =>
        db.Database.SqlQuery<string>($"""
            SELECT coalesce(orientation_status,'complete') AS "Value" FROM image
            WHERE student_id={student} AND image_id={image} AND revision={revision}
            """).SingleOrDefaultAsync(ct);

    internal async Task<byte[]> VerifiedBytesAsync(OriginalDescriptor image, CancellationToken ct)
    {
        byte[]? bytes = null;
        await oss.ReadObjectAsync(image.ObjectKey, async (stream, token) =>
        {
            bytes = await ReadBoundedAsync(stream, InputLimit, token, image.ByteLength);
        }, ct);
        if (bytes == null || bytes.Length != image.ByteLength || Hash(bytes) != image.Sha256) throw new IOException("Original content mismatch.");
        return bytes;
    }

    internal async Task ReleaseAsync(string student, string kind, Guid owner, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockStudentAsync(student, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM original_hold h USING shared_original o WHERE h.image_id=o.image_id AND o.student_id={student} AND o.image_id={id} AND h.kind={kind} AND h.owner_id={owner}",ct);
        await tx.CommitAsync(ct);
    }
}
