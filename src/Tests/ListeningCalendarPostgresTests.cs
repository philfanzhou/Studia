using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ruoyu.Study.Common.Learning;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed partial class TextbookListeningPostgresTests
{
    private static object PassReport(long ms = 0, long duration = 60000, bool completed = false, long? covered = null) =>
        new
        {
            visitId = Visit,
            documentId = Guid.Parse(Document),
            scopeNodeId = Guid.Parse(SectionA),
            nodeId = Guid.Parse(SectionA),
            audioId = Guid.Parse(Audio1),
            listenedMs = ms,
            coveredMs = covered ?? ms,
            durationMs = duration,
            completed
        };
    private static async Task PrepareCalendarAsync(Fixture f)
    {
        await f.ExecuteAsync("UPDATE listening_calendar_epoch SET started_at='2026-10-25T00:00:00Z'; UPDATE student_profile SET created_at='2026-10-24T00:00:00Z'");
    }
    private static Task<HttpResponseMessage> PutPassAsync(Fixture f, Guid id, object body) =>
        f.Client.PutAsJsonAsync($"/api/textbook-audio/listening-passes/{id}?studentId={f.StudentId}", body);
    private static async Task<JsonElement> ReadCalendarAsync(Fixture f, string suffix = "listening-calendar?month=2026-10")
    {
        using var response = await f.Client.GetAsync($"/api/textbook-audio/{suffix}&studentId={f.StudentId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    [Theory]
    [InlineData(60000, 19999, false, 19999, 0)]
    [InlineData(60000, 20000, false, 20000, 20000)]
    [InlineData(60000, 25000, false, 25000, 25000)]
    [InlineData(20000, 20000, true, 20000, 20000)]
    [InlineData(15000, 15000, false, 15000, 0)]
    [InlineData(15000, 15000, true, 14000, 0)]
    [InlineData(15000, 15000, true, 15000, 15000)]
    public async Task CalendarUsesIndependentPassThresholdAndFullShortRecordingCoverage(long duration, long ms, bool complete, long coverage, long expected)
    {
        await using var f = await Fixture.CreateAsync(); await PrepareCalendarAsync(f);
        var id = Guid.NewGuid(); using (var start = await PutPassAsync(f, id, PassReport(duration: duration))) Assert.Equal(HttpStatusCode.NoContent, start.StatusCode);
        f.Clock.Advance(TimeSpan.FromMilliseconds(ms / 2 + 1));
        using (var update = await PutPassAsync(f, id, PassReport(ms, duration, complete, coverage))) Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        var calendar = await ReadCalendarAsync(f);
        var day = calendar.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == "2026-10-25");
        Assert.Equal(expected, day.GetProperty("listenedMs").GetInt64());
        var details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=1&pageSize=50");
        Assert.Equal(expected > 0 ? 1 : 0, details.GetProperty("totalCount").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await PutPassAsync(f, id, PassReport(ms, duration + 1, complete, coverage))).StatusCode);
    }
    [Fact]
    public async Task CalendarQueriesReturnConnectionsBeforeTheNextOperation()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PrepareCalendarAsync(fixture);
        await using var context = fixture.Context();
        var repository = new Ruoyu.Study.Student.Database.Repositories.ListeningCalendarRepository(context);
        var student = await context.StudentProfiles.Select(row => row.Id).FirstAsync();
        Assert.NotNull(await repository.TrackingFromAsync(student, default));
        Assert.Equal(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
        await repository.TotalsAsync(student, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), default);
        Assert.Equal(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
        await repository.DetailsAsync(student, new DateOnly(2026, 10, 25), 1, 10, default);
        Assert.Equal(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
        Assert.Null(await repository.FindAsync(Guid.NewGuid(), default));
        Assert.Equal(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    [Fact]
    public async Task CalendarStrictTenMinutesDistinctRepeatsPaginationLegacyExclusionAndMonotonicReports()
    {
        await using var f = await Fixture.CreateAsync(); await PrepareCalendarAsync(f);
        using (var legacy = await f.PutAsync(Guid.NewGuid(), Report())) Assert.Equal(HttpStatusCode.NoContent, legacy.StatusCode);
        for (var i = 0; i < 24; i++)
        {
            var id = Guid.NewGuid(); using var begin = await PutPassAsync(f, id, PassReport()); f.Clock.Advance(TimeSpan.FromSeconds(13));
            using var update = await PutPassAsync(f, id, PassReport(25000)); using var duplicate = await PutPassAsync(f, id, PassReport(24000));
        }
        var details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=2&pageSize=5");
        Assert.Equal(600000, details.GetProperty("listenedMs").GetInt64()); Assert.False(details.GetProperty("completed").GetBoolean());
        Assert.Equal(600000, details.GetProperty("goalMs").GetInt64());
        Assert.Equal(24, details.GetProperty("totalCount").GetInt64()); Assert.Equal(5, details.GetProperty("items").GetArrayLength());
        var extra = Guid.NewGuid(); using var registration = await PutPassAsync(f, extra, PassReport()); f.Clock.Advance(TimeSpan.FromSeconds(10)); using var progress = await PutPassAsync(f, extra, PassReport(20000));
        var calendar = await ReadCalendarAsync(f); var day = calendar.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == "2026-10-25");
        Assert.True(day.GetProperty("completed").GetBoolean()); Assert.Equal(620000, day.GetProperty("listenedMs").GetInt64());
        Assert.Equal(600000, calendar.GetProperty("goalMs").GetInt64());
        var before = await ReadCalendarAsync(f, "listening-days/2026-10-24?page=1&pageSize=50");
        Assert.Equal(600000, before.GetProperty("goalMs").GetInt64()); Assert.Equal(JsonValueKind.Null, before.GetProperty("listenedMs").ValueKind);
        var old = calendar.GetProperty("days")[0]; Assert.Equal("noData", old.GetProperty("state").GetString()); Assert.Equal(JsonValueKind.Null, old.GetProperty("listenedMs").ValueKind);
        await f.ExecuteAsync($"DELETE FROM student_profile WHERE id='{f.StudentId}'"); Assert.Equal("0", await f.ScalarAsync("SELECT count(*) FROM textbook_listening_pass"));
    }
    [Fact]
    public async Task CrossMidnightPassKeepsServerStartDayAndRejectsProgressBeforeRegistration()
    {
        await using var f = await Fixture.CreateAsync(); await PrepareCalendarAsync(f); f.Clock.Advance(TimeSpan.FromHours(7) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(50));
        var id = Guid.NewGuid(); Assert.Equal(HttpStatusCode.BadRequest, (await PutPassAsync(f, id, PassReport(20000))).StatusCode);
        using var start = await PutPassAsync(f, id, PassReport()); f.Clock.Advance(TimeSpan.FromSeconds(30)); using var update = await PutPassAsync(f, id, PassReport(30000));
        var calendar = await ReadCalendarAsync(f); Assert.Equal("2026-10-26", calendar.GetProperty("today").GetString());
        var days = calendar.GetProperty("days").EnumerateArray().ToArray(); Assert.Equal(30000, days[24].GetProperty("listenedMs").GetInt64()); Assert.Equal(0, days[25].GetProperty("listenedMs").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Client.GetAsync($"/api/textbook-audio/listening-days/2026-10-25?studentId={f.StudentId}&page=0")).StatusCode);
    }
}
