using Ruoyu.Study.LoginQuotes;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Consul.Shared;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Host.Admin;
using Ruoyu.Study.Student.Host.Agents;
using Ruoyu.Study.Student.Host.Tutoring;
using Ruoyu.Study.Student.Host.Services;
using Ruoyu.Study.Student.Host.Services.ImageUpload;
using Ruoyu.Study.Student.Service;

// Offline cutover. Never start listeners or workers, and never take a fallback connection.
if (args.Any(a => a.StartsWith("--upgrade-images", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--upgrade-images", var expected] || string.IsNullOrWhiteSpace(expected))
        throw new ArgumentException("Usage: --upgrade-images DATABASE");
    var connection = Environment.GetEnvironmentVariable("ConnectionStrings__StudentDb")
        ?? throw new InvalidOperationException("Supply the explicit offline database connection.");
    await using var offline = new StudentDbContext(new DbContextOptionsBuilder<StudentDbContext>()
        .UseNpgsql(connection).Options);
    if (await offline.Database.SqlQueryRaw<string>("""SELECT current_database() AS "Value" """).SingleAsync() != expected)
        throw new InvalidOperationException("Unexpected migration database.");
    if (!await offline.Database.SqlQueryRaw<bool>("""SELECT to_regclass('public.shared_original') IS NOT NULL AS "Value" """).SingleAsync())
        throw new InvalidOperationException("Upgrade requires an existing original catalog.");
    await DatabaseInitializer.InitializeAsync(offline, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddRuoyuConsulConfiguration(builder.Configuration);

// ========== Serilog (Console + Grafana Loki) ==========
builder.Configuration.AddRuoyuLokiSink();
builder.Host.UseRuoyuSerilog("Ruoyu.Study.Student");

var consulOptions = RuoyuConsulOptions.Bind(builder.Configuration);
var consulRuntimeState = RuoyuConsulRuntimeState.Instance;

// HTTP listen port is hardcoded to 5005 (not configurable via Endpoints:Http).
// host port mapping is controlled by start.sh: -p ${Port}:5005.
const int httpPort = 5005;

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(httpPort, listenOptions =>
    {
        listenOptions.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http1;
    });
});

// Start only the HTTP listener. No migrations, background jobs or application routes.
if (builder.Configuration.GetValue<bool>("Oss:MaintenanceMode"))
{
    var paused = builder.Build();
    paused.Run(context =>
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return Task.CompletedTask;
    });
    paused.Run();
    return;
}

builder.Services.AddMistakeIntegrationAuthentication(builder.Configuration);
builder.Services.AddStudiaAgents();
builder.Services.AddTutoring();
builder.Services.AddKeyAdministration(builder.Configuration);

var fallbackConnectionString = builder.Configuration.GetConnectionString("StudentDb");
var connectionString = SharedPostgreSqlConnectionStringFactory.BuildOrFallback(builder.Configuration, fallbackConnectionString);
builder.Services.AddDbContext<StudentDbContext>(options =>
{
    options.UseNpgsql(connectionString);
});

var ossOptions = builder.Configuration.GetSection("Oss").Get<OssOptions>() ?? new OssOptions();
builder.Services.AddSingleton(ossOptions);
var useLocalOss = Environment.GetEnvironmentVariable("USE_LOCAL_OSS") == "1";
if (useLocalOss)
{
    var localPath = Environment.GetEnvironmentVariable("OSS_LOCAL_PATH") ?? "data/oss";
    builder.Services.AddSingleton<IOssService>(new LocalFileOssService(localPath));
}
else
{
    builder.Services.AddSingleton<IOssService>(new S3OssService(
        ossOptions,
        ossOptions.DedicatedBucket ? new[] { "uploads/" } : new[] { "uploads/", "mistakes/" }));
}

builder.Services.AddScoped<IStudentProfileRepository, StudentProfileRepository>();
builder.Services.AddScoped<IStudentUserMappingRepository, StudentUserMappingRepository>();
builder.Services.AddScoped<IStudentOpenSubjectRepository, StudentOpenSubjectRepository>();
builder.Services.AddScoped<IImageUploadRecordRepository, ImageUploadRecordRepository>();
builder.Services.AddScoped<IImageFingerprintRepository, ImageFingerprintRepository>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<ISourceObjectProtection, SourceObjectProtection>();
builder.Services.AddScoped<StudentProfileDomainService>();
builder.Services.AddScoped<StudentUserMappingDomainService>();
builder.Services.AddScoped<StudentOpenSubjectDomainService>();
builder.Services.AddScoped<ImageUploadDomainService>();
builder.Services.AddSharedOriginals();
ImageProcessing.OrientationOptions.Register(builder.Services, builder.Configuration, connectionString!);
builder.Services.AddHostedService<Ruoyu.Study.Student.Host.Services.OriginalCleanupWorker>();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddLexarborClients(builder.Configuration);
builder.Services.AddLearningGateway(connectionString);
builder.Services.AddHostedService<LearningDeletionWorker>();
// Doctheca 教材录音只读适配（ADR-0021）：内网匿名调用，不带凭据、Cookie 或重定向；
// 基地址来自 Consul/环境变量/appsettings 的 Doctheca:BaseUrl（空默认值 = 未配置，路由返回 503）。
// JSON 读取 5 秒（含响应体）；字节转发只限制等待响应头 40 秒（Doctheca 自身存储读取上限 30 秒），
// 且移除 HttpClient 日志，避免记录带 token 的请求地址。
builder.Services.AddTextbookAudio(builder.Configuration);
builder.Services.AddScoped<ITextbookListeningRepository, TextbookListeningRepository>();
builder.Services.AddScoped<TextbookListeningService>();
builder.Services.AddScoped<IListeningCalendarRepository, ListeningCalendarRepository>();
builder.Services.AddScoped<ILoginQuoteRepository, LoginQuoteRepository>();
// Sign-in page lines: optional AI provider for candidates (LoginQuoteAi); without it the pool is managed by hand.
var loginQuoteAi = builder.Configuration.GetSection(LoginQuoteAiOptions.SectionName).Get<LoginQuoteAiOptions>() ?? new LoginQuoteAiOptions();
builder.Services.AddSingleton(loginQuoteAi);
builder.Services.AddHttpClient("LoginQuoteAi");
if (loginQuoteAi.IsConfigured && !loginQuoteAi.IsUsable)
    Console.WriteLine("LoginQuoteAi has a key but no usable BaseUrl or Model; AI candidates are off.");
builder.Services.AddSingleton(sp => new LoginQuoteGenerator(
    loginQuoteAi.IsUsable
        ? new Ruoyu.Study.Common.Ai.OpenAiCompatibleClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient("LoginQuoteAi"), loginQuoteAi,
            sp.GetRequiredService<ILogger<Ruoyu.Study.Common.Ai.OpenAiCompatibleClient>>())
        : null,
    loginQuoteAi,
    LoginQuoteAudience.Students,
    sp.GetRequiredService<ILogger<LoginQuoteGenerator>>()));
