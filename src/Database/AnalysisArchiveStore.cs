using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Ruoyu.Study.Student.Database;

public sealed record ReportEntry(Guid Id, int Subject, string Term, DateOnly AnalysisDate, int Revision,
    string Title, string Summary);
public sealed record ReportVersion(int Revision, DateTime SavedAt, string Reason);
public sealed record ReportContent(Guid Id, int Subject, string Term, DateOnly AnalysisDate, int Revision,
    string Body, string Author, string Digest, Guid? PreviousReport, int? PreviousRevision);
public sealed record FileEntry(Guid Id, string Name, string Purpose, string Audience, string Sha256,
    Guid? HomeworkId, bool PublicationPending);
public sealed record MaterialChunk(string Name, string Sha256, int TotalBytes, byte[] Content);
public sealed record ExerciseHomework(Guid HomeworkId, bool Confirmed, string Name);
public sealed record RevisionReceipt(Guid Id, int Revision, string Digest);
public sealed record ReportWrite(Guid Student, Guid? Id, int Subject, string Term, DateOnly Date,
    Guid? Previous, int? PreviousNumber, int Expected, Guid Request, string Author, string Digest, string Reason, JsonElement Body);
public sealed record FileWrite(string Name, string Purpose, string Audience, string Sha256, byte[] Content);

public sealed class AnalysisArchiveStore(StudentDbContext db)
{
    public Task<List<ReportEntry>> ListAsync(Guid student, int? subject, string? term, int page, CancellationToken ct) =>
        db.Database.SqlQuery<ReportEntry>($"""
            SELECT r.id AS "Id", r.subject AS "Subject", r.term AS "Term", r.analysis_date AS "AnalysisDate",
                v.number AS "Revision", v.body->>'title' AS "Title", v.body->>'summary' AS "Summary"
            FROM analysis_archive.report r
            JOIN LATERAL (SELECT number,body FROM analysis_archive.revision
                WHERE report_id=r.id ORDER BY number DESC LIMIT 1) v ON true
            WHERE r.student_id={student} AND r.subject=COALESCE({subject}::integer,r.subject)
                AND r.term=COALESCE({term}::text,r.term)
            ORDER BY r.analysis_date DESC,r.id LIMIT 21 OFFSET {(page - 1) * 20}
            """).ToListAsync(ct);

