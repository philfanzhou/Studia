using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Ruoyu.Study.Common.Learning;
namespace Ruoyu.Study.Student.Service;

public static class ListeningCalendarHttpEndpoints
{
    // Request limits: a listening-pass report is a small fixed shape and the day list is paged.
    private const int MaxReportBodyBytes = 4096;
    private const int MinCalendarYear = 1970;
    private const int MaxCalendarYear = 9998;
    private const int DefaultPage = 1;
    private const int MinPage = 1;
    private const int MaxPage = 100000;
    private const int DefaultPageSize = 50;
    private const int MinPageSize = 1;
    private const int MaxPageSize = 100;

    private static readonly JsonSerializerOptions ReportOptions = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static IEndpointRouteBuilder MapListeningCalendar(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/textbook-audio");
        group.MapPut("/listening-passes/{id}", async (string id, HttpContext context, ListeningCalendarService service, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(id, "D", out var session) || session == Guid.Empty || !Student(context, out var student) || context.Request.ContentLength > MaxReportBodyBytes) return Error(400);
            ListeningPassReport? report;
            try { report = await context.Request.ReadFromJsonAsync<ListeningPassReport>(ReportOptions, ct); } catch (JsonException) { return Error(400); }
            if (report is null || !report.IsValid) return Error(400);
            try { await service.ReportAsync(student, session, report, ct); return Results.NoContent(); }
            catch (TextbookAudioException e) { return Error(e.Status); }
        });
        group.MapGet("/listening-calendar", async (HttpContext context, ListeningCalendarService service, TimeProvider clock, CancellationToken ct) =>
        {
            if (!Student(context, out var student)) return Error(400);
            var today = LearningDay.Today(clock);
            var month = new DateOnly(today.Year, today.Month, 1);
            if (context.Request.Query.TryGetValue("month", out var values) && (values.Count != 1 || !DateOnly.TryParseExact(values[0] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month))) return Error(400);
            if (month.Year is < MinCalendarYear or > MaxCalendarYear) return Error(400);
            try { return Results.Ok(new { success = true, data = await service.CalendarAsync(student, month, ct) }); } catch (TextbookAudioException e) { return Error(e.Status); }
        });
        group.MapGet("/listening-days/{date}", async (string date, HttpContext context, ListeningCalendarService service, CancellationToken ct) =>
        {
            if (!Student(context, out var student) || !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day.Year is < MinCalendarYear or > MaxCalendarYear
                || !Integer(context, "page", DefaultPage, MinPage, MaxPage, out var page) || !Integer(context, "pageSize", DefaultPageSize, MinPageSize, MaxPageSize, out var size)) return Error(400);
            try { return Results.Ok(new { success = true, data = await service.DetailsAsync(student, day, page, size, ct) }); } catch (TextbookAudioException e) { return Error(e.Status); }
        });
        return app;
    }
    private static bool Student(HttpContext c, out Guid id) { id = default; return c.Request.Query.TryGetValue("studentId", out var v) && v.Count == 1 && Guid.TryParse(v[0], out id) && id != Guid.Empty; }
    private static bool Integer(HttpContext c, string name, int fallback, int min, int max, out int value) { value = fallback; return !c.Request.Query.TryGetValue(name, out var v) || (v.Count == 1 && int.TryParse(v[0], out value) && value >= min && value <= max); }
    private static IResult Error(int status) => Results.Json(new { success = false, code = status == 409 ? "TEXTBOOK_LISTENING_CONFLICT" : status == 400 ? "TEXTBOOK_AUDIO_INVALID_REQUEST" : status == 404 ? "TEXTBOOK_AUDIO_NOT_FOUND" : "TEXTBOOK_AUDIO_UNAVAILABLE", message = "Listening request could not be completed." }, statusCode: status);
}
