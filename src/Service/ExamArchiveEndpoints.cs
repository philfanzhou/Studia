using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Constants;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Service;

internal static class ExamArchiveEndpoints
{
    internal sealed record ScoreInput(decimal? Score, decimal? MaxScore)
    {
        internal bool Valid => (Score is null && MaxScore is null) ||
            (MaxScore > 0 && Score >= 0 && Score <= MaxScore);
    }
    internal sealed record ExamRow(Guid Id, string Title, int Subject, DateOnly ExamDate,
        decimal? Score, decimal? MaxScore, int PageCount, Guid? AnalysisJob,
        int? ResultVersion, int? ResultTotal, int? ResultIncorrect, int? ResultUncertain);
    internal sealed record ResultSnapshot(int Version, int Total, int Incorrect, int Uncertain);
    private static IQueryable<ExamRow> Exams(StudentDbContext db, Guid student) => db.Database.SqlQuery<ExamRow>($"""
        SELECT id AS "Id", title AS "Title", subject AS "Subject", exam_date AS "ExamDate",
          score AS "Score", max_score AS "MaxScore", page_count AS "PageCount", analysis_job AS "AnalysisJob",
          result_version AS "ResultVersion", result_total AS "ResultTotal",
          result_incorrect AS "ResultIncorrect", result_uncertain AS "ResultUncertain"
        FROM student_exam WHERE student_id={student}
        """);

