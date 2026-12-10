using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Oss;

namespace Ruoyu.Study.Student.Database;

internal sealed record OriginalDescriptor(Guid ImageId, string Sha256, string ObjectKey, string MimeType, int ByteLength);

internal sealed class SharedOriginalStore(StudentDbContext db, IOssService oss)
{
    internal const int MaxBytes = 15 * 1024 * 1024;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    internal static string? DetectMime(byte[] bytes) => bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}) ? "image/png" :
        bytes.AsSpan().StartsWith(new byte[]{255,216,255}) ? "image/jpeg" : bytes.Length >= 12 && bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8,4).SequenceEqual("WEBP"u8) ? "image/webp" : null;

    internal static async Task<byte[]> ReadBoundedAsync(Stream stream, int limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var block = new byte[65536];
        int read;
        while ((read = await stream.ReadAsync(block, ct)) != 0)
        {
            if (buffer.Length + read > limit) throw new ArgumentException("Image exceeds the byte limit.");
            buffer.Write(block, 0, read);
        }
        return buffer.ToArray();
    }

    internal Task LockStudentAsync(string student, CancellationToken ct) => SourceObjectLocks.AcquireAsync(db, ["shared-original/student/" + student], ct);

    // Callers own the transaction and student lock. An interrupted put may leave a verified reusable object,
    // but never a ready database row pointing at an unverified object. A transport error is not a missing key.
    internal async Task<OriginalDescriptor> RegisterLockedAsync(string student, byte[] bytes, CancellationToken ct)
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
        using var stream = await oss.DownloadAsync(key);
        if (!(await ReadBoundedAsync(stream, expected.Length, ct)).AsSpan().SequenceEqual(expected)) throw new IOException("Original content mismatch.");
    }

    internal async Task<OriginalDescriptor?> HoldAsync(string student, string kind, Guid owner, byte[] bytes, bool enrolled, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockStudentAsync(student, ct);
        // A reference job can attach rotated pages and supplements for as long as it holds an original.
        // Check and inherit this grant under the same lock that serializes releases.
        var worksheetJob = kind == "emenda-job" && Guid.TryParseExact(student, "D", out _) &&
            await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT FROM original_hold h JOIN shared_original o USING(image_id)
                WHERE h.kind={kind} AND h.owner_id={owner} AND h.worksheet_job AND o.student_id={student}) AS "Value"
                """).SingleAsync(ct);
        if (!enrolled && !worksheetJob) return null;
        var image = await RegisterLockedAsync(student, bytes, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO original_hold(image_id, kind, owner_id, worksheet_job) VALUES ({image.ImageId},{kind},{owner},{worksheetJob})
            ON CONFLICT (image_id, kind, owner_id) DO UPDATE SET worksheet_job=original_hold.worksheet_job OR EXCLUDED.worksheet_job
            """, ct);
        await tx.CommitAsync(ct);
        return image;
    }

    internal Task<OriginalDescriptor?> HeldAsync(string student, string kind, Guid owner, Guid id, CancellationToken ct) => db.Database.SqlQuery<OriginalDescriptor>($"""
        SELECT o.image_id AS "ImageId", o.sha256 AS "Sha256", o.object_key AS "ObjectKey", o.mime_type AS "MimeType", o.byte_length AS "ByteLength"
          FROM shared_original o JOIN original_hold h ON h.image_id=o.image_id
          WHERE o.student_id={student} AND h.kind={kind} AND h.owner_id={owner} AND o.image_id={id}
        """).SingleOrDefaultAsync(ct);

    internal async Task<byte[]> VerifiedBytesAsync(OriginalDescriptor image, CancellationToken ct)
    {
        using var stream = await oss.DownloadAsync(image.ObjectKey);
        var bytes = await ReadBoundedAsync(stream, image.ByteLength, ct);
        if (bytes.Length != image.ByteLength || Hash(bytes) != image.Sha256) throw new IOException("Original content mismatch.");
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
