using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Ruoyu.Study.LoginQuotes;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// The student sign-in page's rotation pool of motivational lines. User Portal reads one random
/// enabled line for its sign-in page and manages the pool from its administration console.
/// </summary>
public static class LoginQuoteHttpEndpoints
{
    public const int MaxBatch = 50;

    private const int DefaultGenerateCount = 10;

    public sealed record AddRequest(IReadOnlyList<string?>? Texts, string? Source);
    public sealed record UpdateRequest(bool? Enabled);
    public sealed record GenerateRequest(int? Count, string? Theme);

    public static IEndpointRouteBuilder MapLoginQuoteHttpEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/login-quotes");

        group.MapGet("/random", async (ILoginQuoteRepository quotes, CancellationToken ct)
            => StudentHttpResponse.Ok(new { text = await quotes.RandomEnabledAsync(ct) }));

        group.MapGet("", async (ILoginQuoteRepository quotes, LoginQuoteGenerator generator, CancellationToken ct)
            => StudentHttpResponse.Ok(new { items = await quotes.ListAsync(ct), aiConfigured = generator.IsConfigured }));

        group.MapPost("", async (AddRequest request, ILoginQuoteRepository quotes, TimeProvider clock, CancellationToken ct) =>
        {
            var source = request.Source ?? LoginQuoteText.SourceManual;
            if (source is not (LoginQuoteText.SourceAi or LoginQuoteText.SourceManual)) return StudentHttpResponse.BadRequest("Unknown source");
            if (request.Texts is not { Count: > 0 and <= MaxBatch }) return StudentHttpResponse.BadRequest($"Between 1 and {MaxBatch} lines are required");
            var texts = request.Texts.Select(LoginQuoteText.Normalize).ToList();
            if (texts.Any(t => t is null)) return StudentHttpResponse.BadRequest($"Each line must be 2 to {LoginQuoteText.MaxLength} characters");
            var added = await quotes.AddAsync(texts.Distinct().ToList()!, source, clock.GetUtcNow(), ct);
            return StudentHttpResponse.Ok(new { added, skipped = texts.Count - added.Count });
        });

        group.MapPut("/{id:guid}", async (Guid id, UpdateRequest request, ILoginQuoteRepository quotes, CancellationToken ct) =>
        {
            if (request.Enabled is not { } enabled) return StudentHttpResponse.BadRequest("enabled is required");
            return await quotes.SetEnabledAsync(id, enabled, ct) ? StudentHttpResponse.Ok() : StudentHttpResponse.NotFound("Login quote not found");
        });

        group.MapDelete("/{id:guid}", async (Guid id, ILoginQuoteRepository quotes, CancellationToken ct)
            => await quotes.DeleteAsync(id, ct) ? StudentHttpResponse.Ok() : StudentHttpResponse.NotFound("Login quote not found"));

        // Candidates only: nothing is stored until an administrator adds the ones they pick.
        group.MapPost("/generate", async (GenerateRequest request, LoginQuoteGenerator generator, ILoginQuoteRepository quotes, CancellationToken ct) =>
        {
            var count = request.Count ?? DefaultGenerateCount;
            if (count is < 1 or > LoginQuoteGenerator.MaxCount) return StudentHttpResponse.BadRequest($"count must be 1 to {LoginQuoteGenerator.MaxCount}");
            if (request.Theme?.Length > LoginQuoteGenerator.MaxThemeLength) return StudentHttpResponse.BadRequest("theme is too long");
            try
            {
                var existing = (await quotes.ListAsync(ct)).Select(q => q.Text).ToList();
                return StudentHttpResponse.Ok(new { candidates = await generator.GenerateAsync(count, request.Theme, existing, ct) });
            }
            catch (LoginQuoteGenerationException ex)
            {
                return Results.Json(new { success = false, errorKind = ex.Kind, message = ex.Kind },
                    statusCode: ex.Kind == "ai_not_configured" ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status502BadGateway);
            }
        });

        return app;
    }
}
