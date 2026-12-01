using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ruoyu.Study.Student.Database;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed partial class TextbookListeningPostgresTests
{
    [Fact]
    public async Task LegacyReportsUseOriginalVisitThresholdAndDoNotDuplicateOnConcurrentRetriesAsync()
    {
        await using var f = await Fixture.CreateAsync();
        await PrepareCalendarAsync(f);
        var session = Guid.NewGuid();
        using (var first = await f.PutAsync(session, Report(listened: 15000)))
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        f.Clock.Advance(TimeSpan.FromSeconds(15));
        using (var update = await f.PutAsync(session, Report(listened: 25000)))
            Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        var details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=1");
        Assert.Equal(0, details.GetProperty("listenedMs").GetInt64());

        // A later recording makes the same visit effective, including its earlier sessions.
        using (var other = await f.PutAsync(Guid.NewGuid(), Report(listened: 5000)))
            Assert.Equal(HttpStatusCode.NoContent, other.StatusCode);
        var mirrorId = await f.ScalarAsync($"SELECT id FROM textbook_listening_pass WHERE legacy_session_id='{session}'");
        var retries = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => f.PutAsync(session, Report(listened: 24000 + i))));
        foreach (var response in retries)
        {
            using (response) Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=1");
        Assert.Equal(30000, details.GetProperty("listenedMs").GetInt64());
        Assert.Equal(2, details.GetProperty("totalCount").GetInt64());
        Assert.Equal(mirrorId, await f.ScalarAsync($"SELECT id FROM textbook_listening_pass WHERE legacy_session_id='{session}'"));
        Assert.Equal(6, f.Doctheca.Paths.Count); // Each of the two first reports checks content once.

        // The new protocol cannot overwrite a compatibility row, even with matching content IDs.
        using var overwrite = await PutPassAsync(f, Guid.Parse(mirrorId), PassReport(duration: 90000));
        Assert.Equal(HttpStatusCode.Conflict, overwrite.StatusCode);
        await f.ExecuteAsync($"DELETE FROM student_profile WHERE id='{f.StudentId}'");
        Assert.Equal("0", await f.ScalarAsync("SELECT count(*) FROM textbook_listening_pass"));
    }

    [Fact]
    public async Task LegacyElapsedTimePreservesLoopsUnknownDurationStrictTenMinutesAndNativePassesAsync()
    {
        await using var f = await Fixture.CreateAsync();
        await PrepareCalendarAsync(f);
        var session = Guid.NewGuid();
        using (var first = await f.PutAsync(session, Report(listened: 999999, duration: null)))
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal("15000", await f.ScalarAsync($"SELECT listened_ms FROM textbook_listening_pass WHERE legacy_session_id='{session}'"));
        Assert.Equal("True", await f.ScalarAsync($"SELECT duration_ms IS NULL FROM textbook_listening_pass WHERE legacy_session_id='{session}'"));
        f.Clock.Advance(TimeSpan.FromMinutes(10));
        using (var progress = await f.PutAsync(session, Report(listened: 600000, duration: 60000, completed: true)))
            Assert.Equal(HttpStatusCode.NoContent, progress.StatusCode);
        var details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=1");
        Assert.Equal(600000, details.GetProperty("listenedMs").GetInt64());
        Assert.False(details.GetProperty("completed").GetBoolean());
        using (var progress = await f.PutAsync(session, Report(listened: 600001, duration: 1)))
            Assert.Equal(HttpStatusCode.NoContent, progress.StatusCode);
        Assert.Equal("60000", await f.ScalarAsync($"SELECT duration_ms FROM textbook_listening_pass WHERE legacy_session_id='{session}'"));

        var native = Guid.NewGuid();
        using (var begin = await PutPassAsync(f, native, PassReport())) Assert.Equal(HttpStatusCode.NoContent, begin.StatusCode);
        f.Clock.Advance(TimeSpan.FromSeconds(10));
        using (var progress = await PutPassAsync(f, native, PassReport(20000))) Assert.Equal(HttpStatusCode.NoContent, progress.StatusCode);
        details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=1");
        Assert.Equal(620001, details.GetProperty("listenedMs").GetInt64());
        Assert.True(details.GetProperty("completed").GetBoolean());
        Assert.Equal(2, details.GetProperty("totalCount").GetInt64());
    }

    [Fact]
    public async Task UpgradeBackfillsOnlyPostActivationSessionsAndRepeatedStartupPreservesBothSourcesAsync()
    {
        await using var f = await Fixture.CreateAsync();
        await PrepareCalendarAsync(f);
        await using (var db = f.Context())
            await db.Database.GetService<IMigrator>().MigrateAsync("20261027000000_AddListeningCalendar");
        var session = Guid.NewGuid();
        using (var first = await f.PutAsync(session, Report(listened: 15000, duration: 30000))) Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        f.Clock.Advance(TimeSpan.FromSeconds(45));
        using (var update = await f.PutAsync(session, Report(listened: 50000, duration: 30000))) Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        var old = Guid.NewGuid();
        using (var first = await f.PutAsync(old, Report())) Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        await f.ExecuteAsync($"UPDATE textbook_listening_session SET started_at='2026-10-24T23:59:59Z' WHERE id='{old}'");
        var native = Guid.NewGuid();
        await f.ExecuteAsync($"""
            INSERT INTO textbook_listening_pass
              (id,student_id,visit_id,document_id,scope_node_id,node_id,audio_id,document_title,scope_path,node_path,file_name,
               duration_ms,listened_ms,covered_ms,completed,started_at,updated_at)
            SELECT '{native}',student_id,visit_id,document_id,scope_node_id,node_id,audio_id,document_title,scope_path,node_path,file_name,
              60000,20000,20000,false,started_at,updated_at FROM textbook_listening_session WHERE id='{session}'
            """);
        var before = await f.ScalarAsync("SELECT jsonb_agg(to_jsonb(s) ORDER BY id)::text FROM textbook_listening_session s");
        var epoch = await f.ScalarAsync("SELECT started_at FROM listening_calendar_epoch");
        await using (var db = f.Context()) await db.Database.MigrateAsync();
        var after = await f.ScalarAsync("SELECT jsonb_agg(to_jsonb(p) ORDER BY id)::text FROM textbook_listening_pass p");
        await using (var db = f.Context())
        {
            await DatabaseInitializer.InitializeAsync(db, NullLoggerFactory.Instance);
            await DatabaseInitializer.InitializeAsync(db, NullLoggerFactory.Instance);
        }
        Assert.Equal(before, await f.ScalarAsync("SELECT jsonb_agg(to_jsonb(s) ORDER BY id)::text FROM textbook_listening_session s"));
        Assert.Equal(after, await f.ScalarAsync("SELECT jsonb_agg(to_jsonb(p) ORDER BY id)::text FROM textbook_listening_pass p"));
        Assert.Equal(epoch, await f.ScalarAsync("SELECT started_at FROM listening_calendar_epoch"));
        Assert.Equal("0", await f.ScalarAsync($"SELECT count(*) FROM textbook_listening_pass WHERE legacy_session_id='{old}'"));
        var details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=1");
        Assert.Equal(70000, details.GetProperty("listenedMs").GetInt64());
        Assert.Equal(2, details.GetProperty("totalCount").GetInt64());
        Assert.Equal(6, f.Doctheca.Paths.Count);

        await using (var db = f.Context())
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.GetService<IMigrator>().MigrateAsync("20261027000000_AddListeningCalendar"));
            Assert.Equal("Legacy listening calendar records prevent schema downgrade.", error.MessageText);
        }
        Assert.Equal(after, await f.ScalarAsync("SELECT jsonb_agg(to_jsonb(p) ORDER BY id)::text FROM textbook_listening_pass p"));
    }

    [Fact]
    public async Task UpgradeRecoversTheNineRecordingLegacyVisitThatWasMissingFromTheCalendarAsync()
    {
        await using var f = await Fixture.CreateAsync();
        await PrepareCalendarAsync(f);
        await using (var db = f.Context())
            await db.Database.GetService<IMigrator>().MigrateAsync("20261027000000_AddListeningCalendar");
        var durations = new long[] { 162995, 72008, 56669, 66497, 64521, 77220, 76263, 93772, 176740 };
        var listened = new long[] { 325777, 71924, 56699, 66406, 64530, 77057, 76292, 93611, 160028 };
        for (var i = 0; i < listened.Length; i++)
            await f.ExecuteAsync($"""
                INSERT INTO textbook_listening_session VALUES
                  ('{Guid.NewGuid()}','{Visit}','{f.StudentId}','{Document}','{SectionA}','{SectionA}','{Audio1}',
                   'Textbook','Lesson','Section','Section','recording-{i}.mp3',{listened[i]},{durations[i]},
                   {durations[i]},{(i < 8 ? "true" : "false")},'2026-10-25T01:00:00Z','2026-10-25T02:00:00Z')
                """);
        await using (var db = f.Context()) await db.Database.MigrateAsync();
        var details = await ReadCalendarAsync(f, "listening-days/2026-10-25?page=1");
        Assert.Equal(9, details.GetProperty("totalCount").GetInt64());
        Assert.Equal(992324, details.GetProperty("listenedMs").GetInt64());
        Assert.True(details.GetProperty("completed").GetBoolean());
    }

    [Fact]
    public async Task LegacyMirrorFailureRollsBackTheOriginalProgressAsync()
    {
        await using var f = await Fixture.CreateAsync();
        await PrepareCalendarAsync(f);
        var session = Guid.NewGuid();
        using (var first = await f.PutAsync(session, Report(listened: 15000))) Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        await f.ExecuteAsync("ALTER TABLE textbook_listening_pass ADD CONSTRAINT test_mirror_failure CHECK (listened_ms < 40000)");
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        using (var failed = await f.PutAsync(session, Report(listened: 50000))) Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(15000, (await f.RowAsync(session)).ListenedMs);
        Assert.Equal("15000", await f.ScalarAsync($"SELECT listened_ms FROM textbook_listening_pass WHERE legacy_session_id='{session}'"));
    }

    [Fact]
    public async Task LegacySessionKeepsItsBeijingStartDayAcrossMidnightAsync()
    {
        await using var f = await Fixture.CreateAsync();
        await PrepareCalendarAsync(f);
        f.Clock.Advance(TimeSpan.FromHours(7) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(50));
        var session = Guid.NewGuid();
        using (var first = await f.PutAsync(session, Report(listened: 5000))) Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        f.Clock.Advance(TimeSpan.FromSeconds(40));
        using (var update = await f.PutAsync(session, Report(listened: 40000))) Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        var calendar = await ReadCalendarAsync(f);
        var days = calendar.GetProperty("days").EnumerateArray().ToArray();
        Assert.Equal(40000, days[24].GetProperty("listenedMs").GetInt64());
        Assert.Equal(0, days[25].GetProperty("listenedMs").GetInt64());
    }
}
