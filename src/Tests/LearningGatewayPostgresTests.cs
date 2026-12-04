using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Service;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class LearningGatewayPostgresTests
{
    [Fact]
    public async Task GatewayProvisionsExistingAndNewProfilesAndOnlyForwardsMappedRoutes()
    {
        await using var db = await StudentPostgresFixture.CreateAsync();
        var existing = Guid.NewGuid();
        await db.SqlAsync($"INSERT INTO student_profile VALUES ('{existing}','Gateway fixture',1,now(),now())");
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Lexarbor:BaseUrl"] = "https://lexarbor.example",
            ["Lexarbor:Learning:ApiKey"] = "fixture-learning-key",
        });
        LearningProvider.Register(builder.Services, db.Connection);
        var store = Guid.NewGuid();
        var remote = new RecordingHandler(store);
        builder.Services.AddHttpClient(nameof(LearningProvider)).ConfigurePrimaryHttpMessageHandler(() => remote);
        await using var app = builder.Build();
        app.MapLearningGateway();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address + "/api/vocabulary/") };
        client.DefaultRequestHeaders.Add("Authorization", "Bearer fixture-portal-token");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync($"students/{existing}/plan")).StatusCode);
        var routes = app.Services.GetRequiredService<LearningRoutingDatabase>();
        await routes.BindAsync(store.ToString());
        await routes.BindAsync(store.ToString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => routes.BindAsync(Guid.NewGuid().ToString()));
        var fresh = Guid.NewGuid();
        await db.SqlAsync($"INSERT INTO student_profile VALUES ('{fresh}','New fixture',1,now(),now())");
        foreach (var student in new[] { existing, fresh })
        {
            var path = $"students/{student}/overview?tzOffsetMinutes=480";
            Assert.Equal("provider response", await client.GetStringAsync(path));
            Assert.Equal("provider response", await client.GetStringAsync(path));
            Assert.Single(remote.Requests.Where(r => r.Path == $"/learning/v1/learners/{student}"));
            Assert.Contains(remote.Requests, r => r.Path == "/learning/v1/api/vocabulary/" + path);
        }
        var roster = new { studentIds = new[] { fresh, existing } };
        (await client.PostAsJsonAsync("roster/summary", roster)).EnsureSuccessStatusCode();
        Assert.Equal("/learning/v1/api/vocabulary/roster/summary", remote.Requests.Last().Path);
        Assert.Equal(JsonSerializer.Serialize(roster), remote.Requests.Last().Body);
        var beforeInvalid = remote.Requests.Count;
        foreach (var invalid in new[] { Array.Empty<Guid>(), [Guid.Empty], [existing, existing],
                     Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToArray() })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("roster/summary", new { studentIds = invalid })).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("roster/summary",
            new { studentIds = new[] { existing, Guid.NewGuid() } })).StatusCode);
        Assert.Equal(beforeInvalid, remote.Requests.Count);
        var payload = """{"planIds":["00000000-0000-0000-0000-000000000001"]}""";
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("plans/batch-get",
            new StringContent(payload, Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Contains(remote.Requests, r => r.Body == payload && r.Path.EndsWith("/plans/batch-get"));
        var notebook = $"students/{fresh}/notebook";
        foreach (var path in new[] { $"{notebook}/summary", $"{notebook}/query?keyword=a%26b&recent=true&page=2" })
        {
            Assert.Equal("provider response", await client.GetStringAsync(path));
            Assert.Equal("/learning/v1/api/vocabulary/" + path, remote.Requests.Last().Path);
        }
        var membership = new { keys = new[] { new { wordKey = "observe", meaningKey = "watch" } } };
        (await client.PostAsJsonAsync($"{notebook}/membership", membership)).EnsureSuccessStatusCode();
        Assert.Equal("/learning/v1/api/vocabulary/" + notebook + "/membership", remote.Requests.Last().Path);
        Assert.Equal(JsonSerializer.Serialize(membership), remote.Requests.Last().Body);
        var screening = $"students/{fresh}/screening";
        var screenId = Guid.NewGuid();
        foreach (var path in new[] { screening, $"{screening}/candidates?page=2" })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
            Assert.Equal("/learning/v1/api/vocabulary/" + path, remote.Requests.Last().Path);
        }
        foreach (var path in new[] { screening, $"{screening}/reviews/next", $"{screening}/{screenId}/next", $"{screening}/{screenId}/answers" })
        {
            var input = new { taskId = screenId };
            (await client.PostAsJsonAsync(path, input)).EnsureSuccessStatusCode();
            Assert.Equal("/learning/v1/api/vocabulary/" + path, remote.Requests.Last().Path);
            Assert.Equal(JsonSerializer.Serialize(input), remote.Requests.Last().Body);
        }
        var practice = $"students/{fresh}/unit-practice";
        var session = Guid.NewGuid();
        var practiceBody = new { sessionId = session, bookId = "b", unitId = "u1" };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(practice, practiceBody)).StatusCode);
        Assert.Equal(JsonSerializer.Serialize(practiceBody), remote.Requests.Last().Body);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(practice)).StatusCode);
        Assert.Equal("/learning/v1/api/vocabulary/" + practice, remote.Requests.Last().Path);
        var answer = new { questionId = Guid.NewGuid(), unknown = true };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"{practice}/{session}/answers", answer)).StatusCode);
        Assert.Equal(JsonSerializer.Serialize(answer), remote.Requests.Last().Body);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"{practice}/{session}/rounds/2", null)).StatusCode);
        var calls = remote.Requests.Count;
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"students/{Guid.NewGuid()}/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("storage")).StatusCode);
        Assert.Equal(calls, remote.Requests.Count);
        remote.ReportWrongStore = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("roster/summary", roster)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync($"students/{existing}/plan")).StatusCode);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_tables WHERE schemaname='public' AND left(tablename,6)='vocab_'"));
    }

    [Fact]
    public async Task StartupPreservesUnmigratedHistory()
    {
        await using var db = await StudentPostgresFixture.CreateAsync();
        await db.SqlAsync("CREATE TABLE vocab_attempt (id int PRIMARY KEY); INSERT INTO vocab_attempt VALUES (42)");
        await using var context = db.Context();
        await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance));
        Assert.Equal(42, await db.ScalarAsync<int>("SELECT id FROM vocab_attempt"));
    }

    private sealed class RecordingHandler(Guid store) : HttpMessageHandler
    {
        internal List<(string Path, string? Body)> Requests { get; } = [];
        internal bool ReportWrongStore { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("fixture-learning-key", Assert.Single(request.Headers.GetValues("X-Api-Key")));
            Assert.Equal(store.ToString(), Assert.Single(request.Headers.GetValues("X-Learning-Store")));
            Requests.Add((request.RequestUri!.PathAndQuery, request.Content is null ? null : await request.Content.ReadAsStringAsync(token)));
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("provider response") };
            response.Headers.Add("X-Learning-Store", (ReportWrongStore ? Guid.Empty : store).ToString());
            return response;
        }
    }
}
