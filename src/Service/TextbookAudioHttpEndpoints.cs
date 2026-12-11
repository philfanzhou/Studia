using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ruoyu.Study.Student.Service;

/// <summary>Read-only trusted-consumer routes over Doctheca; the Portal verifies account/student linkage.</summary>
public static partial class TextbookAudioHttpEndpoints
{
    // A 50-level structure tree nests beyond the default serializer depth of 64.
    private const int MaxJsonDepth = 256;
    private const int MaxRangeHeaderLength = 64;
    private const int JsonTimeoutSeconds = 5;
    private const int ContentTimeoutSeconds = 40;

    private static readonly JsonSerializerOptions ResponseJsonOptions = new(JsonSerializerDefaults.Web) { MaxDepth = MaxJsonDepth };
    private static readonly JsonSerializerOptions ReportJsonOptions = new(JsonSerializerDefaults.Web)
    { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict };

    /// <summary>Cookie-free, nonredirecting transports: 5 s for JSON including the body; 40 s to response headers for bytes.</summary>
    public static IServiceCollection AddTextbookAudio(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DocthecaOptions>(configuration.GetSection(DocthecaOptions.SectionName));
        services.AddHttpClient(DocthecaClient.JsonClient, client => client.Timeout = TimeSpan.FromSeconds(JsonTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
        // Byte requests carry the playback token in the query, so this client has no request logging.
        services.AddHttpClient(DocthecaClient.ContentClient, client => client.Timeout = TimeSpan.FromSeconds(ContentTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddSingleton<DocthecaClient>();
        return services;
    }

    public static IApplicationBuilder UseTextbookAudioNoStore(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/api/textbook-audio"))
            context.Response.OnStarting(() =>
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers.XContentTypeOptions = "nosniff";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                return Task.CompletedTask;
            });
        await next(context);
    });

    public static IEndpointRouteBuilder MapTextbookAudioHttpEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/textbook-audio");
        group.MapGet("/documents", (HttpContext context, DocthecaClient doctheca, CancellationToken ct) =>
            ReadAsync(context, [], _ => doctheca.GetDocumentsAsync(ct)));
        group.MapGet("/documents/{documentId}/structure", (string documentId, HttpContext context, DocthecaClient doctheca, CancellationToken ct) =>
            ReadAsync(context, [documentId], ids => doctheca.GetStructureAsync(ids[0], ct)));
        group.MapGet("/nodes/{nodeId}/audio", (string nodeId, HttpContext context, DocthecaClient doctheca, CancellationToken ct) =>
            ReadAsync(context, [nodeId], ids => doctheca.GetNodeAudioAsync(ids[0], ct)));
        group.MapGet("/nodes/{nodeId}/audio/{audioId}/playback", (string nodeId, string audioId, HttpContext context, DocthecaClient doctheca, CancellationToken ct) =>
            ReadAsync(context, [nodeId, audioId], ids => doctheca.GetPlaybackAsync(ids[0], ids[1], ct)));
        group.MapGet("/nodes/{nodeId}/audio/{audioId}/content", ContentAsync);
        group.MapPut("/listening/{sessionId}", ListeningAsync);
        return app;
    }

    private static async Task<IResult> ReadAsync<T>(HttpContext context, string[] values, Func<Guid[], Task<T>> read)
    {
        if (!TryIds(values, out var ids) || !context.Request.Query.TryGetValue("studentId", out var student) || student.Count != 1
            || !TryId(student[0], out _)) return Error(400);
        try
        {
            return Results.Json(new { success = true, data = await read(ids).ConfigureAwait(false) }, ResponseJsonOptions);
        }
        catch (TextbookAudioException error) { return Error(error.Status); }
    }

    // Cumulative listening progress (ADR-0022); repeated or out-of-order reports are harmless.
    private static async Task<IResult> ListeningAsync(string sessionId, HttpContext context, [FromServices] TextbookListeningService listening,
        CancellationToken ct)
    {
        if (!TryIds([sessionId], out var ids) || !context.Request.Query.TryGetValue("studentId", out var student) || student.Count != 1
            || !TryId(student[0], out var studentId)) return Error(400);
        TextbookListeningReport? report;
        try { report = await context.Request.ReadFromJsonAsync<TextbookListeningReport>(ReportJsonOptions, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return Error(400); }
        if (report is not { IsValid: true }) return Error(400);
        try
        {
            await listening.ReportAsync(studentId, ids[0], report, ct).ConfigureAwait(false);
            return Results.NoContent();
        }
        catch (TextbookAudioException error) { return Error(error.Status); }
    }

    // The token is the playback capability; no studentId exists because a media element cannot add one.
    private static async Task<IResult> ContentAsync(string nodeId, string audioId, HttpContext context, DocthecaClient doctheca,
        CancellationToken ct)
    {
        if (!TryIds([nodeId, audioId], out var ids) || !context.Request.Query.TryGetValue("token", out var token) || token.Count != 1)
            return Error(400);
        try
        {
            await doctheca.RelayContentAsync(ids[0], ids[1], token[0] ?? "", Range(context.Request),
                upstream => WriteContentAsync(context, upstream, ct), ct).ConfigureAwait(false);
            return Results.Empty;
        }
        catch (TextbookAudioException error) when (!context.Response.HasStarted) { return Error(error.Status); }
    }

    private static async Task WriteContentAsync(HttpContext context, HttpResponseMessage upstream, CancellationToken ct)
    {
        var status = (int)upstream.StatusCode;
        var type = upstream.Content.Headers.ContentType?.MediaType;
        if (status != StatusCodes.Status416RangeNotSatisfiable && !DocthecaClient.IsAudioType(type)) throw new TextbookAudioException(503);
        Stream body;
        try { body = await upstream.Content.ReadAsStreamAsync(ct).ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException or IOException) { ct.ThrowIfCancellationRequested(); throw new TextbookAudioException(503); }
        await using (body)
        {
            var response = context.Response;
            response.StatusCode = status;
            response.Headers.AcceptRanges = "bytes";
            if (upstream.Content.Headers.ContentRange is { } range) response.Headers.ContentRange = range.ToString();
            if (status == StatusCodes.Status416RangeNotSatisfiable) return;
            response.ContentType = type;
            response.ContentLength = upstream.Content.Headers.ContentLength;
            try { await body.CopyToAsync(response.Body, ct).ConfigureAwait(false); }
            catch (Exception error) when (error is HttpRequestException or IOException && !ct.IsCancellationRequested)
            {
                // Bytes may already be sent: never append JSON to a truncated stream.
                context.Abort();
            }
        }
    }

    // Forward one well-formed single byte range; anything else is ignored and yields the full representation.
    private static string? Range(HttpRequest request) => request.Headers.Range is { Count: 1 } values
        && values[0] is { Length: <= MaxRangeHeaderLength } value && SingleRange().IsMatch(value) ? value : null;

    private static bool TryIds(string[] values, out Guid[] ids)
    {
        ids = new Guid[values.Length];
        for (var i = 0; i < values.Length; i++)
            if (!TryId(values[i], out ids[i])) return false;
        return true;
    }

    private static bool TryId(string? value, out Guid id) => Guid.TryParseExact(value, "D", out id) && id != Guid.Empty;

    private static IResult Error(int status) => Results.Json(new
    {
        success = false,
        code = new TextbookAudioException(status).Code,
        message = status == 400 ? "Textbook audio request is invalid." : "Textbook audio request could not be completed."
    }, statusCode: status);

    [GeneratedRegex("^bytes=(?:[0-9]{1,18}-[0-9]{0,18}|-[0-9]{1,18})$")]
    private static partial Regex SingleRange();
}