builder.Services.AddScoped<ListeningCalendarService>();

builder.Services.AddSingleton<IUploadAnalysisQueue, UploadAnalysisQueue>();
builder.Services.AddScoped<IImageClassifier, SimpleImageClassifier>();

builder.Services.AddHostedService<ImageClassificationWorker>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<StudentDbContext>("studentdb");

builder.Services.Configure<FingerprintCleanupOptions>(
    builder.Configuration.GetSection("FingerprintCleanup"));
builder.Services.AddHostedService<FingerprintCleanupWorker>();


var app = builder.Build();

app.Logger.LogInformation("Student Learning Service starting");
app.Logger.LogInformation("Endpoints: HTTP={HttpPort}", httpPort);
app.Logger.LogInformation(
    "Consul startup diagnostics: Address={Address}, Token={Token}, Source={Source}, KeyCount={KeyCount}, Prefixes={Prefixes}, LastError={LastError}",
    $"{consulOptions.Host}:{consulOptions.Port}",
    StartupDiagnosticsFormatter.MaskSecret(consulOptions.Token),
    consulRuntimeState.Source,
    consulRuntimeState.KeyCount,
    StartupDiagnosticsFormatter.SummarizePrefixes(consulRuntimeState.LoadedPrefixes),
    StartupDiagnosticsFormatter.SummarizeError(consulRuntimeState.LastError));
if (!string.IsNullOrEmpty(connectionString))
{
    var csb = new DbConnectionStringBuilder { ConnectionString = connectionString };
    var pool = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
    app.Logger.LogInformation("Database pool: {Pool}", StartupDiagnosticsFormatter.SummarizePostgreSqlPool(
        pool.MaxPoolSize, pool.MinPoolSize, pool.ConnectionIdleLifetime, pool.ConnectionPruningInterval, pool.Timeout, pool.Pooling));
    app.Logger.LogInformation("Database: PostgreSQL {Host}:{Port}/{Database}", csb["Host"], csb.TryGetValue("Port", out var dbPort) ? dbPort : "5432", csb["Database"]);
}
app.Logger.LogInformation(
    "Effective configuration diagnostics: PostgreSqlHost={PostgreSqlHost}, PostgreSqlPort={PostgreSqlPort}, PostgreSqlUsername={PostgreSqlUsername}, PostgreSqlPassword={PostgreSqlPassword}, DatabaseName={DatabaseName}",
    StartupDiagnosticsFormatter.SummarizeValue(builder.Configuration["PostgreSql:Host"]),
    StartupDiagnosticsFormatter.SummarizeValue(builder.Configuration["PostgreSql:Port"]),
    StartupDiagnosticsFormatter.SummarizeValue(builder.Configuration["PostgreSql:Username"]),
    StartupDiagnosticsFormatter.SummarizePassword(builder.Configuration["PostgreSql:Password"]),
    StartupDiagnosticsFormatter.SummarizeValue(builder.Configuration["Database:Name"]));
app.Logger.LogInformation("OSS: {OssType}", useLocalOss ? "local" : $"{ossOptions.InternalEndpoint}/{ossOptions.BucketName}");

app.Logger.LogInformation("ImageClassificationWorker: Enabled=true");
app.Logger.LogInformation("FingerprintCleanupWorker: Enabled=true");

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<StudentDbContext>();
    var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
    await DatabaseInitializer.InitializeAsync(dbContext, loggerFactory);
    await app.Services.GetRequiredService<LearningRoutingDatabase>().BindAsync(builder.Configuration["Lexarbor:Learning:StoreId"]);
}

app.UseTextbookAudioNoStore();
app.UseAuthentication();
app.UseAuthorization();

app.MapStudiaAgents();
app.MapTutoring();
app.MapKeyAdministration();
app.MapStudentHttpEndpoints();
app.MapAdminStudentDirectory();
app.MapImageUploadHttpEndpoints();
app.MapSharedOriginalEndpoints();
app.MapOssHttpEndpoints();
app.MapTextbookAudioHttpEndpoints();
app.MapListeningCalendar();
app.MapAnalysisArchive();
app.MapLoginQuoteHttpEndpoints();
app.MapLexarborCatalog();
app.MapLearningGateway();
app.MapHealthChecks("/health");

app.MapGet("/", () => "Student Learning WebAPI Service is running.");

app.Run();
