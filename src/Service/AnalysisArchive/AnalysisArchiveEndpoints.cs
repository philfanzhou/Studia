using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Service;

internal static class AnalysisArchiveEndpoints
{
    private sealed record Access(string Audience, int? Subject, string? Author = null, bool Materials = true);

    // Credential, request-shape and paging bounds used by the filter and the handlers below.
    private const string BearerPrefix = "Bearer ";
    private const int BearerPrefixLength = 7;
    private const int MaxJsonDepth = 32;
    private const int MaxRequestBytes = 20 * 1024 * 1024;
    private const int MinKeyLength = 32;
    private const int MaxKeyLength = 4096;
    private const int MinAuthorizationLength = BearerPrefixLength + MinKeyLength;
    private const int MaxAuthorizationLength = BearerPrefixLength + MaxKeyLength;
    private const int MinSubject = 1;
    private const int MaxSubject = 9;
    private const int DefaultPage = 1;
    private const int MinPage = 1;
    private const int MaxPage = 100000;
    private const int MaxTermLength = 64;
    private const int PageSize = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        MaxDepth = MaxJsonDepth
    };

    internal static void MapAnalysisArchive(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/students/{student:guid}/analysis-reports").AddEndpointFilter(Authorize);
        group.MapGet("", List);
        group.MapGet("/{id:guid}/revisions/{version:int}", Detail);
        group.MapGet("/{id:guid}/revisions/{version:int}/files/{file:guid}", Detail);
        group.MapPut("/{id:guid}/revisions/{version:int}/files/{file:guid}/homework", LinkExerciseAsync);
        group.MapPost("", Write).WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));
        group.MapPost("/{id:guid}/revisions", Write).WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));
    }

    private static async ValueTask<object?> Authorize(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var http = invocation.HttpContext;
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        var config = http.RequestServices.GetRequiredService<IConfiguration>().GetSection("AnalysisArchive");
        var bearer = http.Request.Headers.Authorization;
        if (bearer.Count != 1 || bearer[0] is not { Length: >= MinAuthorizationLength and <= MaxAuthorizationLength } header ||
            !header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return Results.Unauthorized();

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(header[BearerPrefixLength..]));
        bool Matches(string? key) => key is { Length: >= MinKeyLength and <= MaxKeyLength } && key.All(c => c is >= '!' and <= '~') &&
            CryptographicOperations.FixedTimeEquals(hash, SHA256.HashData(Encoding.UTF8.GetBytes(key)));

        var raw = http.Request.Query["subject"];
        int? subject = raw.Count == 1 && int.TryParse(raw[0], out var n) && n is >= MinSubject and <= MaxSubject ? n : null;
        var studentKey = Matches(config["StudentPortalKey"]);
        var teacherKey = Matches(config["TeacherPortalKey"]);
        var grants = config.GetSection("Tools").GetChildren().Where(g => Matches(g["Key"])).ToArray();
        var configured = (studentKey ? 1 : 0) + (teacherKey ? 1 : 0) + grants.Length;
        if (configured > 1) return Results.Unauthorized();

        Access? access = null;
        if (configured == 0)
        {
            var db = http.RequestServices.GetRequiredService<StudentDbContext>();
            var key = await new AgentKeyStore(db).AuthenticateAsync(header[BearerPrefixLength..], "http", http.RequestAborted);
            if (key == null) return Results.Unauthorized();
            if (raw.Count == 0 && key.Subjects.Length == 1) subject = key.Subjects[0];
            var read = HttpMethods.IsGet(http.Request.Method);
            if (subject.HasValue && key.Subjects.Contains(subject.Value)
                && key.Students.Contains(Guid.Parse(http.Request.RouteValues["student"]!.ToString()!))
                && (read ? key.Has("reports:read") : HttpMethods.IsPost(http.Request.Method) && key.Has("reports:write")))
                access = new(key.Has("reports:private") ? "private" : "student", subject, key.Name, key.Has("reports:materials"));
        }
        else if (HttpMethods.IsPut(http.Request.Method))
        {
            if (teacherKey && subject.HasValue) access = new("teacher", subject);
        }
        else if (grants.Length == 1)
        {
            var g = grants[0];
            if (Guid.TryParse(g["StudentId"], out var studentId) && studentId == Guid.Parse(http.Request.RouteValues["student"]!.ToString()!)
                && int.TryParse(g["Subject"], out var allowed) && allowed is >= MinSubject and <= MaxSubject
                && (raw.Count == 0 || allowed == subject) && DateTimeOffset.TryParse(g["ExpiresAt"], out var until)
                && until > DateTimeOffset.UtcNow && !string.IsNullOrWhiteSpace(g["Author"])
                && (HttpMethods.IsGet(http.Request.Method) || g.GetValue<bool>("Write")))
                access = new("private", allowed, g["Author"]);
        }
        else if (HttpMethods.IsGet(http.Request.Method) && (subject.HasValue || studentKey && raw.Count == 0))
            access = new(studentKey ? "student" : "teacher", subject);
        if (access == null || http.Request.Headers.TryGetValue("X-Archive-Audience", out var required)
            && required.ToString() != access.Audience) return Results.StatusCode(403);
        http.Items[typeof(Access)] = access;
        return await next(invocation);
    }

    private static Access Scope(HttpContext http) => (Access)http.Items[typeof(Access)]!;

    private static async Task<IResult> List(HttpContext http, StudentDbContext db, Guid student, int? page, string? term, CancellationToken ct)
    {
        if (page is < MinPage or > MaxPage || term?.Length > MaxTermLength) return Results.BadRequest();
        var reports = await new AnalysisArchiveStore(db).ListAsync(student, Scope(http).Subject,
            string.IsNullOrWhiteSpace(term) ? null : term, page ?? DefaultPage, ct);
        return Results.Ok(new { studentId = student, items = reports.Take(PageSize), hasMore = reports.Count > PageSize });
    }

    private static async Task<IResult> LinkExerciseAsync(HttpContext http, StudentDbContext db, Guid student,
        Guid id, int version, Guid file, Guid? confirm, CancellationToken ct)
    {
        if (Scope(http) is not { Audience: "teacher", Subject: int subject }) return Results.StatusCode(403);
        var link = await new AnalysisArchiveStore(db).LinkExerciseAsync(student, subject, id, version, file, confirm, ct);
        return link == null ? Results.NotFound() : Results.Ok(link);
    }

    private static async Task<IResult> Detail(HttpContext http, StudentDbContext db, Guid student, Guid id,
        int version, CancellationToken ct)
    {
        var scope = Scope(http);
        var store = new AnalysisArchiveStore(db);
        var entry = await store.ReadAsync(student, scope.Subject, id, version, ct);
        if (entry == null) return Results.NotFound();
        var files = scope.Materials ? await store.FilesAsync(id, version, scope.Audience, ct) : [];
        if (http.Request.RouteValues["file"] is string key)
        {
            var file = files.SingleOrDefault(f => f.Id == Guid.Parse(key));
            if (file == null || await store.DownloadAsync(id, version, file.Id, ct) is not { } bytes)
                return Results.NotFound();
            return Results.File(bytes, "application/octet-stream", file.Name);
        }

        var body = JsonSerializer.Deserialize<JsonElement>(entry.Body);
        var tool = scope.Audience == "private";
        return Results.Ok(new
        {
            studentId = student, entry.Id, entry.Subject, entry.Term, entry.AnalysisDate, entry.Revision,
            entry.PreviousReport, entry.PreviousRevision, files, versions = await store.HistoryAsync(id, ct),
            digest = tool ? entry.Digest : null, author = tool ? entry.Author : null,
            body = tool ? body : ArchiveRequest.PublicBody(body)
        });
    }

    private static async Task<IResult> Write(HttpContext http, StudentDbContext db, Guid student, CancellationToken ct)
    {
        if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
        Guid? id = http.Request.RouteValues["id"] is string key ? Guid.Parse(key) : null;
        var scope = Scope(http);
        ArchiveRequest? input;
        try { input = await http.Request.ReadFromJsonAsync<ArchiveRequest>(Json, ct); }
        catch (JsonException) { return Results.BadRequest(); }
        if (input == null || !input.Valid(id.HasValue)) return Results.BadRequest();
        if (input.Subject != scope.Subject) return Results.StatusCode(403);
        var receipt = await SaveAsync(db, student, id, scope.Author!, input, ct);
        return receipt == null ? Results.Conflict() : Results.Ok(receipt);
    }

    internal static async Task<RevisionReceipt?> SaveAsync(StudentDbContext db, Guid student, Guid? id,
        string author, ArchiveRequest input, CancellationToken ct)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { id, author, input }, Json)));
        var write = new ReportWrite(student, id, input.Subject, input.Term, input.AnalysisDate, input.PreviousReport,
            input.PreviousRevision, input.ExpectedRevision, input.RequestId, author, digest, input.Reason, input.Body);
        var files = input.Files.Select(f => new FileWrite(f.Name, f.Purpose, f.Audience, f.Sha256, f.Content));
        return await new AnalysisArchiveStore(db).SaveAsync(write, files, ct);
    }
}
