using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Service;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// Listening sessions against real PostgreSQL and the actual Student route, with a fake Doctheca (ADR-0022).
/// Requires STUDENT_SCAN_TEST_CONNECTION (same dedicated-admin contract as the other Student PostgreSQL suites).
/// </summary>
public sealed partial class TextbookListeningPostgresTests
{
    private const string Document = "aaaaaaaa-0000-4000-8000-000000000001";
    private const string Unit = "bbbbbbbb-0000-4000-8000-000000000001";
    private const string SectionA = "bbbbbbbb-0000-4000-8000-000000000002";
    private const string SectionB = "bbbbbbbb-0000-4000-8000-000000000003";
    private const string Audio1 = "cccccccc-0000-4000-8000-000000000001";
    private const string Audio3 = "cccccccc-0000-4000-8000-000000000003";
    private static readonly Guid Visit = Guid.Parse("dddddddd-0000-4000-8000-000000000001");

    private static object Report(string scope = SectionA, string node = SectionA, string audio = Audio1, long listened = 3000,
        long position = 3000, long? duration = 90000, bool completed = false, Guid? visit = null, string document = Document) =>
        new
        {
            visitId = visit ?? Visit,
            documentId = document,
            scopeNodeId = scope,
            nodeId = node,
            audioId = audio,
            listenedMs = listened,
            maxPositionMs = position,
            durationMs = duration,
            completed
        };

    [Fact]
    public async Task FirstReportChecksDocthecaAndSnapshotsNamesLaterReportsOnlyMoveForwardAsync()
    {
        await using var f = await Fixture.CreateAsync();
        var session = Guid.NewGuid();
        using (var created = await f.PutAsync(session, Report(scope: Unit)))
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        Assert.Equal(new[] { $"/internal/v1/structure-nodes/{SectionA}/audio", $"/internal/v1/documents/{Document}/structure",
            "/internal/v1/documents?hasAudio=true&pageSize=100" }, f.Doctheca.Paths);
        var row = await f.RowAsync(session);
        Assert.Equal(("人教版九年级英语", "Unit 1", "Unit 1 > Section A", "Section", "Unit1SectionA1a.mp3"),
            (row.DocumentTitle, row.ScopePath, row.NodePath, row.LevelName, row.FileName));
        Assert.Equal((Visit, f.StudentId, Guid.Parse(Unit), Guid.Parse(SectionA), Guid.Parse(Audio1)), (row.VisitId, row.StudentId, row.ScopeNodeId, row.NodeId, row.AudioId));
        Assert.Equal(3000, row.ListenedMs);
        Assert.Equal(f.Clock.GetUtcNow().AddMilliseconds(-3000), row.StartedAt);

        f.Clock.Advance(TimeSpan.FromSeconds(60));
        using (var later = await f.PutAsync(session, Report(scope: Unit, listened: 50_000, position: 52_000, duration: null))) Assert.Equal(HttpStatusCode.NoContent, later.StatusCode);
        using (var stale = await f.PutAsync(session, Report(scope: Unit, listened: 40_000, position: 41_000, duration: 1))) Assert.Equal(HttpStatusCode.NoContent, stale.StatusCode);
        row = await f.RowAsync(session);
        Assert.Equal((50_000L, 52_000L, (long?)90_000, false), (row.ListenedMs, row.MaxPositionMs, row.DurationMs, row.Completed));

        // Real time since the start (63 s) plus 5 s tolerance caps an inflated report.
        using (var inflated = await f.PutAsync(session, Report(scope: Unit, listened: 999_999, position: 90_000, completed: true))) Assert.Equal(HttpStatusCode.NoContent, inflated.StatusCode);
        row = await f.RowAsync(session);
        Assert.Equal((68_000L, true), (row.ListenedMs, row.Completed));
        Assert.Equal(3, f.Doctheca.Paths.Count);
    }

