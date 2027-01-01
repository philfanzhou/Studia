using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Npgsql;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Service;
using Xunit;
using Ruoyu.Study.Student.Host.Admin;
using Ruoyu.Study.Student.Host.Agents;
using Ruoyu.Study.Student.Host.Tutoring;

using Microsoft.AspNetCore.Http;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>An owned, disposable Student PostgreSQL database with an exact-key object store and an optional HTTPS host.</summary>
internal sealed class StudentPostgresFixture : IAsyncDisposable
{
    private readonly string _admin;
    internal string Name { get; }
    internal string Connection { get; }
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "student-source-" + Guid.NewGuid().ToString("N"));
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly X509Certificate2 _ca;
    private readonly X509Certificate2 _server;
    internal ExactKeyFileStore Files { get; }
    internal Mock<IOssService> Oss { get; } = new();
    internal ConcurrentBag<string> Deletes { get; } = [];
    internal ConcurrentBag<string> Downloads { get; } = [];
    internal Func<string, Task>? BeforeDownload { get; set; }
    internal bool FailDelete { get; set; }
    internal WebApplication? App { get; private set; }
    internal HttpClient? Client { get; private set; }

    private StudentPostgresFixture(string admin, string name)
    {
        _admin = admin; Name = name; Connection = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        Directory.CreateDirectory(Root);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(Root, "public.pem"), _rsa.ExportSubjectPublicKeyInfoPem());
        Files = new ExactKeyFileStore(Path.Combine(Root, "objects"));
        Oss.Setup(oss => oss.DownloadAsync(It.IsAny<string>())).Returns(async (string key) =>
        { Downloads.Add(key); if (BeforeDownload is not null) await BeforeDownload(key); return await Files.DownloadAsync(key); });
        Oss.Setup(oss => oss.DeleteAsync(It.IsAny<string>())).Returns(async (string key) =>
        { Deletes.Add(key); if (FailDelete) throw new IOException("Injected object delete failure."); return await Files.DeleteAsync(key); });
        Oss.Setup(oss => oss.DeleteIfExistsAsync(It.IsAny<string>())).Returns((string key) => Oss.Object.DeleteAsync(key));
        Oss.Setup(oss => oss.ObjectExistsAsync(It.IsAny<string>())).Returns((string key) => Files.ObjectExistsAsync(key));
        Oss.Setup(oss => oss.UploadAsync(It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), OssBucket.Uploads, It.IsAny<string>()))
            .Returns(async (byte[] bytes, string file, string media, OssBucket bucket, string folder) =>
            { var key = $"uploads/{folder}/{file}"; await Files.WriteAsync(key, bytes); return key; });
        using var caKey = RSA.Create(2048);
        var caRequest = new CertificateRequest("CN=Isolated Student Test CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        _ca = caRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        using var serverKey = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder(); san.AddDnsName("localhost"); san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        using var signed = request.Create(_ca, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(50), RandomNumberGenerator.GetBytes(16));
        _server = signed.CopyWithPrivateKey(serverKey);
        if (OperatingSystem.IsWindows())
        {
            // Schannel needs a key container for the server credential during the TLS handshake.
            using var ephemeral = _server;
            _server = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.UserKeySet);
        }
    }

    internal static async Task<StudentPostgresFixture> CreateAsync(bool initialize = true)
    {
        var admin = Environment.GetEnvironmentVariable("STUDENT_SCAN_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(admin)) throw Xunit.Sdk.SkipException.ForSkip("Set STUDENT_SCAN_TEST_CONNECTION to an owned PostgreSQL 15 instance.");
        var name = "student_test_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(admin); await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection); await command.ExecuteNonQueryAsync();
        var fixture = new StudentPostgresFixture(admin, name);
        if (initialize)
        { await using var context = fixture.Context(); await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance); }
        return fixture;
    }

    internal StudentDbContext Context() => new(new DbContextOptionsBuilder<StudentDbContext>().UseNpgsql(Connection).Options);
    internal SourceObjectProtection Protection(StudentDbContext context) => new(context, NullLogger<SourceObjectProtection>.Instance);
    internal ImageUploadDomainService Domain(StudentDbContext context, IUnitOfWork? uow = null) => new(
        new ImageUploadRecordRepository(context), new ImageFingerprintRepository(context),
        uow ?? new UnitOfWork(context), Oss.Object, new UploadAnalysisQueue(),
        NullLogger<ImageUploadDomainService>.Instance, Protection(context));

    internal async Task<ImageUploadRecordModel> SeedAsync(string[]? paths = null, int status = 2, string[]? types = null, int[]? rotations = null, IReadOnlyDictionary<string, byte[]>? bytes = null)
    {
        paths ??= ["uploads/Legacy.jpg"];
        foreach (var key in paths.Distinct(StringComparer.Ordinal))
        {
            if (key.IndexOf('\0') >= 0 || key.Split('/').Any(segment => segment is "." or "..")) continue;
            await Files.WriteAsync(key, bytes?[key] ?? System.Text.Encoding.UTF8.GetBytes("Full source bytes for " + key));
        }
        var record = new ImageUploadRecordModel
        {
            Id = Guid.NewGuid(), StudentId = "student-a", Status = status, CreatedAt = DateTimeOffset.UtcNow.AddDays(-90),
            ImagePaths = paths.Select((key, index) => new ImagePathEntry { Path = key, Type = types?[index] ?? "mistake" }).ToList(),
            ImageRotations = rotations?.ToList() ?? []
        };
        await using var context = Context(); await context.SeedUploadAsync(record);
        if (paths.Length > 0)
            await new ImageFingerprintRepository(context).AddRangeAsync([new()
            { Id = Guid.NewGuid(), StudentId = "student-a", UploadRecordId = record.Id, OssPath = paths[0], ImageIndex = 0,
                Hash = new string('a', 64), CreatedAt = record.CreatedAt }]);
        await context.SaveChangesAsync(); return record;
    }

    internal Task SqlAsync(string sql, params NpgsqlParameter[] parameters) => ExecuteAsync(sql, parameters);
    private async Task ExecuteAsync(string sql, NpgsqlParameter[] parameters)
    { await using var connection = new NpgsqlConnection(Connection); await connection.OpenAsync(); await using var command = new NpgsqlCommand(sql, connection); command.Parameters.AddRange(parameters); await command.ExecuteNonQueryAsync(); }
    internal async Task<T> ScalarAsync<T>(string sql)
    { await using var connection = new NpgsqlConnection(Connection); await connection.OpenAsync(); await using var command = new NpgsqlCommand(sql, connection); return (T)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Scalar was null.")); }

    internal string TrustedCaPem => _ca.ExportCertificatePem();

    internal async Task StartAsync(Action<HttpContext>? observe = null, bool agents = false, bool admin = false,
        Action<IServiceCollection>? configure = null)
    {
        Client?.Dispose(); if (App is not null) await App.DisposeAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = Root });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(_server)));
        var config = new Dictionary<string, string?>
        {
            ["SharedOriginals:PortalKey"] = Name,
            ["SharedOriginals:EnabledStudents:0"] = "student-a",
            [MistakeIntegrationTrust.Section + ":PublicKeys:0:KeyId"] = "fixture",
            [MistakeIntegrationTrust.Section + ":PublicKeys:0:PublicKeyPath"] = Path.Combine(Root, "public.pem")
        };
        builder.Configuration.AddInMemoryCollection(config);
        builder.Services.AddSharedOriginals();
        builder.Services.AddTutoring();
        builder.Services.AddMistakeIntegrationAuthentication(builder.Configuration);
        builder.Services.AddDbContext<StudentDbContext>(options => options.UseNpgsql(Connection));
        builder.Services.AddScoped<IImageUploadRecordRepository, ImageUploadRecordRepository>();
        builder.Services.AddScoped<IImageFingerprintRepository, ImageFingerprintRepository>();
        builder.Services.AddScoped<IStudentProfileRepository, StudentProfileRepository>();
        builder.Services.AddScoped<IStudentOpenSubjectRepository, StudentOpenSubjectRepository>();
        builder.Services.AddScoped<IStudentUserMappingRepository, StudentUserMappingRepository>();
        builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
        builder.Services.AddScoped<ISourceObjectProtection, SourceObjectProtection>();
        builder.Services.AddScoped<ImageUploadDomainService>(); builder.Services.AddScoped<StudentProfileDomainService>();
        builder.Services.AddScoped<StudentUserMappingDomainService>(); builder.Services.AddScoped<StudentOpenSubjectDomainService>();
        builder.Services.AddSingleton(Oss.Object); builder.Services.AddSingleton<IUploadAnalysisQueue, UploadAnalysisQueue>();
        if (agents)
        {
            if (admin)
            {
                builder.Configuration["Admin:Oidc:Authority"] = "http://localhost:5002";
                builder.Configuration["Admin:Oidc:ClientId"] = "test-studia";
                builder.Configuration["Admin:Oidc:ClientSecret"] = Name;
                builder.Configuration["Admin:Oidc:RedirectUri"] = "https://localhost/admin/auth/oidc/callback";
            }
            builder.Services.AddKeyAdministration(builder.Configuration);
            builder.Services.AddStudiaAgents();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddTextbookAudio(builder.Configuration);
            builder.Services.AddScoped<IListeningCalendarRepository, ListeningCalendarRepository>();
            builder.Services.AddScoped<ListeningCalendarService>();
        }
        configure?.Invoke(builder.Services);
        App = builder.Build();
        if (observe is not null)
        {
            App.UseRouting();
            App.Use(async (context, next) => { observe(context); await next(); });
        }
        App.UseAuthentication(); App.UseAuthorization();
        if (agents)
        {
            App.MapStudiaAgents();
            App.MapKeyAdministration();
        }
        App.MapAnalysisArchive();
        App.MapTutoring();
        App.MapAdminStudentDirectory(); App.MapStudentHttpEndpoints(); App.MapImageUploadHttpEndpoints(); App.MapSharedOriginalEndpoints(); App.MapOssHttpEndpoints(); await App.StartAsync();
        var handler = CreateTrustedHandler();
        Client = new HttpClient(handler) { BaseAddress = new Uri(App.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()), Timeout = TimeSpan.FromSeconds(40) };
    }

    internal HttpClientHandler CreateTrustedHandler()
    {
        var handler = new HttpClientHandler { UseProxy = false };
        handler.ServerCertificateCustomValidationCallback = (_, cert, _, errors) =>
        {
            if (cert is null || (errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0) return false;
            using var chain = new X509Chain(); chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(_ca); chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(cert);
        };
        return handler;
    }

    internal async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string scope = "originals.hold",
        HttpContent? content = null, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var token = new JwtSecurityToken(new JwtHeader(new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = "fixture" }, SecurityAlgorithms.RsaSha256)),
            new JwtPayload { ["iss"] = "urn:ruoyu:mistake", ["aud"] = "urn:ruoyu:student-integration", ["sub"] = "ruoyu.mistake", ["scope"] = scope, ["iat"] = now, ["nbf"] = now, ["exp"] = now + 60 });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return await Client!.SendAsync(request, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose(); if (App is not null) await App.DisposeAsync();
        _rsa.Dispose(); _server.Dispose(); _ca.Dispose();
        await using var connection = new NpgsqlConnection(_admin); await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE \"{Name}\" WITH (FORCE)", connection); await command.ExecuteNonQueryAsync();
        Directory.Delete(Root, true);
    }
}
