using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http.Features;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Service;

namespace Ruoyu.Study.Student.Host.Agents;

internal static class AgentAccess
{
    private sealed record AgentRoute(string Protocol);
    private static readonly Dictionary<string, string> Required = new()
    {
        ["list_students"] = "students:read",
        ["get_student_context"] = "students:read",
        ["list_analysis_reports"] = "reports:read",
        ["get_analysis_report"] = "reports:read",
        ["list_report_revisions"] = "reports:read",
        ["get_report_material"] = "reports:materials",
        ["create_analysis_report"] = "reports:write",
        ["revise_analysis_report"] = "reports:write",
        ["get_listening_calendar"] = "listening:read",
        ["get_listening_day"] = "listening:read"
    };

    internal static bool Allows(AgentKey key, string name) =>
        Required.TryGetValue(name, out var scope) && key.Has(scope)
        && (scope != "reports:materials" || key.Has("reports:read"));

    internal static AgentKey Current(IServiceProvider? services) =>
        services?.GetRequiredService<IHttpContextAccessor>().HttpContext?.Features.Get<AgentKey>()
        ?? throw new McpException("需要有效的 Studia Key。");

    internal static void AddStudiaAgents(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<StudentTools>();
        services.AddMcpServer()
            .WithHttpTransport(o => o.Stateless = true)
            .WithTools<StudentTools>()
            .WithTools<ReportTools>()
            .WithRequestFilters(filters =>
            {
                filters.AddListToolsFilter(next => async (request, ct) =>
                {
                    var key = Current(request.Services);
                    var result = await next(request, ct);
                    return new ListToolsResult { Tools = result.Tools.Where(t => Allows(key, t.Name)).ToList() };
                });
                filters.AddCallToolFilter(next => async (request, ct) =>
                {
                    if (!Allows(Current(request.Services), request.Params!.Name))
                        return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "无权使用该工具。" }] };
                    return await next(request, ct);
                });
            });
    }

    internal static void MapStudiaAgents(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<AgentRoute>() is not { } route)
            {
                await next();
                return;
            }
            context.Response.Headers.CacheControl = "private, no-store";
            var req = context.Request;
            if (req.Headers.ContainsKey("Origin"))
            {
                context.Response.StatusCode = 403;
                return;
            }
            var headers = req.Headers.Authorization;
            AgentKey? key = null;
            if (headers.Count == 1 && AuthenticationHeaderValue.TryParse(headers[0], out var auth)
                && auth.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) && auth.Parameter is { } token)
            {
                var db = context.RequestServices.GetRequiredService<StudentDbContext>();
                key = await new AgentKeyStore(db).AuthenticateAsync(token, route.Protocol, context.RequestAborted);
            }
            if (key is null)
            {
                context.Response.Headers.WWWAuthenticate = "Bearer";
                context.Response.StatusCode = 401;
                return;
            }
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = Math.Min(limit.MaxRequestBodySize ?? long.MaxValue, 20 * 1024 * 1024);
            context.Features.Set(key);
            await next();
        });
        app.MapMcp("/mcp").WithMetadata(new AgentRoute("mcp"));
        var http = app.MapGroup("/agent/v1/students").WithMetadata(new AgentRoute("http"));
        http.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (McpException) { return Results.NotFound(); }
            catch (TextbookAudioException e) { return Results.StatusCode(e.Status); }
        });
        http.MapGet("/", (StudentTools tools, CancellationToken ct) => tools.List(ct));
        http.MapGet("/{id:guid}", (Guid id, StudentTools tools, CancellationToken ct) => tools.Context(id, ct));
        http.MapGet("/{id:guid}/listening-calendar", (Guid id, string? month, StudentTools tools, CancellationToken ct)
            => tools.Calendar(id, ct, month));
        http.MapGet("/{id:guid}/listening-days/{date}", (Guid id, string date, int? page, StudentTools tools, CancellationToken ct)
            => tools.Day(id, date, ct, page ?? 1));
    }
}
