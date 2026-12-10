using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Service;

internal static class WorksheetPages
{
    internal sealed record Page(Guid ImageId, string Sha256, string ContentType, int Length, int Width, int Height, int? Orientation);
    internal sealed record Selection(Guid[] Pages)
    {
        internal bool Valid => Pages is { Length: >= 1 and <= 60 } && !Pages.Contains(Guid.Empty);
    }

    internal static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut("/api/students/{student:guid}/worksheet-pages", UploadAsync)
            .AddEndpointFilter(SharedOriginalEndpoints.PortalOnly)
            .WithMetadata(new RequestSizeLimitAttribute(SharedOriginalStore.MaxBytes));

        app.MapPost("/api/students/{student}/worksheet-pages/resolve", async (string student, Selection input, StudentDbContext db, CancellationToken ct) =>
        {
            if (!input.Valid) return StudentHttpResponse.BadRequest("Invalid page selection.");
            return await GetAsync(db, student, input.Pages, ct) is { } pages
                ? StudentHttpResponse.Ok(pages) : StudentHttpResponse.NotFound("Page not found.");
        }).RequireAuthorization(MistakeIntegrationAuthorization.OriginalsHoldPolicy);

        app.MapPost("/api/students/{student}/emenda-jobs/{job:guid}/originals/references",
            async (string student, Guid job, Selection input, StudentDbContext db, SharedOriginalStore store, CancellationToken ct) =>
        {
            if (job == Guid.Empty || !input.Valid)
                return StudentHttpResponse.BadRequest("Invalid page selection.");
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await store.LockStudentAsync(student, ct);
            var pages = await GetAsync(db, student, input.Pages, ct);
            if (pages == null) return StudentHttpResponse.NotFound("Page not found.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO original_hold(image_id, kind, owner_id, worksheet_job)
                SELECT DISTINCT image_id, 'emenda-job', {job}, true FROM shared_original
                WHERE student_id={student} AND image_id=ANY({input.Pages})
                ON CONFLICT (image_id, kind, owner_id) DO UPDATE SET worksheet_job=true
                """, ct);
            await tx.CommitAsync(ct);
            return StudentHttpResponse.Ok(pages);
        }).RequireAuthorization(MistakeIntegrationAuthorization.OriginalsHoldPolicy);
    }

    internal static async Task<Page[]?> GetAsync(StudentDbContext db, string student, Guid[] ids, CancellationToken ct)
    {
        var found = await db.Database.SqlQuery<Page>($"""
            SELECT o.image_id AS "ImageId", o.sha256 AS "Sha256", o.mime_type AS "ContentType",
                o.byte_length AS "Length", p.width AS "Width", p.height AS "Height", p.orientation AS "Orientation"
            FROM shared_original o JOIN worksheet_page p USING(image_id)
            WHERE o.student_id={student} AND o.image_id=ANY({ids})
            """).ToDictionaryAsync(p => p.ImageId, ct);
        return ids.All(found.ContainsKey) ? ids.Select(id => found[id]).ToArray() : null;
    }

    internal static async Task DescribeAsync(StudentDbContext db, Guid id, (int Width, int Height, int? Orientation) dimensions, CancellationToken ct)
    {
        var (width, height, orientation) = dimensions;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO worksheet_page VALUES({id},{width},{height},{orientation})
            ON CONFLICT DO NOTHING
            """, ct);
    }

    private static async Task<IResult> UploadAsync(Guid student, HttpRequest request, StudentDbContext db,
        SharedOriginalStore store, CancellationToken ct)
    {
        if (request.ContentType is not ("image/jpeg" or "image/png")) return Results.StatusCode(415);
        if (request.ContentLength > SharedOriginalStore.MaxBytes) return Results.StatusCode(413);
        if (!await db.StudentProfiles.AnyAsync(p => p.Id == student, ct)) return StudentHttpResponse.NotFound("Student not found.");
        try
        {
            var bytes = await SharedOriginalStore.ReadBoundedAsync(request.Body, SharedOriginalStore.MaxBytes, ct);
            if (SharedOriginalStore.DetectMime(bytes) != request.ContentType) return StudentHttpResponse.BadRequest("Invalid photo.");
            var dimensions = GuardedImageDecoder.InspectDimensions(bytes);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await store.LockStudentAsync(student.ToString(), ct);
            var image = await store.RegisterLockedAsync(student.ToString(), bytes, ct);
            await DescribeAsync(db, image.ImageId, dimensions, ct);
            await tx.CommitAsync(ct);
            return StudentHttpResponse.Ok(new { image.ImageId });
        }
        catch (Exception e) when (e is ArgumentException or ImageMagick.MagickException)
        { return StudentHttpResponse.BadRequest("Invalid worksheet photo."); }
    }
}
