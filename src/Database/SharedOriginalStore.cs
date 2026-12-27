using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Oss;

namespace Ruoyu.Study.Student.Database;

internal sealed record OriginalDescriptor(Guid ImageId, string Sha256, string ObjectKey, string MimeType, int ByteLength);

internal sealed class SharedOriginalStore(StudentDbContext db, IOssService oss)
{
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
        bytes.AsSpan().StartsWith(new byte[]{255,216,255}) ? "image/jpeg" : bytes.Length >= WebpHeaderBytes && bytes.AsSpan(0,FormTypeLength).SequenceEqual("RIFF"u8) && bytes.AsSpan(WebpFormTypeOffset,FormTypeLength).SequenceEqual("WEBP"u8) ? "image/webp" : null;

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

    // Callers own the transaction and student lock. An interrupted put may leave a verified reusable object,
    // but never a ready database row pointing at an unverified object. A transport error is not a missing key.
    private async Task<OriginalDescriptor> RegisterLockedAsync(string student, byte[] bytes, CancellationToken ct)
    {
        var mime = DetectMime(bytes) ?? throw new ArgumentException("Unsupported image format.");
        if (bytes.Length > MaxBytes) throw new ArgumentException("Image exceeds the byte limit.");
        var sha = Hash(bytes);
        var folder = "originals/" + Hash(Encoding.UTF8.GetBytes(student));
        var file = sha + (mime == "image/jpeg" ? ".jpg" : mime == "image/png" ? ".png" : ".webp");
        var key = "uploads/" + folder + "/" + file;
        var registered = await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM shared_original WHERE object_key={key}) AS \"Value\"").SingleAsync(ct);
        try { await VerifyAsync(key, bytes, ct); }
        catch (Exception e) when (!registered && e is (FileNotFoundException or Minio.Exceptions.ObjectNotFoundException or Minio.Exceptions.BucketNotFoundException))
        {
            if (await oss.UploadAsync(bytes, file, mime, OssBucket.Uploads, folder) != key) throw new IOException("Unexpected original storage key.");
            await VerifyAsync(key, bytes, ct);
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO shared_original(student_id,sha256,object_key,mime_type,byte_length) VALUES({student},{sha},{key},{mime},{bytes.Length})
            ON CONFLICT(student_id,sha256) DO NOTHING
            """,ct);
        var id = await db.Database.SqlQuery<Guid>($"SELECT image_id AS \"Value\" FROM shared_original WHERE student_id={student} AND sha256={sha} AND object_key={key} AND byte_length={bytes.Length} AND mime_type={mime}").SingleAsync(ct);
        return new(id, sha, key, mime, bytes.Length);
    }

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

    internal async Task<OriginalDescriptor> HoldAsync(string student, string kind, Guid owner, byte[] bytes, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var image = await HoldInTransactionAsync(student, kind, owner, bytes, ct);
        await tx.CommitAsync(ct);
        return image;
    }

    // The tutoring admission owns this transaction, including the execution and all image positions.
    internal async Task<OriginalDescriptor> HoldInTransactionAsync(string student, string kind, Guid owner, byte[] bytes, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null) throw new InvalidOperationException("An original hold requires a transaction.");
        await LockStudentAsync(student, ct);
        var image = await RegisterLockedAsync(student, bytes, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO original_hold VALUES ({image.ImageId},{kind},{owner}) ON CONFLICT DO NOTHING", ct);
        return image;
    }

    internal Task<OriginalDescriptor?> HeldAsync(string student, string kind, Guid owner, Guid id, CancellationToken ct) => db.Database.SqlQuery<OriginalDescriptor>($"""
        SELECT o.image_id AS "ImageId", o.sha256 AS "Sha256", o.object_key AS "ObjectKey", o.mime_type AS "MimeType", o.byte_length AS "ByteLength"
          FROM shared_original o JOIN original_hold h ON h.image_id=o.image_id
          WHERE o.student_id={student} AND h.kind={kind} AND h.owner_id={owner} AND o.image_id={id}
        """).SingleOrDefaultAsync(ct);

    internal async Task<byte[]> VerifiedBytesAsync(OriginalDescriptor image, CancellationToken ct)
    {
        byte[]? bytes = null;
        await oss.ReadObjectAsync(image.ObjectKey, async (stream, token) =>
        {
            bytes = await ReadBoundedAsync(stream, MaxBytes, token, image.ByteLength);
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
