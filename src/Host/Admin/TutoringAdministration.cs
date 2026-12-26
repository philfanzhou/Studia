using Microsoft.AspNetCore.Mvc;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Host.Admin;

internal static class TutoringAdministration
{
    internal sealed record ChangeRequest(string? Reason);

    internal static void MapTutoringAdministration(this RouteGroupBuilder console)
    {
        var api = console.MapGroup("/students/{student:guid}/tutoring/conversations");
        api.MapGet("/", async (Guid student, bool? deleted, int? page, TutoringStore store, CancellationToken ct) =>
        {
            if (page is < 1 or > 100000) return Results.BadRequest();
            var rows = await store.ListForAdminAsync(student, deleted ?? false, page ?? 1, ct);
            return Results.Ok(new { items = rows.Take(20), hasMore = rows.Count > 20 });
        });
        api.MapDelete("/{conversation:guid}", ChangeAsync).WithMetadata(new RequestSizeLimitAttribute(8192));
        api.MapPost("/{conversation:guid}/restore", ChangeAsync).WithMetadata(new RequestSizeLimitAttribute(8192));
    }

    private static async Task<IResult> ChangeAsync(HttpContext http, Guid student, Guid conversation,
        [FromBody] ChangeRequest? request, TutoringStore store, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirst("sub")?.Value, out var actor) || actor == Guid.Empty)
            return Results.Forbid(authenticationSchemes: [KeyAdministration.Session]);
        var reason = request?.Reason?.Trim();
        if (reason is { Length: > 500 } || reason?.Any(char.IsControl) == true) return Results.BadRequest();
        var result = await store.SetDeletedAsync(student, conversation, HttpMethods.IsDelete(http.Request.Method),
            actor, string.IsNullOrEmpty(reason) ? null : reason, ct);
        return result switch
        {
            TutoringStore.VisibilityResult.Missing => Results.NotFound(),
            TutoringStore.VisibilityResult.Busy => Results.Conflict(new { code = "CONVERSATION_BUSY" }),
            _ => Results.NoContent()
        };
    }
}