    internal static void MapExamArchive(this IEndpointRouteBuilder app)
    {
        WorksheetPages.Map(app);
        var group = app.MapGroup("/api/students/{student:guid}/exams").AddEndpointFilter(SharedOriginalEndpoints.PortalOnly);
        group.MapGet("", async (Guid student, int? page, int? subject, StudentDbContext db, CancellationToken ct) =>
        {
            if (page is < 1 or > 100000 || subject.HasValue && !SubjectConstants.IsValid(subject.Value))
                return StudentHttpResponse.BadRequest("Invalid exam filter.");
            var exams = Exams(db, student);
            var subjects = await exams.Select(e => e.Subject).Distinct().Order().ToListAsync(ct);
            if (subject.HasValue) exams = exams.Where(e => e.Subject == subject.Value);
            var rows = await exams.OrderByDescending(e => e.ExamDate).ThenBy(e => e.Id)
                .Skip(((page ?? 1) - 1) * 20).Take(21).ToListAsync(ct);
            return StudentHttpResponse.Ok(new { items = rows.Take(20), subjects, hasMore = rows.Count > 20 });
        });
        group.MapGet("/{id:guid}", async (Guid student, Guid id, StudentDbContext db, CancellationToken ct) =>
            await Exams(db, student).SingleOrDefaultAsync(e => e.Id == id, ct) is { } exam
                ? StudentHttpResponse.Ok(exam) : StudentHttpResponse.NotFound("Exam not found."));
        group.MapPut("/{id:guid}", SaveAsync).WithMetadata(new RequestSizeLimitAttribute(8192));
        group.MapGet("/{id:guid}/page-ids", async (Guid student, Guid id, StudentDbContext db, SharedOriginalStore store, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await store.LockStudentAsync(student.ToString(), ct);
            var rows = await db.Database.SqlQuery<OriginalDescriptor>($"""
                SELECT o.image_id AS "ImageId", o.sha256 AS "Sha256", o.object_key AS "ObjectKey",
                    o.mime_type AS "MimeType", o.byte_length AS "ByteLength"
                FROM student_exam_page p JOIN shared_original o USING(image_id)
                WHERE p.student_id={student} AND p.exam_id={id} AND o.student_id={student.ToString()} ORDER BY p.position
                """).ToListAsync(ct);
            if (rows.Count == 0) return StudentHttpResponse.NotFound("Exam not found.");
            var ids = rows.Select(p => p.ImageId).ToArray();
            // Papers saved before the page-upload protocol have no image metadata yet.
            if (await WorksheetPages.GetAsync(db, student.ToString(), ids, ct) == null)
                foreach (var row in rows.DistinctBy(r => r.ImageId))
                    await WorksheetPages.DescribeAsync(db, row.ImageId, Ruoyu.Study.Common.Oss.GuardedImageDecoder.InspectDimensions(await store.VerifiedBytesAsync(row, ct)), ct);
            await tx.CommitAsync(ct);
            return StudentHttpResponse.Ok(ids);
        });
        group.MapPut("/{id:guid}/score", async (Guid student, Guid id, ScoreInput score, StudentDbContext db, CancellationToken ct) =>
        {
            if (!score.Valid) return StudentHttpResponse.BadRequest("Invalid exam score.");
            var count = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE student_exam SET score={score.Score}, max_score={score.MaxScore} WHERE student_id={student} AND id={id}
                """, ct);
            return count == 1 ? StudentHttpResponse.Ok() : StudentHttpResponse.NotFound("Exam not found.");
        });
        group.MapPut("/{id:guid}/analysis/{job:guid}", async (Guid student, Guid id, Guid job, StudentDbContext db, CancellationToken ct) =>
        {
            if (job == Guid.Empty) return StudentHttpResponse.BadRequest("Invalid analysis job.");
            var count = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE student_exam SET analysis_job={job} WHERE student_id={student} AND id={id}
                  AND (analysis_job IS NULL OR analysis_job={job})
                """, ct);
            return count == 1 ? StudentHttpResponse.Ok() : StudentHttpResponse.Conflict("Exam analysis binding changed.");
        });
        group.MapPut("/{id:guid}/analysis/{job:guid}/result", async (Guid student, Guid id, Guid job, ResultSnapshot result, StudentDbContext db, CancellationToken ct) =>
        {
            if (result.Version < 1 || result.Total < 0 || result.Incorrect < 0 || result.Uncertain < 0 ||
                (long)result.Incorrect + result.Uncertain > result.Total) return StudentHttpResponse.BadRequest("Invalid exam result.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE student_exam SET result_version={result.Version}, result_total={result.Total},
                    result_incorrect={result.Incorrect}, result_uncertain={result.Uncertain}
                  WHERE student_id={student} AND id={id} AND analysis_job={job}
                    AND (result_version IS NULL OR result_version <= {result.Version})
                """, ct);
            return StudentHttpResponse.Ok();
        });
        group.MapGet("/{id:guid}/pages/{position:int}", async (Guid student, Guid id, int position, StudentDbContext db,
            SharedOriginalStore store, HttpContext http, CancellationToken ct) =>
        {
            var image = await db.Database.SqlQuery<OriginalDescriptor>($"""
                SELECT o.image_id AS "ImageId", o.sha256 AS "Sha256", o.object_key AS "ObjectKey",
                    o.mime_type AS "MimeType", o.byte_length AS "ByteLength"
                FROM student_exam_page p JOIN shared_original o ON o.image_id=p.image_id
                WHERE p.student_id={student} AND p.exam_id={id} AND p.position={position} AND o.student_id={student.ToString()}
                """).SingleOrDefaultAsync(ct);
            if (image == null) return StudentHttpResponse.NotFound("Page not found.");
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Bytes(await store.VerifiedBytesAsync(image, ct), image.MimeType);
        });
    }

    internal sealed record Paper(string Title, int Subject, DateOnly ExamDate, decimal? Score, decimal? MaxScore, Guid[] Pages);
    private static async Task<IResult> SaveAsync(Guid student, Guid id, Paper paper, StudentDbContext db,
        SharedOriginalStore store, CancellationToken ct)
    {
        var title = paper.Title?.Trim();
        var (subject, date, score, maxScore) = (paper.Subject, paper.ExamDate, paper.Score, paper.MaxScore);
        if (id == Guid.Empty || title is not { Length: >= 1 and <= 100 } || !SubjectConstants.IsValid(subject)
            || date == default || !new ScoreInput(score, maxScore).Valid || paper.Pages is not { Length: >= 1 and <= 60 })
            return StudentHttpResponse.BadRequest("Invalid exam or pages.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await store.LockStudentAsync(student.ToString(), ct);
        var originals = await WorksheetPages.GetAsync(db, student.ToString(), paper.Pages, ct);
        if (originals == null) return StudentHttpResponse.BadRequest("Unknown worksheet page.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { title, subject, date, score, maxScore, pages = originals.Select(o => o.Sha256) })));
        var existing = await db.Database.SqlQuery<string>($"SELECT admission_hash AS \"Value\" FROM student_exam WHERE student_id={student} AND id={id}").SingleOrDefaultAsync(ct);
        if (existing != null) return existing == hash ? StudentHttpResponse.Ok(new { id }) : StudentHttpResponse.Conflict("Exam request key reused.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO student_exam(student_id,id,title,subject,exam_date,score,max_score,page_count,admission_hash)
            VALUES({student},{id},{title},{subject},{date},{score},{maxScore},{originals.Length},{hash})
            """, ct);
        for (var i = 0; i < originals.Length; i++)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO student_exam_page(student_id,exam_id,position,image_id) VALUES({student},{id},{i + 1},{originals[i].ImageId})
                """, ct);
        await tx.CommitAsync(ct);
        return StudentHttpResponse.Ok(new { id });
    }

}
