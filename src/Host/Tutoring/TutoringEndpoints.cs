using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Host.Tutoring;

internal static class TutoringEndpoints
{
    private sealed record Submission(Guid? ConversationId, TutorMessage[]? Messages, Guid? ReviewOf);
    private const int MaxBody = 128 * 1024 * 1024;

    internal static void AddTutoring(this IServiceCollection services)
    {
        services.AddScoped<TutoringStore>();
    }

    internal static void MapTutoring(this WebApplication app)
    {
        var api = app.MapGroup("/api/students/{student:guid}/tutoring");
        api.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            http.Response.Headers.CacheControl = "private, no-store";
            // The private student API trusts the Portal network. Recheck its account assertion
            // against the mapping on every request. Browser and agent credentials have no access.
            var asserted = http.Request.Headers["X-Ruoyu-Account-Id"];
            if (http.Request.Headers.ContainsKey("Origin") || http.Request.Headers.ContainsKey("Authorization")
                || asserted.Count != 1 || string.IsNullOrWhiteSpace(asserted[0])) return Results.Unauthorized();
            var account = asserted[0];
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                size.MaxRequestBodySize = MaxBody;
            var store = http.RequestServices.GetRequiredService<TutoringStore>();
            var student = Guid.Parse((string)http.Request.RouteValues["student"]!);
            var db = http.RequestServices.GetRequiredService<StudentDbContext>();
            if (!await db.StudentUserMappings.AnyAsync(m => m.StudentId == student && m.UserId == account, http.RequestAborted))
                return Results.NotFound();
            await store.ExpireAsync(student, http.RequestAborted);
            try { return await next(ctx); }
            catch (Exception e) when (e is IOException or Minio.Exceptions.MinioException or HttpRequestException or ArgumentException)
            {
                return Error(503, "CONVERSATIONS_UNAVAILABLE");
            }
            catch (TutoringConflict error)
            {
                return Error(error.Message switch
                {
                    "CONVERSATION_NOT_FOUND" or "EXECUTION_NOT_FOUND" => 404,
                    "INVALID_REQUEST" => 400,
                    "PAYLOAD_TOO_LARGE" => 413, _ => 409
                }, error.Message);
            }
        });
        api.MapGet("/conversations", (Guid student, TutoringStore store, CancellationToken ct)
            => store.ListAsync(student, null, null, 0, int.MaxValue, ct));
        api.MapGet("/conversations/{id:guid}", Detail);
        api.MapGet("/executions/{id:guid}", (Guid student, Guid id, TutoringStore store, CancellationToken ct)
            => Execution(student, id, false, store, ct));
        api.MapPost("/executions/{id:guid}/stop", (Guid student, Guid id, TutoringStore store, CancellationToken ct)
            => Execution(student, id, true, store, ct));
        api.MapGet("/executions/{id:guid}/events", Watch);
        api.MapPost("/chat", (Guid student, HttpContext http, TutoringStore store)
            => Start(student, null, http, store));
        api.MapPost("/executions/{id:guid}/resume", (Guid student, Guid id, HttpContext http, TutoringStore store)
            => Start(student, id, http, store));
        api.MapPut("/executions/{id:guid}/progress", Save);
        api.MapPut("/conversations/{conversation:guid}/title", FinishTitleAsync);
    }

    private sealed record Checkpoint(string Status, string Answer, string? ErrorCode);

    private static async Task<IResult> Save(Guid student, Guid id, HttpContext http, TutoringStore store, CancellationToken ct)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = 256 * 1024;
        Checkpoint? update;
        try { update = await http.Request.ReadFromJsonAsync<Checkpoint>(ct); }
        catch (JsonException) { return Error(400, "INVALID_REQUEST"); }
        if (update is not { Answer: not null, Status: "running" or "completed" or "failed" or "interrupted" }
            || update.Answer.Contains('\0') || update.Answer.EnumerateRunes().Count() > 20_000
            || update.ErrorCode is not (null or "AGENT_ERROR" or "AGENT_UNAVAILABLE" or "EXECUTION_TIMEOUT" or "UPSTREAM_BUSY")
            || update.Status == "completed" && string.IsNullOrWhiteSpace(update.Answer))
            return Error(400, "INVALID_REQUEST");
        var saved = await store.SaveAsync(student, id, update.Answer, update.Status, update.ErrorCode, ct);
        if (saved == TutoringStore.SaveResult.Rejected)
            return await store.ProgressAsync(student, id, ct) == null
                ? Error(404, "EXECUTION_NOT_FOUND") : Error(409, "EXECUTION_STATE_CHANGED");
        if (saved == TutoringStore.SaveResult.TitleRequested)
            http.Response.Headers["X-Tutoring-Title-Requested"] = "1";
        return Results.NoContent();
    }

    private sealed record TitleResult(Guid ExecutionId, string? Title);

    private static async Task<IResult> FinishTitleAsync(Guid student, Guid conversation, TitleResult result,
        TutoringStore store, CancellationToken ct)
    {
        var title = result.Title?.Trim();
        if (result.ExecutionId == Guid.Empty || title != null &&
            (title.Length == 0 || title.Any(char.IsControl) || title.EnumerateRunes().Count() > 80))
            return Error(400, "INVALID_REQUEST");
        if (await store.FinishTitleAsync(student, conversation, result.ExecutionId, title, ct) == 1)
            return Results.NoContent();
        return await store.LatestAsync(student, conversation, ct) == Guid.Empty
            ? Error(404, "CONVERSATION_NOT_FOUND") : Error(409, "TITLE_STATE_CHANGED");
    }

    private static IResult Error(int status, string code) =>
        Results.Json(new { error = new { code, message = "Tutoring request could not be processed." } }, statusCode: status);

    private static object Project(TutorAttempt row) => row.Status == "completed"
        ? new { row.Id, row.ConversationId, row.Status, answer = "", row.UpdatedAt, row.ReviewOf }
        : new { row.Id, row.ConversationId, row.Status, row.Answer, row.ErrorCode, row.UpdatedAt, row.ReviewOf, inputs = row.Questions() };

    private static IEnumerable<object> Transcript(IEnumerable<TutorAttempt> completed) => completed.SelectMany(row =>
        row.Questions().Append<object>(new { role = "assistant", content = row.Answer, executionId = row.Id, row.ReviewOf }));

    private static async Task<IResult> Execution(Guid student, Guid id, bool stop, TutoringStore store, CancellationToken ct)
    {
        if (stop) await store.StopAsync(student, id, ct);
        var attempt = (await store.AttemptsAsync(student, null, id, false, ct)).SingleOrDefault();
        return attempt == null ? Error(404, "EXECUTION_NOT_FOUND") : Results.Ok(Project(attempt));
    }

    private static async Task<IResult> Detail(Guid student, Guid id, TutoringStore store, StudentDbContext db, CancellationToken ct)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var summary = (await store.ListAsync(student, id, null, 0, 1, ct)).SingleOrDefault();
        if (summary == null) return Error(404, "CONVERSATION_NOT_FOUND");
        var completed = await store.AttemptsAsync(student, id, null, true, ct);
        var latest = await store.LatestAsync(student, id, ct);
        var current = completed.LastOrDefault()?.Id == latest ? completed[^1]
            : (await store.AttemptsAsync(student, id, latest, false, ct)).Single();
        return Results.Ok(new { summary.Id, summary.Title, summary.TitlePending, summary.CreatedAt, summary.UpdatedAt,
            messages = Transcript(completed), execution = Project(current) });
    }

    private static bool Valid(TutorMessage? message, bool normalize)
    {
        if (message is not { Role: "user", Content: not null } || message.Content.Contains('\0')
            || message.Content.EnumerateRunes().Count() > 2000) return false;
        if (message.Image is not string image) return !string.IsNullOrWhiteSpace(message.Content);
        if (image.Length > (normalize ? 41943070 : 13981039) || !(image.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal)
            || image.StartsWith("data:image/png;base64,", StringComparison.Ordinal)
            || image.StartsWith("data:image/webp;base64,", StringComparison.Ordinal)
            || normalize && new[] {"heic","heif","avif","bmp"}.Any(x => image.StartsWith($"data:image/{x};base64,", StringComparison.Ordinal)))) return false;
        var data = image.AsSpan(image.IndexOf(',') + 1);
        return System.Buffers.Text.Base64.IsValid(data, out var bytes) && bytes > 0 && bytes <= (normalize ? 30 : 10) * 1024 * 1024;
    }

    private static async Task<IResult> Start(Guid student, Guid? retry, HttpContext http, TutoringStore store)
    {
        var ct = http.RequestAborted;
        var id = Guid.NewGuid();
        Guid? conversation = null;
        TutorMessage[] questions = [];
        Guid? reviewOf = null;
        if (http.Request.Headers.TryGetValue("X-Client-Execution-Id", out var proposed)
            && (!Guid.TryParseExact(proposed.ToString(), "D", out id) || id.Version != 4))
            return Error(400, "INVALID_REQUEST");
        if (retry == null)
        {
            Submission? body;
            try { body = await http.Request.ReadFromJsonAsync<Submission>(ct); }
            catch (JsonException) { return Error(400, "INVALID_REQUEST"); }
            if (body?.ReviewOf is not null)
            {
                // A review records no question of its own.
                if (body.ConversationId is null || body.Messages is not null) return Error(400, "INVALID_REQUEST");
            }
            else if (body?.Messages is not { Length: >= 1 and <= 9 } batch || batch.Any(q => !Valid(q, http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("Orientation:Enabled"))))
                return Error(400, "INVALID_REQUEST");
            else questions = batch;
            reviewOf = body.ReviewOf;
            conversation = body.ConversationId;
        }
        var admission = await store.AdmitAsync(student, id, conversation, retry, questions, "ai-tutor", ct, reviewOf);
        return Results.Ok(admission);
    }

    private static void Headers(HttpContext http, Guid id, Guid conversation)
    {
        http.Response.Headers["X-Conversation-Id"] = conversation.ToString("D");
        http.Response.Headers["X-Execution-Id"] = id.ToString("D");
        http.Response.ContentType = "text/event-stream; charset=utf-8";
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
    }

    private static async Task Send(HttpContext http, string name, object value)
    {
        if (http.RequestAborted.IsCancellationRequested) return;
        var data = JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        wait.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await http.Response.WriteAsync($"event: {name}\ndata: {data}\n\n", wait.Token);
            await http.Response.Body.FlushAsync(wait.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { http.Abort(); }
    }

    private static async Task<IResult> Watch(Guid student, Guid id, HttpContext http, TutoringStore store, CancellationToken ct)
    {
        var state = await store.ProgressAsync(student, id, ct);
        if (state == null) return Error(404, "EXECUTION_NOT_FOUND");
        Headers(http, id, state.ConversationId);
        await Send(http, "snapshot", new { text = state.Answer, reasoning = "" });
        var ticks = 0;
        while (state.Status == "running")
        {
            await Task.Delay(500, ct);
            if (++ticks % 10 == 0)
            {
                await store.ExpireAsync(student, ct);
                await Send(http, "status", new { retrying = false });
            }
            var next = await store.ProgressAsync(student, id, ct);
            if (next == null) return Results.Empty;
            if (next.Answer.Length > state.Answer.Length) await Send(http, "text", new { text = next.Answer[state.Answer.Length..] });
            state = next;
        }
        await Send(http, "terminal", new { state.Status, state.ErrorCode });
        return Results.Empty;
    }
}