    public Task<ReportContent?> ReadAsync(Guid student, int? subject, Guid id, int? version, CancellationToken ct) =>
        db.Database.SqlQuery<ReportContent>($"""
            SELECT r.id AS "Id",r.subject AS "Subject",r.term AS "Term",r.analysis_date AS "AnalysisDate",
                v.number AS "Revision", v.body::text AS "Body", v.author AS "Author", v.digest AS "Digest",
                r.previous_report AS "PreviousReport",r.previous_revision AS "PreviousRevision"
            FROM analysis_archive.report r JOIN analysis_archive.revision v ON r.id=v.report_id
            WHERE r.student_id={student} AND r.id={id} AND v.number=COALESCE({version}::integer,v.number)
                AND r.subject=COALESCE({subject}::integer,r.subject)
            ORDER BY v.number DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);

    public Task<List<ReportVersion>> HistoryAsync(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<ReportVersion>($"""
            SELECT number AS "Revision",saved_at AS "SavedAt",reason AS "Reason"
            FROM analysis_archive.revision WHERE report_id={id} ORDER BY number DESC
            """).ToListAsync(ct);

    public Task<List<FileEntry>> FilesAsync(Guid id, int version, string audience, CancellationToken ct) =>
        db.Database.SqlQuery<FileEntry>($"""
            SELECT id AS "Id",name AS "Name",purpose AS "Purpose",audience AS "Audience",sha256 AS "Sha256",
                CASE WHEN h.confirmed THEN h.homework_id END AS "HomeworkId",
                ({audience}='teacher' AND h.confirmed IS FALSE) AS "PublicationPending"
            FROM analysis_archive.attachment a
            LEFT JOIN analysis_archive.exercise_homework h ON h.attachment_id=a.id
            WHERE report_id={id} AND revision={version}
                AND ({audience}='private' OR audience='student' OR audience={audience})
            ORDER BY name
            """).ToListAsync(ct);

    public async Task<ExerciseHomework?> LinkExerciseAsync(Guid student, int subject, Guid report, int version,
        Guid file, Guid? confirm, CancellationToken ct)
    {
        // An attachment belongs to one immutable revision. Competing requests reuse its first reservation.
        var valid = await db.Database.SqlQuery<string>($"""
            SELECT a.name AS "Value" FROM analysis_archive.attachment a
            JOIN analysis_archive.report r ON r.id=a.report_id
            WHERE a.id={file} AND a.report_id={report} AND a.revision={version}
                AND a.purpose='exercise' AND a.audience='student'
                AND r.student_id={student} AND r.subject={subject}
            """).SingleOrDefaultAsync(ct);
        if (valid == null) return null;

        if (confirm is Guid homework)
        {
            var matched = await db.Database.ExecuteSqlAsync($"""
                UPDATE analysis_archive.exercise_homework SET confirmed=true
                WHERE attachment_id={file} AND homework_id={homework}
                """, ct);
            if (matched == 0) return null;
        }
        else
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO analysis_archive.exercise_homework (attachment_id,homework_id)
                VALUES ({file},{Guid.NewGuid()}) ON CONFLICT (attachment_id) DO NOTHING
                """, ct);
        }
        return await db.Database.SqlQuery<ExerciseHomework>($"""
            SELECT h.homework_id AS "HomeworkId",h.confirmed AS "Confirmed",a.name AS "Name"
            FROM analysis_archive.exercise_homework h
            JOIN analysis_archive.attachment a ON a.id=h.attachment_id WHERE h.attachment_id={file}
            """).SingleOrDefaultAsync(ct);
    }

    // Check ownership, exact revision and audience on every chunk, without transferring the full file.
    public Task<MaterialChunk?> ReadMaterialChunkAsync(Guid student, int subject, Guid id, int version, Guid file,
        bool includePrivate, int offset, CancellationToken ct) =>
        db.Database.SqlQuery<MaterialChunk>($"""
            SELECT a.name AS "Name", a.sha256 AS "Sha256", octet_length(a.content) AS "TotalBytes",
                substring(a.content FROM {offset} + 1 FOR 49152) AS "Content"
            FROM analysis_archive.attachment a JOIN analysis_archive.report r ON r.id=a.report_id
            WHERE r.student_id={student} AND r.subject={subject} AND r.id={id}
                AND a.revision={version} AND a.id={file} AND ({includePrivate} OR a.audience='student')
                AND {offset} >= 0 AND {offset} < octet_length(a.content)
            """).SingleOrDefaultAsync(ct);

    public Task<byte[]?> DownloadAsync(Guid id, int version, Guid file, CancellationToken ct) =>
        db.Database.SqlQuery<byte[]>($"""
            SELECT content AS "Value" FROM analysis_archive.attachment
            WHERE report_id={id} AND revision={version} AND id={file}
            """).SingleOrDefaultAsync(ct);

    public async Task<RevisionReceipt?> SaveAsync(ReportWrite w, IEnumerable<FileWrite> files, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialize imports per learner, including retries arriving before the first commit.
        var students = await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM student_profile WHERE id={w.Student} FOR UPDATE
            """).ToListAsync(ct);
        if (students.Count == 0) return null;
        var replay = await db.Database.SqlQuery<RevisionReceipt>($"""
            SELECT report_id AS "Id",number AS "Revision",digest AS "Digest" FROM analysis_archive.revision
            WHERE student_id={w.Student} AND request_id={w.Request}
            """).SingleOrDefaultAsync(ct);
        if (replay != null) return replay.Digest == w.Digest ? replay : null;

        var id = w.Id ?? Guid.NewGuid();
        if (w.Id.HasValue)
        {
            var current = await ReadAsync(w.Student, w.Subject, id, w.Expected, ct);
            if (current == null || current.Term != w.Term || current.AnalysisDate != w.Date ||
                current.PreviousReport != w.Previous || current.PreviousRevision != w.PreviousNumber ||
                (await HistoryAsync(id, ct))[0].Revision != w.Expected) return null;
        }
        else
        {
            if (w.Previous is Guid previous &&
                await ReadAsync(w.Student, w.Subject, previous, w.PreviousNumber!.Value, ct) == null) return null;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO analysis_archive.report(id,student_id,subject,term,analysis_date,previous_report,previous_revision)
                VALUES ({id},{w.Student},{w.Subject},{w.Term},{w.Date},{w.Previous},{w.PreviousNumber})
                """, ct);
        }
        var number = w.Expected + 1;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO analysis_archive.revision(report_id,student_id,subject,number,request_id,digest,author,reason,body)
            VALUES ({id},{w.Student},{w.Subject},{number},{w.Request},{w.Digest},{w.Author},{w.Reason},{w.Body.GetRawText()}::jsonb)
            """, ct);
        foreach (var f in files)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO analysis_archive.attachment(id,report_id,revision,name,purpose,audience,sha256,content)
                VALUES ({Guid.NewGuid()},{id},{number},{f.Name},{f.Purpose},{f.Audience},{f.Sha256},{f.Content})
                """, ct);
        await tx.CommitAsync(ct);
        return new(id, number, w.Digest);
    }
}
