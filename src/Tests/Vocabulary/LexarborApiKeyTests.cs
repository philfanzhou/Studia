using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ruoyu.Study.Student.Service;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class LexarborApiKeyTests
{
    private const string CatalogKey = "synthetic-catalog-key";
    private const string IntegrationKey = "synthetic-integration-key";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfiguredClientsUseTheRightCredentials(bool useApiKeys)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        await using var provider = builder.Build();
        var seen = new List<(string Path, string Key, string Authorization)>();
        provider.MapMethods("/{**path}", ["GET", "POST"], (HttpContext context) =>
        {
            var path = context.Request.Path.Value!;
            seen.Add((path, context.Request.Headers["X-Api-Key"].ToString(), context.Request.Headers.Authorization.ToString()));

            var result = path switch
            {
                "/api/vocabulary-books/all" => """{"success":true,"data":{"books":[]}}""",
                "/api/vocabulary-books/book/units" => """{"success":true,"data":{"units":[]}}""",
                "/integration/vocabulary/search" => """{"success":true,"data":{"items":[]}}""",
                _ => throw new InvalidOperationException("Unexpected test route.")
            };

            return Results.Content(result, "application/json");
        });
        await provider.StartAsync();
        var address = provider.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var settings = new Dictionary<string, string?>
        {
            ["Lexarbor:BaseUrl"] = address,
            ["Lexarbor:AllowInsecureHttp"] = "true",
        };
        if (useApiKeys)
        {
            settings["Lexarbor:ApiKey"] = CatalogKey;
            settings["Lexarbor:Integration:ApiKey"] = IntegrationKey;
            settings["Lexarbor:Integration:PrivateKeyPath"] = "/retired/private-key.pem";
        }

        using var services = new ServiceCollection().AddLogging().AddLexarborClients(Configuration(settings)).BuildServiceProvider();
        using var scope = services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<ILexarborClient>();
        var integration = scope.ServiceProvider.GetRequiredService<LexarborIntegrationClient>();
        Assert.Empty(await catalog.GetBooksAsync());
        Assert.Empty(await catalog.GetUnitsAsync("book"));
        if (useApiKeys)
        {
            Assert.Empty(await integration.SearchAsync("term"));
        }
        else
        {
            await Assert.ThrowsAsync<LexarborCatalogException>(() => integration.SearchAsync("term"));
        }

        Assert.Equal(useApiKeys ? 3 : 2, seen.Count);
        Assert.All(seen, request =>
        {
            var expectedKey = request.Path.StartsWith("/integration/", StringComparison.Ordinal) ? IntegrationKey : CatalogKey;
            Assert.Equal(useApiKeys ? expectedKey : string.Empty, request.Key);
            Assert.Empty(request.Authorization);
        });
    }

    [Theory]
    [InlineData("http://lexarbor.test")]
    [InlineData("https://user@lexarbor.test")]
    [InlineData("https://lexarbor.test?token=value")]
    [InlineData("https://lexarbor.test/#fragment")]
    [InlineData("not-an-address")]
    public void ApiKeysRequireAValidEndpoint(string baseUrl)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Lexarbor:BaseUrl"] = baseUrl,
            ["Lexarbor:ApiKey"] = CatalogKey,
        };
        using var services = new ServiceCollection().AddLogging().AddLexarborClients(Configuration(settings)).BuildServiceProvider();
        var error = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<LexarborOptions>>().Value);
        Assert.Contains("Lexarbor:BaseUrl", error.Message);
        Assert.DoesNotContain(CatalogKey, error.Message, StringComparison.Ordinal);
        settings["Lexarbor:Integration:ApiKey"] = IntegrationKey;
        var integrationError = Assert.Throws<InvalidOperationException>(() => LexarborIntegrationOptions.Read(Configuration(settings)));
        Assert.Contains("Lexarbor:BaseUrl", integrationError.Message);
        Assert.DoesNotContain(IntegrationKey, integrationError.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LegacyIntegrationStillUsesOnlyItsBearerToken()
    {
        var directory = Directory.CreateTempSubdirectory("lexarbor-legacy-key-");
        try
        {
            var path = Path.Combine(directory.FullName, "legacy.pem");
            using var rsa = RSA.Create(2048);
            await File.WriteAllTextAsync(path, rsa.ExportRSAPrivateKeyPem());
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var options = LexarborIntegrationOptions.Read(Configuration(new()
            {
                ["Lexarbor:BaseUrl"] = "https://lexarbor.test",
                ["Lexarbor:Integration:Enabled"] = "true",
                ["Lexarbor:Integration:KeyId"] = "legacy",
                ["Lexarbor:Integration:PrivateKeyPath"] = path,
            }));
            using var pipeline = new LexarborIntegrationAuthenticationHandler(options) { InnerHandler = new LegacyBearerReceiver() };
            using var client = new HttpClient(pipeline);
            using var answer = await client.GetAsync("https://lexarbor.test/integration/vocabulary/search?keyword=happy");
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class LegacyBearerReceiver : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.False(string.IsNullOrWhiteSpace(request.Headers.Authorization?.Parameter));
            Assert.False(request.Headers.Contains("X-Api-Key"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static IConfiguration Configuration(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
}
