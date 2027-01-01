using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Service;

internal static class SharedOriginalEndpoints
{
    /// <summary>The longest accepted student identifier, the length of a canonical GUID string.</summary>
    private const int MaxStudentIdLength = 36;

    /// <summary>The shortest accepted portal key.</summary>
    private const int MinPortalKeyLength = 32;

    /// <summary>The longest accepted Authorization header.</summary>
    private const int MaxAuthorizationHeaderLength = 4096;

    /// <summary>The Authorization header prefix that carries the portal key.</summary>
    private const string BearerPrefix = "Bearer ";

    internal static IServiceCollection AddSharedOriginals(this IServiceCollection services) => services.AddScoped<SharedOriginalStore>();

    internal static bool Enabled(IConfiguration config, string student) => student.Length is > 0 and <= MaxStudentIdLength &&
        config.GetSection("SharedOriginals:EnabledStudents").GetChildren().Any(item => item.Value == student);

    private static ValueTask<object?> PortalOnly(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var http = invocation.HttpContext;
        var key = http.RequestServices.GetRequiredService<IConfiguration>()["SharedOriginals:PortalKey"];
        var auth = http.Request.Headers.Authorization;
        if (key is not { Length: >= MinPortalKeyLength } || string.IsNullOrWhiteSpace(key) || auth.Count != 1 || auth[0] is not { Length: <= MaxAuthorizationHeaderLength } header || !header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(key)), SHA256.HashData(Encoding.UTF8.GetBytes(header[BearerPrefix.Length..]))))
            return ValueTask.FromResult<object?>(Results.Unauthorized());
        return next(invocation);
    }

    internal static void MapSharedOriginalEndpoints(this IEndpointRouteBuilder app)
    {
        var chat = app.MapGroup("/api/students/{studentId}/conversations/{owner:guid}/originals").AddEndpointFilter(PortalOnly);
        var job = app.MapGroup("/api/students/{studentId}/emenda-jobs/{owner:guid}/originals");
        // Legacy chat holders may predate Studia conversations. A retained hold on a
        // hidden Studia conversation must not grant access through this route.
        chat.AddEndpointFilter(async (invocation, next) =>
        {
            var http = invocation.HttpContext;
            var route = http.Request.RouteValues;
            if (Guid.TryParse(route["studentId"]?.ToString(), out var student)
                && Guid.TryParse(route["owner"]?.ToString(), out var owner))
            {
                var db = http.RequestServices.GetRequiredService<StudentDbContext>();
                if (await db.Database.SqlQuery<Guid>($"""
                    SELECT id AS "Value" FROM tutoring_conversation
                    WHERE student_id={student} AND id={owner} AND deleted_at IS NOT NULL
                    """).AnyAsync(http.RequestAborted))
                    return StudentHttpResponse.NotFound("Original not found.");
            }
            return await next(invocation);
        });
        MapHolder(chat, "chat");
        MapHolder(job, "emenda-job");
    }

    private static IResult Descriptor(OriginalDescriptor image, string? orientationStatus = null) => StudentHttpResponse.Ok(new
    {
        image.ImageId, image.Revision, image.UploadSha256, image.Sha256, contentSha256 = image.Sha256,
        image.MimeType, image.ByteLength, image.Width, image.Height, orientationStatus
    });

    private static void MapHolder(RouteGroupBuilder group, string kind)
    {
        var post = group.MapPost("", async (HttpContext http, string studentId, Guid owner, SharedOriginalStore store, IConfiguration config, CancellationToken ct) =>
        {
            if (owner == Guid.Empty || !Enabled(config, studentId)) return StudentHttpResponse.NotFound("Original intake unavailable.");
            var limit = store.Orient ? SharedOriginalStore.InputLimit : kind == "chat" ? GuardedImageDecoder.MaxQuestionBytes : SharedOriginalStore.MaxBytes;
            if (http.Request.ContentLength > limit) return Results.StatusCode(413);
            try
            {
                var bytes = await SharedOriginalStore.ReadBoundedAsync(http.Request.Body, limit, ct, http.Request.ContentLength);
                var mime = SharedOriginalStore.DetectMime(bytes);
                if (mime == null || mime != http.Request.ContentType || !store.Orient && (mime is "image/bmp" or "image/avif" or "image/heic" or "image/heif" || kind == "emenda-job" && mime == "image/webp")) return StudentHttpResponse.BadRequest("Invalid original media type.");
                if (!store.Orient && kind == "chat") { using var decoded = GuardedImageDecoder.LoadQuestion(bytes); }
                Guid? requestId = null;
                if (http.Request.Headers.TryGetValue("Idempotency-Key", out var header))
                {
                    if (!Guid.TryParse(header.ToString(), out var id) || id == Guid.Empty)
                        return StudentHttpResponse.BadRequest("Invalid request ID.");
                    requestId = id;
                }
                return Descriptor(await store.HoldAsync(studentId, kind, owner, bytes, ct, requestId));
            }
            catch (OriginalConflict e) { return Results.Conflict(new { code = e.Message }); }
            catch (Exception e) when (e is ArgumentException or ImageMagick.MagickException) { return StudentHttpResponse.BadRequest("Invalid original image."); }
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(SharedOriginalStore.InputLimit));
        if (kind == "chat")
        {
            group.MapPut("/{imageId:guid}/emenda-jobs/{jobId:guid}", async (string studentId, Guid owner,
                Guid imageId, Guid jobId, SharedOriginalStore store, IConfiguration config, CancellationToken ct) =>
            {
                if (!Enabled(config, studentId)) return StudentHttpResponse.NotFound("Original intake unavailable.");
                var image = await store.LinkAsync(studentId, owner, jobId, imageId, ct);
                return image == null ? StudentHttpResponse.NotFound("Original not found.") : Descriptor(image);
            });
        }
        var metadata = group.MapGet("/{imageId:guid}/metadata", async (string studentId, Guid owner, Guid imageId,
            SharedOriginalStore store, CancellationToken ct) =>
        {
            var image = await store.HeldAsync(studentId, kind, owner, imageId, ct);
            if (image == null) return StudentHttpResponse.NotFound("Original not found.");
            var status = await store.ProcessingAsync(studentId,imageId,image.Revision,ct);
            return status == null ? Results.Conflict(new { code = "revision_conflict" }) : Descriptor(image,status);
        });
        var get = group.MapGet("/{imageId:guid}", async (HttpContext http, string studentId, Guid owner, Guid imageId, SharedOriginalStore store, CancellationToken ct) =>
        {
            var image = await store.HeldAsync(studentId, kind, owner, imageId, ct);
            if (image == null) return StudentHttpResponse.NotFound("Original not found.");
            http.Response.Headers.CacheControl = "private, no-store";
            var status = await store.ProcessingAsync(studentId,imageId,image.Revision,ct);
            if (kind == "emenda-job" && status != "complete")
                return Results.StatusCode(status == "failed" ? 422 : 503);
            if (status != "complete") http.Response.Headers["X-Image-Pending"] = "1";
            if (http.Request.Query.TryGetValue("revision", out var revision) && revision.ToString() != image.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return Results.Conflict(new { code = "revision_conflict" });
            return Results.Bytes(await store.VerifiedBytesAsync(image, ct), image.MimeType);
        });
        if (kind == "emenda-job")
        {
            var replace = group.MapPut("/{imageId:guid}/content", async (HttpContext http, string studentId, Guid owner,
                Guid imageId, long expectedRevision, SharedOriginalStore store, CancellationToken ct) =>
            {
                if (expectedRevision <= 0) return StudentHttpResponse.BadRequest("Missing expected revision.");
                try
                {
                    var bytes = await SharedOriginalStore.ReadBoundedAsync(http.Request.Body, SharedOriginalStore.MaxBytes, ct, http.Request.ContentLength);
                    var mime = SharedOriginalStore.DetectMime(bytes);
                    if (mime is not ("image/jpeg" or "image/png") || mime != http.Request.ContentType)
                        return StudentHttpResponse.BadRequest("Invalid original media type.");
                    GuardedImageDecoder.InspectDimensions(bytes);
                    using var decoded = GuardedImageDecoder.Load(bytes);
                    var updated = await store.ReplaceAsync(studentId, kind, owner, imageId, expectedRevision, bytes, ct);
                    return updated == null ? StudentHttpResponse.NotFound("Original not found.") : Descriptor(updated);
                }
                catch (OriginalConflict e) { return Results.Conflict(new { code = e.Message }); }
                catch (Exception e) when (e is ArgumentException or ImageMagick.MagickException)
                { return StudentHttpResponse.BadRequest("Invalid original image."); }
            });
            var release = group.MapDelete("/{imageId:guid}", async (string studentId, Guid owner, Guid imageId, SharedOriginalStore store, CancellationToken ct) =>
            { await store.ReleaseAsync(studentId, kind, owner, imageId, ct); return StudentHttpResponse.Ok(); });
            foreach (var endpoint in new[] { post, get, metadata, replace, release }) endpoint.RequireAuthorization(MistakeIntegrationAuthorization.OriginalsHoldPolicy);
        }
    }
}
