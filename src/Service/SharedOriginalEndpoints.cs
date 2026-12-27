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

    private static IResult ChatDescriptor(OriginalDescriptor image) => StudentHttpResponse.Ok(new { image.ImageId, image.Sha256, image.MimeType, image.ByteLength });

    private static void MapHolder(RouteGroupBuilder group, string kind)
    {
        var post = group.MapPost("", async (HttpContext http, string studentId, Guid owner, SharedOriginalStore store, IConfiguration config, CancellationToken ct) =>
        {
            if (owner == Guid.Empty || !Enabled(config, studentId)) return StudentHttpResponse.NotFound("Original intake unavailable.");
            var limit = kind == "chat" ? GuardedImageDecoder.MaxQuestionBytes : SharedOriginalStore.MaxBytes;
            if (http.Request.ContentLength > limit) return Results.StatusCode(413);
            try
            {
                var bytes = await SharedOriginalStore.ReadBoundedAsync(http.Request.Body, limit, ct, http.Request.ContentLength);
                var mime = SharedOriginalStore.DetectMime(bytes);
                if (mime == null || mime != http.Request.ContentType || kind == "emenda-job" && mime == "image/webp") return StudentHttpResponse.BadRequest("Invalid original media type.");
                if (kind == "chat") { using var decoded = GuardedImageDecoder.LoadQuestion(bytes); }
                var image = await store.HoldAsync(studentId, kind, owner, bytes, ct);
                return kind == "chat" ? ChatDescriptor(image) : StudentHttpResponse.Ok(image);
            }
            catch (Exception e) when (e is ArgumentException or ImageMagick.MagickException) { return StudentHttpResponse.BadRequest("Invalid original image."); }
        });
        var get = group.MapGet("/{imageId:guid}", async (HttpContext http, string studentId, Guid owner, Guid imageId, SharedOriginalStore store, CancellationToken ct) =>
        {
            var image = await store.HeldAsync(studentId, kind, owner, imageId, ct);
            if (image == null) return StudentHttpResponse.NotFound("Original not found.");
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Bytes(await store.VerifiedBytesAsync(image, ct), image.MimeType);
        });
        if (kind == "emenda-job")
        {
            var release = group.MapDelete("/{imageId:guid}", async (string studentId, Guid owner, Guid imageId, SharedOriginalStore store, CancellationToken ct) =>
            { await store.ReleaseAsync(studentId, kind, owner, imageId, ct); return StudentHttpResponse.Ok(); });
            foreach (var endpoint in new[] { post, get, release }) endpoint.RequireAuthorization(MistakeIntegrationAuthorization.OriginalsHoldPolicy);
        }
    }
}