    [Fact]
    public async Task FirstReportListeningIsCappedAndConcurrentFirstReportsCreateOneRowAsync()
    {
        await using var f = await Fixture.CreateAsync();
        var capped = Guid.NewGuid();
        using (var response = await f.PutAsync(capped, Report(listened: 600_000))) Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(TextbookListeningService.InitialAllowanceMs, (await f.RowAsync(capped)).ListenedMs);

        var raced = Guid.NewGuid();
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => f.PutAsync(raced, Report(listened: 1000 + i))));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        foreach (var response in responses) response.Dispose();
        Assert.Equal("1", await f.ScalarAsync($"SELECT count(*) FROM textbook_listening_session WHERE id='{raced}'"));
    }

    [Theory]
    [InlineData(SectionA, SectionB, Audio1)] // node outside the selected scope
    [InlineData(SectionB, SectionB, Audio1)] // audio not linked to the node
    [InlineData("bbbbbbbb-0000-4000-8000-0000000000ff", SectionA, Audio1)] // scope not in the tree
    public async Task ContentThatDoesNotMatchDocthecaIsNotFoundAndNotStoredAsync(string scope, string node, string audio)
    {
        await using var f = await Fixture.CreateAsync();
        using var response = await f.PutAsync(Guid.NewGuid(), Report(scope: scope, node: node, audio: audio));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("TEXTBOOK_AUDIO_NOT_FOUND", await response.Content.ReadAsStringAsync());
        Assert.Equal("0", await f.ScalarAsync("SELECT count(*) FROM textbook_listening_session"));
    }

    [Fact]
    public async Task OtherDocumentAndDocthecaFailuresAreNotStoredAsync()
    {
        await using var f = await Fixture.CreateAsync();
        using (var other = await f.PutAsync(Guid.NewGuid(), Report(document: "aaaaaaaa-0000-4000-8000-000000000009")))
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        f.Doctheca.Status = 503;
        using (var down = await f.PutAsync(Guid.NewGuid(), Report())) Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Equal("0", await f.ScalarAsync("SELECT count(*) FROM textbook_listening_session"));
    }

    [Fact]
    public async Task ASessionBelongsToOneStudentVisitAndRecordingAsync()
    {
        await using var f = await Fixture.CreateAsync();
        var session = Guid.NewGuid();
        using (var created = await f.PutAsync(session, Report())) Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        var other = Guid.NewGuid(); await f.SeedStudentAsync(other);
        foreach (var (student, body) in new (Guid?, object)[] { (null, Report(audio: Audio3, node: SectionB, scope: SectionB)),
            (null, Report(visit: Guid.NewGuid())), (null, Report(scope: Unit)), (other, Report()) })
        {
            using var response = await f.PutAsync(session, body, student);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("TEXTBOOK_LISTENING_CONFLICT", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(3000, (await f.RowAsync(session)).ListenedMs);
    }

    [Fact]
    public async Task UnknownStudentIsNotFoundAsync()
    {
        await using var f = await Fixture.CreateAsync();
        using var response = await f.PutAsync(Guid.NewGuid(), Report(), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("0", await f.ScalarAsync("SELECT count(*) FROM textbook_listening_session"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"visitId\":\"00000000-0000-0000-0000-000000000000\",\"documentId\":\"" + Document + "\",\"scopeNodeId\":\"" + SectionA + "\",\"nodeId\":\"" + SectionA + "\",\"audioId\":\"" + Audio1 + "\",\"listenedMs\":1,\"maxPositionMs\":1,\"durationMs\":null,\"completed\":false}")]
    [InlineData("{\"visitId\":\"" + "dddddddd-0000-4000-8000-000000000001" + "\",\"documentId\":\"" + Document + "\",\"scopeNodeId\":\"" + SectionA + "\",\"nodeId\":\"" + SectionA + "\",\"audioId\":\"" + Audio1 + "\",\"listenedMs\":-1,\"maxPositionMs\":1,\"durationMs\":null,\"completed\":false}")]
    [InlineData("{\"visitId\":\"" + "dddddddd-0000-4000-8000-000000000001" + "\",\"documentId\":\"" + Document + "\",\"scopeNodeId\":\"" + SectionA + "\",\"nodeId\":\"" + SectionA + "\",\"audioId\":\"" + Audio1 + "\",\"listenedMs\":\"1\",\"maxPositionMs\":1,\"durationMs\":null,\"completed\":false}")]
    [InlineData("{\"visitId\":\"" + "dddddddd-0000-4000-8000-000000000001" + "\",\"documentId\":\"" + Document + "\",\"scopeNodeId\":\"" + SectionA + "\",\"nodeId\":\"" + SectionA + "\",\"audioId\":\"" + Audio1 + "\",\"listenedMs\":1,\"maxPositionMs\":1,\"durationMs\":0,\"completed\":false}")]
    [InlineData("{\"visitId\":\"" + "dddddddd-0000-4000-8000-000000000001" + "\",\"documentId\":\"" + Document + "\",\"scopeNodeId\":\"" + SectionA + "\",\"nodeId\":\"" + SectionA + "\",\"audioId\":\"" + Audio1 + "\",\"listenedMs\":1,\"maxPositionMs\":1,\"completed\":false}")]
    public async Task InvalidReportsNeverReachDocthecaOrTheDatabaseAsync(string body)
    {
        await using var f = await Fixture.CreateAsync();
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/textbook-audio/listening/{Guid.NewGuid()}?studentId={f.StudentId}")
        { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var response = await f.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        foreach (var path in new[] { $"/api/textbook-audio/listening/not-a-guid?studentId={f.StudentId}", $"/api/textbook-audio/listening/{Guid.NewGuid()}" })
        {
            using var invalid = await f.Client.PutAsJsonAsync(path, Report());
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        Assert.Empty(f.Doctheca.Paths);
        Assert.Equal("0", await f.ScalarAsync("SELECT count(*) FROM textbook_listening_session"));
    }

    [Fact]
    public async Task EffectiveViewDropsShortVisitsAndRapidSwitchesAsync()
    {
        await using var f = await Fixture.CreateAsync();
        Guid shortVisit = Guid.NewGuid(), longVisit = Guid.NewGuid();
        var rows = new (Guid Visit, long Ms)[] { (shortVisit, 20_000), (shortVisit, 3_000), (shortVisit, 6_000), (longVisit, 25_000), (longVisit, 4_000), (longVisit, 10_000) };
        foreach (var (visit, ms) in rows)
            await f.ExecuteAsync($"""
                INSERT INTO textbook_listening_session VALUES ('{Guid.NewGuid()}','{visit}','{f.StudentId}','{Document}','{SectionA}','{SectionA}','{Audio1}',
                  't','s','n','Section','f.mp3',{ms},{ms},NULL,false,now(),now())
                """);
        Assert.Equal("[[3000, false, 29000], [6000, false, 29000], [20000, false, 29000], [4000, false, 39000], [10000, true, 39000], [25000, true, 39000]]",
            await f.ScalarAsync($"""
                SELECT jsonb_agg(jsonb_build_array(listened_ms, effective, visit_listened_ms) ORDER BY visit_id = '{longVisit}', listened_ms)::text
                FROM textbook_listening_effective_session
                """));
    }

    [Fact]
    public async Task ModelSnapshotMatchesTheEntityModelAndStudentDeletionCascadesAsync()
    {
        await using var f = await Fixture.CreateAsync();
        await using (var context = f.Context()) Assert.False(context.Database.HasPendingModelChanges());
        using (var created = await f.PutAsync(Guid.NewGuid(), Report())) Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        await f.ExecuteAsync($"DELETE FROM student_profile WHERE id='{f.StudentId}'");
        Assert.Equal("0", await f.ScalarAsync("SELECT count(*) FROM textbook_listening_session"));
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 25, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeDoctheca : HttpMessageHandler
    {
        internal ConcurrentQueue<string> PathQueue { get; } = new();
        internal List<string> Paths => PathQueue.ToList();
        internal int Status = 200;
        private static string Node(string id, string level, string name, string path, int audio, string children = "") =>
            $"{{\"id\":\"{id}\",\"levelId\":\"{Guid.NewGuid()}\",\"levelName\":\"{level}\",\"name\":\"{name}\",\"path\":\"{path}\",\"startSequence\":null,\"endSequence\":null,\"startPageNumber\":null,\"endPageNumber\":null,\"audioCount\":{audio},\"children\":[{children}]}}";
        private static string AudioList(string node, string audio, string file) =>
            $"{{\"documentFileId\":\"{Document}\",\"parseId\":null,\"nodeId\":\"{node}\",\"items\":[{{\"id\":\"{audio}\",\"fileName\":\"{file}\",\"contentType\":\"audio/mpeg\",\"sizeBytes\":1,\"playback\":{{\"url\":\"/internal/v1/structure-nodes/{node}/audio/{audio}/content?token=t\",\"expiresAt\":\"2035-01-01T00:00:00Z\",\"expiresInSeconds\":300}}}}]}}";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            PathQueue.Enqueue(path);
            var data = path switch
            {
                _ when Status != 200 => null,
                "/internal/v1/documents?hasAudio=true&pageSize=100" =>
                    $"{{\"items\":[{{\"id\":\"{Document}\",\"title\":\"人教版九年级英语\",\"subject\":\"英语\",\"grade\":\"G9\",\"structureDefinitionId\":null,\"structureDefinitionName\":null,\"audioCount\":3}}],\"nextPageToken\":null}}",
                $"/internal/v1/documents/{Document}/structure" =>
                    $"{{\"documentFileId\":\"{Document}\",\"parseId\":null,\"nodes\":[{Node(Unit, "Unit", "Unit 1", "Unit 1", 0, Node(SectionA, "Section", "Section A", "Unit 1 > Section A", 1) + "," + Node(SectionB, "Section", "Section B", "Unit 1 > Section B", 1))}]}}",
                $"/internal/v1/structure-nodes/{SectionA}/audio" => AudioList(SectionA, Audio1, "Unit1SectionA1a.mp3"),
                $"/internal/v1/structure-nodes/{SectionB}/audio" => AudioList(SectionB, Audio3, "Unit1SectionB1a.mp3"),
                _ => null
            };
            return Task.FromResult(data is null
                ? new HttpResponseMessage((HttpStatusCode)(Status != 200 ? Status : 404)) { Content = new StringContent("{\"success\":false,\"errorCode\":\"DOCTHECA_INTERNAL_DOCUMENT_NOT_FOUND\"}") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"success\":true,\"data\":" + data + "}", Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _admin, _name, _connection;
        private WebApplication _app = null!;
        internal FakeDoctheca Doctheca { get; } = new();
        internal Clock Clock { get; } = new();
        internal Guid StudentId { get; } = Guid.NewGuid();
        internal HttpClient Client { get; private set; } = null!;

        private Fixture(string admin, string name)
        {
            _admin = admin; _name = name;
            _connection = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        }

        internal static async Task<Fixture> CreateAsync()
        {
            var admin = Environment.GetEnvironmentVariable("STUDENT_SCAN_TEST_CONNECTION");
            if (string.IsNullOrWhiteSpace(admin)) throw Xunit.Sdk.SkipException.ForSkip("Set STUDENT_SCAN_TEST_CONNECTION to a dedicated PostgreSQL admin connection string.");
            var name = "student_listening_" + Guid.NewGuid().ToString("N");
            await using (var connection = new NpgsqlConnection(admin))
            {
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
                await command.ExecuteNonQueryAsync();
            }
            var f = new Fixture(admin, name);
            await using (var context = f.Context()) await context.Database.MigrateAsync();
            await f.SeedStudentAsync(f.StudentId);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = Path.GetTempPath() });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Doctheca:BaseUrl"] = "http://doctheca.example" });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
            builder.Services.AddDbContext<StudentDbContext>(options => options.UseNpgsql(f._connection));
            builder.Services.AddTextbookAudio(builder.Configuration);
            builder.Services.AddHttpClient(DocthecaClient.JsonClient).ConfigurePrimaryHttpMessageHandler(() => f.Doctheca);
            builder.Services.AddScoped<ITextbookListeningRepository, TextbookListeningRepository>();
            builder.Services.AddScoped<TextbookListeningService>();
            builder.Services.AddScoped<IListeningCalendarRepository, ListeningCalendarRepository>();
            builder.Services.AddScoped<ListeningCalendarService>();
            builder.Services.AddSingleton<TimeProvider>(f.Clock);
            f._app = builder.Build(); f._app.UseTextbookAudioNoStore(); f._app.MapTextbookAudioHttpEndpoints(); f._app.MapListeningCalendar(); await f._app.StartAsync();
            f.Client = new HttpClient { BaseAddress = new Uri(f._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            return f;
        }

        internal StudentDbContext Context() => new(new DbContextOptionsBuilder<StudentDbContext>().UseNpgsql(_connection).Options);

        internal Task<HttpResponseMessage> PutAsync(Guid session, object body, Guid? student = null) =>
            Client.PutAsJsonAsync($"/api/textbook-audio/listening/{session}?studentId={student ?? StudentId}", body);

        internal async Task SeedStudentAsync(Guid id)
        {
            await using var context = Context();
            context.StudentProfiles.Add(new StudentProfileEntity { Id = id, Name = "listener", Grade = 9, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await context.SaveChangesAsync();
        }

        internal async Task<TextbookListeningSessionEntity> RowAsync(Guid id)
        {
            await using var context = Context();
            return await context.TextbookListeningSessions.AsNoTracking().SingleAsync(e => e.Id == id);
        }

        internal async Task ExecuteAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connection); await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection); await command.ExecuteNonQueryAsync();
        }

        internal async Task<string> ScalarAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connection); await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection); return (await command.ExecuteScalarAsync())?.ToString() ?? string.Empty;
        }

        public async ValueTask DisposeAsync()
        {
            Client?.Dispose();
            if (_app is not null) await _app.DisposeAsync();
            NpgsqlConnection.ClearAllPools();
            await using var connection = new NpgsqlConnection(_admin); await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP DATABASE \"{_name}\" WITH (FORCE)", connection); await command.ExecuteNonQueryAsync();
        }
    }
}
