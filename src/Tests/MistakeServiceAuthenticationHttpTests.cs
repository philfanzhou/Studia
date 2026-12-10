using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Service;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class MistakeServiceAuthenticationHttpTests
{
    private const string Scope = "originals.hold";
    private const string Job = "/api/students/student-1/emenda-jobs/11111111-1111-1111-1111-111111111111/originals";

    // Emenda holds, reads and releases a student's shared originals with its service identity.
    private static readonly (HttpMethod Method, string Path)[] Routes =
    [
        (HttpMethod.Post, Job),
        (HttpMethod.Post, Job + "/references"),
        (HttpMethod.Post, "/api/students/student-1/worksheet-pages/resolve"),
        (HttpMethod.Get, Job + "/22222222-2222-2222-2222-222222222222"),
        (HttpMethod.Delete, Job + "/22222222-2222-2222-2222-222222222222")
    ];

    [Theory]
    [InlineData("/api/students/student-1/uploads")]
    [InlineData("/api/students/student-1/uploads/by-paths")]
    [InlineData("/api/students/student-1/uploads/returned")]
    [InlineData("/api/students/student-1/uploads/11111111-1111-1111-1111-111111111111/append")]
    public async Task LegacyUploadWritersAreNotRouted(string path)
    {
        await using var fixture = await Fixture.CreateAsync();
        using var request = Request(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(Scope));
        using var response = await fixture.Client.SendAsync(request);
        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
        Assert.Equal(0, fixture.BusinessCalls);
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData("user")]
    [InlineData("subject")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("kid")]
    [InlineData("missing-kid")]
    [InlineData("signature")]
    [InlineData("none")]
    [InlineData("HS256")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("future-iat")]
    [InlineData("missing-iat")]
    [InlineData("missing-nbf")]
    [InlineData("missing-exp")]
    [InlineData("long-ttl")]
    [InlineData("invalid-iat")]
    [InlineData("malformed")]
    public async Task EveryOriginalsRouteRejectsUntrustedTokensBeforeBusinessAccessAsync(string variant)
    {
        await using var fixture = await Fixture.CreateAsync();
        foreach (var route in Routes)
        {
            using var request = Request(route.Method, route.Path);
            var token = variant == "anonymous" ? null : fixture.Token(Scope, variant);
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await fixture.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(0, fixture.BusinessCalls);
        }
    }

    [Fact]
    public async Task EveryOriginalsRouteRequiresTheHoldScopeAsync()
    {
        await using var fixture = await Fixture.CreateAsync();
        foreach (var route in Routes)
        {
            using var request = Request(route.Method, route.Path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token("other.scope"));
            using var response = await fixture.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(0, fixture.BusinessCalls);
        }
        // An authorized hold reaches the handler, which reports intake as unavailable for an unlisted student.
        using var allowed = Request(HttpMethod.Post, Job);
        allowed.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(Scope));
        using var reached = await fixture.Client.SendAsync(allowed);
        Assert.Equal(HttpStatusCode.NotFound, reached.StatusCode);
        Assert.Equal(1, fixture.BusinessCalls);
    }

    [Fact]
    public async Task PortalRoutesStayAnonymousWhileOriginalsNeedAKeyRingAsync()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var portal = await fixture.Client.GetAsync("/api/accounts/11111111-1111-1111-1111-111111111111/students");
        Assert.Equal(HttpStatusCode.OK, portal.StatusCode);
        using var health = await fixture.Client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.NoContent, health.StatusCode);
        await using var unconfigured = await Fixture.CreateAsync(keys: []);
        using var anonymous = await unconfigured.Client.PostAsync(Job, null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var request = Request(HttpMethod.Post, Job);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", unconfigured.Token(Scope));
        using var noRing = await unconfigured.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, noRing.StatusCode);
        Assert.Equal(0, unconfigured.BusinessCalls);
    }

    [Fact]
    public async Task PublicKeyOverlapWithdrawalAndRollbackUseFixedStartupTrustAsync()
    {
        await using var keys = new KeyFiles();
        foreach (var (ring, oldStatus, nextStatus) in new[]
        {
            (new[] { "old", "next" }, HttpStatusCode.NotFound, HttpStatusCode.NotFound),
            (new[] { "next" }, HttpStatusCode.Unauthorized, HttpStatusCode.NotFound),
            (new[] { "old" }, HttpStatusCode.NotFound, HttpStatusCode.Unauthorized)
        })
        {
            await using var fixture = await Fixture.CreateAsync(keys: ring, keyFiles: keys);
            foreach (var (kid, status) in new[] { ("old", oldStatus), ("next", nextStatus) })
            {
                using var request = Request(HttpMethod.Post, Job);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", keys.Token(Scope, kid));
                using var response = await fixture.Client.SendAsync(request);
                Assert.Equal(status, response.StatusCode);
            }
        }
    }

    [Fact]
    public void InvalidTrustFailsStartupWithOnlyConfigurationKeys()
    {
        using var keys = new KeyFiles();
        var baseline = keys.Configuration(["old"]);
        foreach (var mutation in new Action<Dictionary<string, string?>>[]
        {
            values => values["Student:Integration:Mistake:Issuer"] = "",
            values => values["Student:Integration:Mistake:Audience"] = " ",
            values => values["Student:Integration:Mistake:Subject"] = "",
            values => values["Student:Integration:Mistake:PublicKeys:0:PublicKeyPath"] = "missing-secret-path",
            values => values["Student:Integration:Mistake:PublicKeys:0:PublicKeyPath"] = keys.PrivatePath,
            values => values["Student:Integration:Mistake:PublicKeys:0:PublicKeyPath"] = keys.WeakPath,
            values => values["Student:Integration:Mistake:PrivateKeyPath"] = keys.PrivatePath,
            values => { values["Student:Integration:Mistake:PublicKeys:1:KeyId"] = "old"; values["Student:Integration:Mistake:PublicKeys:1:PublicKeyPath"] = keys.PublicPath("old"); },
            values => values.Remove("Student:Integration:Mistake:PublicKeys:0:KeyId")
        })
        {
            var values = new Dictionary<string, string?>(baseline);
            mutation(values);
            var error = Assert.Throws<InvalidOperationException>(() => MistakeIntegrationTrust.Read(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
            Assert.StartsWith(MistakeIntegrationTrust.Section, error.Message);
            Assert.DoesNotContain(keys.Directory, error.ToString());
            Assert.DoesNotContain("BEGIN", error.ToString());
        }
    }

    private static HttpRequestMessage Request(HttpMethod method, string path) => new(method, path)
    {
        Content = method == HttpMethod.Post ? new StringContent("{\"imageEntries\":[{\"path\":\"uploads/canary\",\"type\":\"mistake\"}],\"imagePaths\":[\"uploads/canary\"],\"operationId\":\"operation-1\"}", Encoding.UTF8, "application/json") : null
    };

    private sealed class KeyFiles : IDisposable, IAsyncDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "student-service-auth-" + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<string, RSA> _rsa = new() { ["old"] = RSA.Create(2048), ["next"] = RSA.Create(2048) };
        public string PrivatePath => Path.Combine(Directory, "private.pem");
        public string WeakPath => Path.Combine(Directory, "weak.pem");
        public string PublicPath(string kid) => Path.Combine(Directory, kid + ".pem");
        public KeyFiles()
        {
            System.IO.Directory.CreateDirectory(Directory);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            foreach (var key in _rsa) File.WriteAllText(PublicPath(key.Key), key.Value.ExportSubjectPublicKeyInfoPem());
            File.WriteAllText(PrivatePath, _rsa["old"].ExportPkcs8PrivateKeyPem());
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(PrivatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using var weak = RSA.Create(1024);
            File.WriteAllText(WeakPath, weak.ExportSubjectPublicKeyInfoPem());
        }
        public Dictionary<string, string?> Configuration(string[] kids)
        {
            var values = new Dictionary<string, string?>();
            for (var index = 0; index < kids.Length; index++)
            {
                values[$"{MistakeIntegrationTrust.Section}:PublicKeys:{index}:KeyId"] = kids[index];
                values[$"{MistakeIntegrationTrust.Section}:PublicKeys:{index}:PublicKeyPath"] = PublicPath(kids[index]);
            }
            return values;
        }
        public string Token(string scope, string kid = "old", string variant = "valid")
        {
            if (variant == "malformed") return "malformed.canary.token";
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var payload = new JwtPayload { ["iss"] = "urn:ruoyu:mistake", ["aud"] = "urn:ruoyu:student-integration", ["sub"] = "ruoyu.mistake", ["scope"] = scope, ["iat"] = now, ["nbf"] = now, ["exp"] = now + 60 };
            switch (variant)
            {
                case "user": payload["sub"] = Guid.NewGuid().ToString(); payload["role"] = "admin"; break;
                case "subject": payload["sub"] = "other.service"; break;
                case "issuer": payload["iss"] = "urn:other"; break;
                case "audience": payload["aud"] = "urn:other"; break;
                case "expired": payload["iat"] = now - 70; payload["nbf"] = now - 70; payload["exp"] = now - 10; break;
                case "future": payload["iat"] = now + 20; payload["nbf"] = now + 20; payload["exp"] = now + 60; break;
                case "future-iat": payload["iat"] = now + 20; break;
                case "missing-iat": payload.Remove("iat"); break;
                case "missing-nbf": payload.Remove("nbf"); break;
                case "missing-exp": payload.Remove("exp"); break;
                case "long-ttl": payload["exp"] = now + 61; break;
                case "invalid-iat": payload["iat"] = "not-a-time"; break;
            }
            var credentials = variant switch
            {
                "none" => null,
                "HS256" => new SigningCredentials(new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)), SecurityAlgorithms.HmacSha256),
                _ => new SigningCredentials(new RsaSecurityKey(_rsa[variant == "signature" ? "next" : kid]) { KeyId = kid }, SecurityAlgorithms.RsaSha256)
            };
            var header = new JwtHeader(credentials);
            if (variant == "kid") header["kid"] = "unknown";
            if (variant == "missing-kid") header.Remove("kid");
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(header, payload));
        }
        public void Dispose() { foreach (var key in _rsa.Values) key.Dispose(); System.IO.Directory.Delete(Directory, true); }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly KeyFiles _keys;
        private readonly bool _ownsKeys;
        private readonly List<Mock> _mocks;
        private readonly HandlerCounter _handlers;
        public HttpClient Client { get; }
        public int BusinessCalls => _mocks.Sum(mock => mock.Invocations.Count) + _handlers.Count;
        private Fixture(WebApplication app, KeyFiles keys, bool ownsKeys, List<Mock> mocks, HandlerCounter handlers, HttpClient client)
        { _app = app; _keys = keys; _ownsKeys = ownsKeys; _mocks = mocks; _handlers = handlers; Client = client; }
        public string Token(string scope, string variant = "valid") => _keys.Token(scope, variant: variant);
        public static async Task<Fixture> CreateAsync(string[]? keys = null, KeyFiles? keyFiles = null)
        {
            var materials = keyFiles ?? new KeyFiles();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = materials.Directory });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            var configuration = materials.Configuration(keys ?? ["old"]);
            builder.Services.AddMistakeIntegrationAuthentication(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
            var mocks = new List<Mock>();
            void Register<T>() where T : class { var mock = new Mock<T>(); mocks.Add(mock); builder.Services.AddSingleton(mock.Object); }
            Register<IImageUploadRecordRepository>();
            var mappings = new Mock<IStudentUserMappingRepository>();
            mappings.Setup(repo => repo.GetByUserIdAsync(It.IsAny<string>())).ReturnsAsync([]);
            builder.Services.AddSingleton(mappings.Object); mocks.Add(mappings);
            Register<IStudentProfileRepository>(); Register<IStudentOpenSubjectRepository>(); Register<IImageFingerprintRepository>();
            Register<IUnitOfWork>(); Register<IOssService>(); Register<IUploadAnalysisQueue>();
            builder.Services.AddScoped<StudentProfileDomainService>(); builder.Services.AddScoped<StudentUserMappingDomainService>();
            builder.Services.AddScoped<StudentOpenSubjectDomainService>(); builder.Services.AddScoped<ImageUploadDomainService>();
            builder.Services.AddSingleton<ISourceObjectProtection>(new global::Ruoyu.Study.Student.Domain.Tests.TestSourceObjectProtection());
            // The originals store is never reached without a database; unauthorized requests must not reach any handler.
            builder.Services.AddDbContext<StudentDbContext>(options => options.UseNpgsql("Host=127.0.0.1;Port=9;Database=unreachable"));
            builder.Services.AddSharedOriginals();
            var app = builder.Build(); app.UseAuthentication(); app.UseAuthorization();
            var handlers = new HandlerCounter();
            var counted = app.MapGroup("");
            counted.AddEndpointFilter((context, next) => { Interlocked.Increment(ref handlers.Count); return next(context); });
            counted.MapStudentHttpEndpoints(); counted.MapImageUploadHttpEndpoints(); counted.MapSharedOriginalEndpoints(); counted.MapExamArchive();
            app.MapGet("/health", () => Microsoft.AspNetCore.Http.Results.NoContent());
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new Fixture(app, materials, keyFiles is null, mocks, handlers, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(5) });
        }
        public async ValueTask DisposeAsync() { Client.Dispose(); await _app.DisposeAsync(); if (_ownsKeys) _keys.Dispose(); }
    }

    private sealed class HandlerCounter { public int Count; }
}
