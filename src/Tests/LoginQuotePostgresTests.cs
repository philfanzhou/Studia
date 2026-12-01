using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ruoyu.Study.Common.Ai;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.LoginQuotes;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Service;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>Line rules and the model answer parser; no database needed.</summary>
public sealed class LoginQuoteRulesTests
{
    [Theory]
    [InlineData("  把每一次订正，\n  都变成底气。 ", "把每一次订正， 都变成底气。")]
    [InlineData("好", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Normalize_TrimsAndCollapses_AndRejectsTooShort(string? input, string? expected)
        => Assert.Equal(expected, LoginQuoteText.Normalize(input));

    [Fact]
    public void Normalize_DropsInvisibleCharacters()
        => Assert.Equal("一个单词，一点进步", LoginQuoteText.Normalize("一个\u200b单词，一点\u0007进步"));

    [Fact]
    public void Options_NeedAnAbsoluteBaseUrlAndAModel()
    {
        Assert.True(new LoginQuoteAiOptions { ApiKey = "k", BaseUrl = "https://ai.example/v1", Model = "m" }.IsUsable);
        Assert.False(new LoginQuoteAiOptions { ApiKey = "k", BaseUrl = "ai.example/v1", Model = "m" }.IsUsable);
        Assert.False(new LoginQuoteAiOptions { ApiKey = "k", BaseUrl = "https://ai.example/v1", Model = "" }.IsUsable);
    }

    [Fact]
    public void Normalize_RejectsLinesLongerThanTheLandingTitle()
        => Assert.Null(LoginQuoteText.Normalize(new string('学', LoginQuoteText.MaxLength + 1)));

    [Fact]
    public void Parse_ReadsTheArrayInsideTheModelsAnswer()
    {
        var raw = Answer("好的：\n```json\n[\"今天的订正，是明天的底气\", 3, \"一个单词，一点进步\"]\n```");

        Assert.Equal(["今天的订正，是明天的底气", "一个单词，一点进步"], LoginQuoteGenerator.Parse(raw));
        Assert.Equal(["一个单词，一点进步"], LoginQuoteGenerator.Parse(Answer("以下是[1 句]：[\"一个单词，一点进步\"]")));
        Assert.Null(LoginQuoteGenerator.Parse(Answer("[1, 2] 没有字符串")));
        Assert.Null(LoginQuoteGenerator.Parse(Answer("没有列表")));
        Assert.Null(LoginQuoteGenerator.Parse("not json"));
    }

    internal static string Answer(string content)
        => JsonSerializer.Serialize(new { choices = new[] { new { message = new { role = "assistant", content } } } });
}

/// <summary>
/// The login quote pool against real PostgreSQL and the actual Student routes, with a fake AI
/// provider. Requires STUDENT_SCAN_TEST_CONNECTION, like the other Student PostgreSQL suites.
/// </summary>
public sealed class LoginQuotePostgresTests
{
    [Fact]
    public async Task Pool_AddsSkipsDuplicates_TogglesAndDeletes()
    {
        await using var f = await Fixture.CreateAsync(aiConfigured: false);

        using (var empty = await f.Client.GetAsync("/api/login-quotes/random"))
            Assert.Equal(JsonValueKind.Null, (await Data(empty)).GetProperty("text").ValueKind);

        using (var add = await f.Client.PostAsJsonAsync("/api/login-quotes", new { texts = new[] { " 把每一次订正，都变成底气 ", "一个单词，一点进步", "一个单词，一点进步" } }))
        {
            Assert.Equal(HttpStatusCode.OK, add.StatusCode);
            var data = await Data(add);
            Assert.Equal(2, data.GetProperty("added").GetArrayLength());
            Assert.Equal(1, data.GetProperty("skipped").GetInt32());
        }
        using (var again = await f.Client.PostAsJsonAsync("/api/login-quotes", new { texts = new[] { "一个单词，一点进步" }, source = "ai" }))
            Assert.Equal(0, (await Data(again)).GetProperty("added").GetArrayLength());

        var list = await Data(await f.Client.GetAsync("/api/login-quotes"));
        Assert.False(list.GetProperty("aiConfigured").GetBoolean());
        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.GetProperty("text").GetString() == "把每一次订正，都变成底气" && i.GetProperty("source").GetString() == "manual");

        var first = items[0].GetProperty("id").GetGuid();
        var second = items[1].GetProperty("id").GetGuid();
        using (var off = await f.Client.PutAsJsonAsync($"/api/login-quotes/{first}", new { enabled = false })) Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        for (var i = 0; i < 5; i++)
        {
            var random = await Data(await f.Client.GetAsync("/api/login-quotes/random"));
            Assert.Equal(items[1].GetProperty("text").GetString(), random.GetProperty("text").GetString());
        }

        using (var delete = await f.Client.DeleteAsync($"/api/login-quotes/{second}")) Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
        using (var gone = await f.Client.DeleteAsync($"/api/login-quotes/{second}")) Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        using (var none = await f.Client.GetAsync("/api/login-quotes/random"))
            Assert.Equal(JsonValueKind.Null, (await Data(none)).GetProperty("text").ValueKind);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"好\"]")]
    [InlineData("null")]
    public async Task Add_RejectsEmptyOrInvalidLines(string texts)
    {
        await using var f = await Fixture.CreateAsync(aiConfigured: false);

        using var response = await f.Client.PostAsync("/api/login-quotes",
            new StringContent($"{{\"texts\":{texts}}}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Generate_ReturnsNewCandidatesOnly_AndStoresNothing()
    {
        await using var f = await Fixture.CreateAsync(aiConfigured: true);
        using (await f.Client.PostAsJsonAsync("/api/login-quotes", new { texts = new[] { "一个单词，一点进步" } })) { }
        f.Ai.Content = "[\"一个单词，一点进步\", \"今天的订正，是明天的底气\", \"好\", \"今天的订正，是明天的底气\"]";

        using var response = await f.Client.PostAsJsonAsync("/api/login-quotes/generate", new { count = 5, theme = "背单词" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["今天的订正，是明天的底气"], (await Data(response)).GetProperty("candidates").EnumerateArray().Select(c => c.GetString()));
        Assert.Contains("背单词", JsonDocument.Parse(f.Ai.LastPrompt).RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
        Assert.Single((await Data(await f.Client.GetAsync("/api/login-quotes"))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Generate_ExplainsAMissingOrFailingProvider()
    {
        await using (var unconfigured = await Fixture.CreateAsync(aiConfigured: false))
        {
            using var response = await unconfigured.Client.PostAsJsonAsync("/api/login-quotes/generate", new { count = 5 });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("ai_not_configured", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorKind").GetString());
        }

        await using var failing = await Fixture.CreateAsync(aiConfigured: true);
        failing.Ai.Status = HttpStatusCode.BadRequest;
        using var failed = await failing.Client.PostAsJsonAsync("/api/login-quotes/generate", new { count = 5 });
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        using var tooMany = await failing.Client.PostAsJsonAsync("/api/login-quotes/generate", new { count = 21 });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("success").GetBoolean());
        return body.GetProperty("data");
    }

    internal sealed class FakeAi : HttpMessageHandler
    {
        public string Content { get; set; } = "[]";
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string LastPrompt { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastPrompt = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(LoginQuoteRulesTests.Answer(Content), Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _admin, _name, _connection;
        private WebApplication _app = null!;
        internal FakeAi Ai { get; } = new();
        internal HttpClient Client { get; private set; } = null!;

        private Fixture(string admin, string name)
        {
            _admin = admin; _name = name;
            _connection = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        }

        internal static async Task<Fixture> CreateAsync(bool aiConfigured)
        {
            var admin = Environment.GetEnvironmentVariable("STUDENT_SCAN_TEST_CONNECTION");
            if (string.IsNullOrWhiteSpace(admin)) throw Xunit.Sdk.SkipException.ForSkip("Set STUDENT_SCAN_TEST_CONNECTION to a dedicated PostgreSQL admin connection string.");
            var name = "student_login_quote_" + Guid.NewGuid().ToString("N");
            await using (var connection = new NpgsqlConnection(admin))
            {
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
                await command.ExecuteNonQueryAsync();
            }
            var f = new Fixture(admin, name);
            await using (var context = new StudentDbContext(new DbContextOptionsBuilder<StudentDbContext>().UseNpgsql(f._connection).Options))
                await context.Database.MigrateAsync();

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = Path.GetTempPath() });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
            builder.Services.AddDbContext<StudentDbContext>(options => options.UseNpgsql(f._connection));
            builder.Services.AddScoped<ILoginQuoteRepository, LoginQuoteRepository>();
            builder.Services.AddSingleton(TimeProvider.System);
            var options = new LoginQuoteAiOptions { ApiKey = aiConfigured ? "test-key" : "", BaseUrl = "https://ai.example.test/v1", Model = "test-model", MaxRetries = 0 };
            builder.Services.AddSingleton(new LoginQuoteGenerator(
                aiConfigured ? new OpenAiCompatibleClient(new HttpClient(f.Ai), options, NullLogger.Instance) : null,
                options, LoginQuoteAudience.Students, NullLogger<LoginQuoteGenerator>.Instance));
            f._app = builder.Build();
            f._app.MapLoginQuoteHttpEndpoints();
            await f._app.StartAsync();
            f.Client = new HttpClient { BaseAddress = new Uri(f._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            return f;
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
