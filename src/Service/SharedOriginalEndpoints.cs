using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Service;

internal static class SharedOriginalEndpoints
{
    internal static IServiceCollection AddSharedOriginals(this IServiceCollection services) => services.AddScoped<SharedOriginalStore>();

    internal static bool Enabled(IConfiguration config, string student) => student.Length is > 0 and <= 36 &&
        config.GetSection("SharedOriginals:EnabledStudents").GetChildren().Any(item => item.Value == student);

    internal static ValueTask<object?> PortalOnly(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var http = invocation.HttpContext;
        var key = http.RequestServices.GetRequiredService<IConfiguration>()["SharedOriginals:PortalKey"];
        var auth = http.Request.Headers.Authorization;
        if (key is not { Length: >=32 } || string.IsNullOrWhiteSpace(key) || auth.Count != 1 || auth[0] is not { Length: <=4096 } header || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(key)), SHA256.HashData(Encoding.UTF8.GetBytes(header[7..]))))
            return ValueTask.FromResult<object?>(Results.Unauthorized());
        return next(invocation);
    }

    internal static void MapSharedOriginalEndpoints(this IEndpointRouteBuilder app)
    {
        var chat = app.MapGroup("/api/students/{studentId}/conversations/{owner:guid}/originals").AddEndpointFilter(PortalOnly);
        var job = app.MapGroup("/api/students/{studentId}/emenda-jobs/{owner:guid}/originals");
        MapHolder(chat, "chat");
        MapHolder(job, "emenda-job");
    }

    private static IResult ChatDescriptor(OriginalDescriptor image) => StudentHttpResponse.Ok(new { image.ImageId, image.Sha256, image.MimeType, image.ByteLength });

    private static void MapHolder(RouteGroupBuilder group, string kind)
    {
        var post = group.MapPost("", async (HttpContext http, string studentId, Guid owner, SharedOriginalStore store, StudentDbContext db, IConfiguration config, CancellationToken ct) =>
        {
            // Only canonical profile UUIDs can own pages admitted by the worksheet upload API.
            if (owner == Guid.Empty || !Enabled(config, studentId) && !(kind == "emenda-job" && Guid.TryParseExact(studentId, "D", out _) &&
                await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS(SELECT FROM original_hold h JOIN worksheet_page p USING(image_id)
                    JOIN shared_original o USING(image_id) WHERE h.kind='emenda-job' AND h.owner_id={owner}
                    AND o.student_id={studentId}) AS "Value"
                    """).SingleAsync(ct))) return StudentHttpResponse.NotFound("Original intake unavailable.");
            var limit = kind == "chat" ? GuardedImageDecoder.MaxQuestionBytes : SharedOriginalStore.MaxBytes;
            if (http.Request.ContentLength > limit) return Results.StatusCode(413);
            try
            {
                var bytes = await SharedOriginalStore.ReadBoundedAsync(http.Request.Body, limit, ct);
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
