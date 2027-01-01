using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Oss;

namespace Ruoyu.Study.Student.Database;

internal sealed class OriginalConflict(string code) : Exception(code);

internal sealed partial class SharedOriginalStore
{
    // Allocate outside the admission transaction so a failed PUT or rollback remains recoverable.
    // The caller holds the student lock. Only this transaction can publish the reservation.
    private async Task<OriginalDescriptor> WriteFileAsync(string student, Guid id, string uploadHash,
        long revision, byte[] bytes, CancellationToken ct)
    {
        var mime = DetectMime(bytes) ?? throw new ArgumentException("Unsupported image format.");
        if (bytes.Length > (Orient && revision == 1 ? InputLimit : MaxBytes)) throw new ArgumentException("Image exceeds the byte limit.");
        int? width = null, height = null;
        if (!Orient || revision != 1)
        {
            var dimensions = GuardedImageDecoder.InspectDimensions(bytes);
            width = dimensions.Width;
            height = dimensions.Height;
        }
        var digest = Hash(bytes);
        var extension = mime == "image/jpeg" ? ".jpg" : "." + mime[6..];
        await using var reservation = SourceObjectLocks.FreshContext(db);
        await reservation.Database.ExecuteSqlAsync($"""
            INSERT INTO image_candidate(student_id,digest,extension) VALUES({student},{digest},{extension})
            ON CONFLICT DO NOTHING
            """, ct);
        var fileId = await db.Database.SqlQuery<Guid>($"""
            SELECT file_id AS "Value" FROM image_candidate WHERE student_id={student} AND digest={digest} FOR UPDATE
            """).SingleAsync(ct);
        var file = fileId.ToString("N") + extension;
        var key = "uploads/originals/" + file;
        try { await VerifyAsync(key, bytes, ct); }
        catch (Exception e) when (e is FileNotFoundException or Minio.Exceptions.ObjectNotFoundException or Minio.Exceptions.BucketNotFoundException)
        {
            if (await oss.UploadAsync(bytes, file, mime, OssBucket.Uploads, "originals") != key)
                throw new IOException("Unexpected original storage key.");
            await VerifyAsync(key, bytes, ct);
        }
        if (revision == 1)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO image(image_id,student_id,upload_sha256,current_file_id,
                    orientation_status,orientation_started,next_retry_at,orientation_operation)
                VALUES({id},{student},{uploadHash},{fileId},CASE WHEN {Orient} THEN 'pending' END,
                    CASE WHEN {Orient} THEN now() END,CASE WHEN {Orient} THEN now() END,
                    CASE WHEN {Orient} THEN gen_random_uuid() END)
                """, ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO image_file(file_id,image_id,object_key,content_sha256,mime_type,byte_length,width,height)
            VALUES({fileId},{id},{key},{digest},{mime},{bytes.Length},{width},{height});
            DELETE FROM image_candidate WHERE file_id={fileId}
            """, ct);
        if (revision > 1)
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE image_file SET retired_at=now() WHERE image_id={id} AND retired_at IS NULL AND file_id<>{fileId}
                """, ct);
            var changed = await db.Database.ExecuteSqlAsync($"""
                UPDATE image SET current_file_id={fileId},revision={revision},
                    orientation_attempt=NULL,orientation_status=CASE WHEN {Orient} THEN 'complete' END
                WHERE image_id={id} AND student_id={student} AND revision={revision - 1}
                """, ct);
            if (changed != 1) throw new OriginalConflict("revision_conflict");
        }
        return new(id, digest, key, mime, bytes.Length, uploadHash, revision, width, height);
    }

    internal async Task<OriginalDescriptor?> ReplaceAsync(string student, string kind, Guid owner, Guid id,
        long expectedRevision, byte[] bytes, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockStudentAsync(student, ct);
        var current = await HeldAsync(student, kind, owner, id, ct);
        if (current is null) return null;
        if (current.Revision != expectedRevision) throw new OriginalConflict("revision_conflict");
        if (Hash(bytes) == current.Sha256) return current;
        var result = await WriteFileAsync(student, id, current.UploadSha256, checked(expectedRevision + 1), bytes, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    internal async Task<OriginalDescriptor?> LinkAsync(string student, Guid conversation, Guid job, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockStudentAsync(student, ct);
        var current = await HeldAsync(student, "chat", conversation, id, ct);
        if (current is null || job == Guid.Empty) return null;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO original_hold(image_id,kind,owner_id) VALUES({id},'emenda-job',{job}) ON CONFLICT DO NOTHING
            """, ct);
        await tx.CommitAsync(ct);
        return current;
    }

    internal async Task CollectAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var abandoned = await db.Database.SqlQuery<string>($"""
            SELECT 'uploads/originals/' || replace(file_id::text,'-','') || extension AS "Value"
            FROM image_candidate WHERE created_at < now()-interval '1 day'
            LIMIT 32 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        foreach (var path in abandoned)
        {
            if (!await oss.DeleteIfExistsAsync(path)) continue;
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM image_candidate WHERE 'uploads/originals/' || replace(file_id::text,'-','') || extension={path}
                """, ct);
        }
        var retired = await db.Database.SqlQuery<string>($"""
            SELECT f.object_key AS "Value" FROM image_file f
            WHERE retired_at < now()-interval '1 hour' AND NOT EXISTS
              (SELECT FROM image_file child WHERE child.source_file_id=f.file_id)
            AND NOT EXISTS (SELECT FROM image WHERE current_file_id=f.file_id)
            LIMIT 32 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        foreach (var path in retired)
        {
            if (!path.StartsWith("uploads/originals/", StringComparison.Ordinal) || !await oss.DeleteIfExistsAsync(path)) continue;
            await db.Database.ExecuteSqlAsync($"DELETE FROM image_file WHERE object_key={path} AND retired_at IS NOT NULL", ct);
        }
        await tx.CommitAsync(ct);
    }
}
