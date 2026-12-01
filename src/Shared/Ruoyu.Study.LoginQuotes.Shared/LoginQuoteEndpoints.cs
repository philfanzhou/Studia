using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Common.Ai;

namespace Ruoyu.Study.LoginQuotes;

public static class LoginQuoteServiceCollectionExtensions
{
    public const string AiClientName = "LoginQuoteAi";

    /// <summary>
    /// Registers a Portal's sign-in rotation pool over its own DbContext (which must call
    /// <see cref="LoginQuoteModel.AddLoginQuotes"/>) and the optional AI provider for candidates.
    /// </summary>
    public static IServiceCollection AddLoginQuotes<TContext>(this IServiceCollection services, IConfiguration configuration, LoginQuoteAudience audience)
        where TContext : DbContext
    {
        var options = configuration.GetSection(LoginQuoteAiOptions.SectionName).Get<LoginQuoteAiOptions>() ?? new LoginQuoteAiOptions();
        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ILoginQuoteStore, LoginQuoteStore<TContext>>();
        services.AddHttpClient(AiClientName);
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<LoginQuoteGenerator>>();
            if (options.IsConfigured && !options.IsUsable)
                logger.LogWarning("LoginQuoteAi has a key but no usable BaseUrl or Model; AI candidates are off");
            var client = options.IsUsable
                ? new OpenAiCompatibleClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient(AiClientName), options,
                    sp.GetRequiredService<ILogger<OpenAiCompatibleClient>>())
                : null;
            return new LoginQuoteGenerator(client, options, audience, logger);
        });
        return services;
    }
}

/// <summary>
/// A Portal's sign-in line routes: the anonymous random read for its sign-in page and the pool in
/// its administration console. Answers use the Portals' <c>{ success, data }</c> /
/// <c>{ success, errorCode, message }</c> envelope.
/// </summary>
public static class LoginQuoteEndpointExtensions
{
    public const int MaxBatch = 50;

    public sealed record AddRequest(IReadOnlyList<string?>? Texts, string? Source);
    public sealed record SetRequest(bool? Enabled);
    public sealed record GenerateRequest(int? Count, string? Theme);

    /// <param name="publicPath">The anonymous read, for example <c>/api/auth/login-quote</c>.</param>
    /// <param name="consolePrefix">The console API prefix, for example <c>/teacher/api/console</c>.</param>
    /// <param name="consolePolicy">The console authorization policy.</param>
    public static IEndpointRouteBuilder MapLoginQuotes(this IEndpointRouteBuilder app, string publicPath, string consolePrefix, string consolePolicy)
    {
        app.MapGet(publicPath, async (HttpContext context, ILoginQuoteStore quotes, ILoggerFactory logs, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                return Ok(new { text = await quotes.RandomEnabledAsync(budget.Token) });
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Over the 2 s budget: the sign-in page keeps its default line.
                logs.CreateLogger("LoginQuotes").LogDebug("Login quote read exceeded its budget");
                return Ok(new { text = (string?)null });
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                // A broken pool (missing table, bad connection) must be visible, but the page still renders.
                logs.CreateLogger("LoginQuotes").LogWarning(ex, "Login quote unavailable; the sign-in page shows its default line");
                return Ok(new { text = (string?)null });
            }
        }).AllowAnonymous();

        var console = app.MapGroup(consolePrefix + "/login-quotes").RequireAuthorization(consolePolicy);

        console.MapGet("", async (ILoginQuoteStore quotes, LoginQuoteGenerator generator, CancellationToken ct)
            => Ok(new { items = await quotes.ListAsync(ct), aiConfigured = generator.IsConfigured, maxLength = LoginQuoteText.MaxLength }));

        console.MapPost("", async (HttpContext context, ILoginQuoteStore quotes, TimeProvider clock, CancellationToken ct) =>
        {
            if (await ReadBodyAsync<AddRequest>(context, ct) is not { } request) return Malformed();
            var source = request.Source ?? LoginQuoteText.SourceManual;
            if (source is not (LoginQuoteText.SourceAi or LoginQuoteText.SourceManual)) return Invalid("来源不正确");
            if (request.Texts is not { Count: > 0 and <= MaxBatch }) return Invalid($"一次添加 1 到 {MaxBatch} 句");
            var texts = request.Texts.Select(LoginQuoteText.Normalize).ToList();
            if (texts.Any(t => t is null)) return Invalid($"每句 2 到 {LoginQuoteText.MaxLength} 个字");
            try
            {
                var added = await quotes.AddAsync(texts!, source, clock.GetUtcNow(), ct);
                return Ok(new { added, skipped = texts.Count - added.Count });
            }
            catch (LoginQuoteConflictException)
            {
                return Fail(409, "conflict", "有句子刚刚被其他管理员加入，请刷新后重试");
            }
        });

        console.MapPut("/{id:guid}", async (Guid id, HttpContext context, ILoginQuoteStore quotes, CancellationToken ct) =>
        {
            if (await ReadBodyAsync<SetRequest>(context, ct) is not { } request) return Malformed();
            if (request.Enabled is not { } enabled) return Invalid("缺少启用状态");
            return await quotes.SetEnabledAsync(id, enabled, ct) ? Ok(null) : NotFound();
        });

        console.MapDelete("/{id:guid}", async (Guid id, ILoginQuoteStore quotes, CancellationToken ct)
            => await quotes.DeleteAsync(id, ct) ? Ok(null) : NotFound());

        // Candidates only: nothing is stored until an administrator adds the ones they pick.
        console.MapPost("/generate", async (HttpContext context, LoginQuoteGenerator generator, ILoginQuoteStore quotes, CancellationToken ct) =>
        {
            if (await ReadBodyAsync<GenerateRequest>(context, ct) is not { } request) return Malformed();
            var count = request.Count ?? 10;
            if (count is < 1 or > LoginQuoteGenerator.MaxCount) return Invalid($"一次生成 1 到 {LoginQuoteGenerator.MaxCount} 句");
            var theme = string.IsNullOrWhiteSpace(request.Theme) ? null : request.Theme.Trim();
            if (theme?.Length > LoginQuoteGenerator.MaxThemeLength) return Invalid($"主题不能超过 {LoginQuoteGenerator.MaxThemeLength} 个字");
            try
            {
                var existing = (await quotes.ListAsync(ct)).Select(q => q.Text).ToList();
                return Ok(new { candidates = await generator.GenerateAsync(count, theme, existing, ct) });
            }
            catch (LoginQuoteGenerationException ex) when (ex.Kind == "ai_not_configured")
            {
                return Fail(503, "ai_not_configured", "还没有配置 AI 服务，暂时只能手动添加");
            }
            catch (LoginQuoteGenerationException)
            {
                return Fail(502, "ai_unavailable", "AI 服务暂时不可用，请稍后重试");
            }
        });

        return app;
    }

    // Bodies are read by hand so a malformed one gets the console envelope, not minimal APIs' bare 400.
    private static async Task<T?> ReadBodyAsync<T>(HttpContext context, CancellationToken ct) where T : class
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<T>(ct);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IResult Malformed() => Invalid("提交的内容格式不正确，请刷新后重试");
    private static IResult Ok(object? data) => Results.Json(new { success = true, data });
    private static IResult Invalid(string message) => Fail(400, "invalid_request", message);
    private static IResult NotFound() => Fail(404, "not_found", "这句激励语不存在，可能已被删除");
    private static IResult Fail(int status, string errorCode, string message) => Results.Json(new { success = false, errorCode, message }, statusCode: status);
}
