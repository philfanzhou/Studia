using System.IdentityModel.Tokens.Jwt;
using System.Net;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Host.Admin;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class StudiaAgentTests
{
    private static async Task<McpClient> Connect(HttpClient http) =>
        await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp
        }, http));

    private static async Task<JsonElement> Call(McpClient client, string name, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(name, args);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.False(result.IsError is true, text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    private sealed class TokenEndpoint : HttpMessageHandler
    {
        public string Token { get; set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("http://localhost:5002/token", request.RequestUri!.AbsoluteUri);
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("https://localhost/admin/auth/oidc/callback", form["redirect_uri"].ToString());
            Assert.True(form.ContainsKey("code_verifier"));
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id_token = Token, access_token = "fixture", token_type = "Bearer" }) };
        }
    }

    [Fact]
    public async Task SignedAdminIdTokenRequiredForConsole()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "fixture" };
        using var endpoint = new TokenEndpoint();
        var metadata = new OpenIdConnectConfiguration
        {
            Issuer = "http://localhost:5002", AuthorizationEndpoint = "http://localhost:5002/authorize",
            TokenEndpoint = "http://localhost:5002/token", EndSessionEndpoint = "http://localhost:5002/session/end"
        };
        metadata.SigningKeys.Add(key);
        await fixture.StartAsync(agents: true, admin: true, configure: services =>
            services.Configure<OpenIdConnectOptions>(KeyAdministration.Oidc, o =>
            {
                o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                o.BackchannelHttpHandler = endpoint;
            }));
        var handler = fixture.CreateTrustedHandler();
        handler.AllowAutoRedirect = false;
        using var http = new HttpClient(handler) { BaseAddress = fixture.Client!.BaseAddress };
        async Task<HttpResponseMessage> Login(string role)
        {
            var challenge = await http.GetAsync("/admin");
            Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
            var query = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
            Assert.Equal("S256", query["code_challenge_method"].ToString());
            Assert.Equal("code", query["response_type"].ToString());
            var jwt = new JwtSecurityToken(metadata.Issuer, "test-studia",
                [new Claim("role", role), new Claim("sub", "fixture"), new Claim("nonce", query["nonce"].ToString()),
                 new Claim("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)],
                DateTime.UtcNow.AddSeconds(-1), DateTime.UtcNow.AddMinutes(1), new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
            endpoint.Token = new JwtSecurityTokenHandler().WriteToken(jwt);
            return await http.GetAsync(QueryHelpers.AddQueryString("/admin/auth/oidc/callback?code=mock", "state", query["state"].ToString()));
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Login("teacher")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/admin/keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/admin/keys")).StatusCode);
        var csrf = (await http.GetFromJsonAsync<JsonElement>("/admin/keys/session")).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/admin/keys/logout", null)).StatusCode);
        using var logout = await http.PostAsync("/admin/keys/logout", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = csrf! }));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(metadata.EndSessionEndpoint, logout.Headers.Location!.GetLeftPart(UriPartial.Path));
        var end = QueryHelpers.ParseQuery(logout.Headers.Location.Query);
        Assert.Equal(endpoint.Token, end["id_token_hint"].ToString());
        Assert.Equal("https://localhost/admin/auth/oidc/logout/return", end["post_logout_redirect_uri"].ToString());
        var returned = await http.GetAsync(QueryHelpers.AddQueryString("/admin/auth/oidc/logout/return",
            "state", end["state"].ToString()));
        Assert.Equal(HttpStatusCode.Redirect, returned.StatusCode);
        Assert.Equal("/admin/signed-out", returned.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/admin/auth/oidc/logout/return?state=invalid")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/admin/keys")).StatusCode);
    }

    [Fact]
    public async Task ExpiredDeletedAndWrongProtocolGrantsFailClosed()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await using var db = fixture.Context();
        var first = new StudentProfileEntity { Name = "First", Grade = 4 };
        var second = new StudentProfileEntity { Name = "Second", Grade = 5 };
        db.StudentProfiles.AddRange(first, second);
        await db.SaveChangesAsync();
        var store = new AgentKeyStore(db);
        var (_, expired) = await store.IssueAsync("expired", ["http","mcp"], [first.Id], [1],
            ["students:read"], DateTimeOffset.UtcNow.AddMinutes(-1), default);
        var (_, token) = await store.IssueAsync("http", ["http"], [first.Id, second.Id], [1],
            ["students:read"], null, default);
        await fixture.StartAsync(agents: true);
        var http = fixture.Client!;
        foreach (var secret in new[] { expired, token, Guid.NewGuid().ToString("N") })
        {
            http.DefaultRequestHeaders.Authorization = new("Bearer", secret);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/mcp", new { })).StatusCode);
        }
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        const string path = "/agent/v1/students";
        Assert.Equal(2, (await http.GetFromJsonAsync<JsonElement>(path)).GetProperty("items").GetArrayLength());
        db.StudentProfiles.Remove(first);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{path}/{first.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{path}/{second.Id}/listening-calendar")).StatusCode);
        Assert.Contains(second.Name, await http.GetStringAsync($"{path}/{second.Id}"));
        db.StudentProfiles.Remove(second);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task AdminIssuesScopedKeysAndRevokesWithoutRestart()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var student = new StudentProfileEntity { Name = "测试学生", Grade = 8 };
        await using var db = fixture.Context();
        db.StudentProfiles.Add(student);
        await db.SaveChangesAsync();
        await fixture.StartAsync(agents: true, admin: true);
        var http = fixture.Client!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/admin/keys")).StatusCode);
        var cookie = fixture.App!.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(KeyAdministration.Session);
        void SignIn(string role)
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture"),
                new Claim(ClaimTypes.Role, role)], KeyAdministration.Session));
            var ticket = cookie.TicketDataFormat.Protect(new AuthenticationTicket(user, KeyAdministration.Session));
            http.DefaultRequestHeaders.Remove("Cookie");
            http.DefaultRequestHeaders.Add("Cookie", cookie.Cookie.Name + "=" + ticket);
        }
        SignIn("student");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/admin/keys")).StatusCode);
        SignIn("admin");
        var console = await http.GetStringAsync("/admin");
        Assert.Contains("访问密钥", console);
        Assert.Contains("答疑会话", console);
        Assert.Contains("id=\"changeForm\"", console);
        Assert.Contains("function render", await http.GetStringAsync("/admin/keys/app.js"));
        Assert.Contains(student.Id.ToString(), await http.GetStringAsync("/admin/keys/students?q=测试"));
        var input = new { name = "reader", protocols = new[] { "mcp" }, students = new[] { student.Id },
            subjects = new[] { 2 }, permissions = new[] { "students:read" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/admin/keys", input)).StatusCode);
        var session = await http.GetFromJsonAsync<JsonElement>("/admin/keys/session");
        http.DefaultRequestHeaders.Add("X-Studia-CSRF", session.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/admin/keys",
            input with { permissions = ["reports:private"] })).StatusCode);
        var response = await http.PostAsJsonAsync("/admin/keys", input);
        response.EnsureSuccessStatusCode();
        var issued = await response.Content.ReadFromJsonAsync<JsonElement>();
        var token = issued.GetProperty("key").GetString()!;
        var id = issued.GetProperty("id").GetGuid();
        var list = await http.GetStringAsync("/admin/keys");
        Assert.DoesNotContain(token, list);
        Assert.DoesNotContain("digest", list);
        Assert.Contains(id.ToString(), list);
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/agent/v1/students")).StatusCode);
        await using var client = await Connect(http);
        Assert.Equal(2, (await client.ListToolsAsync()).Count);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"/api/students/{student.Id}/analysis-reports")).StatusCode);
        Assert.True((await client.CallToolAsync("list_analysis_reports",
            new Dictionary<string, object?> { ["studentId"] = student.Id, ["subject"] = 2 })).IsError);
        Assert.Contains(student.Id.ToString(), (await Call(client, "list_students", [])).ToString());
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync("/admin/keys/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/mcp", new { })).StatusCode);
        Assert.NotNull((await new AgentKeyStore(db).ListAsync(1, default)).Single().LastUsedAt);
    }

    [Fact]
    public async Task StreamableToolsEnforceStudentsSubjectsAndAudienceAcrossRevisions()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await using var db = fixture.Context();
        var student = new StudentProfileEntity { Name = "Student A", Grade = 8 };
        var other = new StudentProfileEntity { Name = "Hidden student", Grade = 7 };
        db.StudentProfiles.AddRange(student, other);
        await db.SaveChangesAsync();
        await fixture.StartAsync(agents: true);
        var http = fixture.Client!;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/mcp", new { })).StatusCode);
        var keys = new AgentKeyStore(db);
        var (_, token) = await keys.IssueAsync("analysis", ["mcp","http"], [student.Id], [2,3],
            ["reports:read","reports:private","reports:materials","reports:write","students:read","listening:read"], null, default);
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        http.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync("/mcp", new { })).StatusCode);
        http.DefaultRequestHeaders.Remove("Origin");
        await using var client = await Connect(http);
        Assert.Equal(10, (await client.ListToolsAsync()).Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"/api/students/{student.Id}/analysis-reports")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/students/{student.Id}/analysis-reports?subject=3")).StatusCode);
        var students = await Call(client, "list_students", []);
        Assert.DoesNotContain(other.Name, students.ToString());
        var args = new Dictionary<string, object?> { ["studentId"] = student.Id };
        Assert.Contains(student.Name, (await Call(client, "get_student_context", args)).ToString());
        Assert.True((await client.CallToolAsync("get_student_context", new Dictionary<string, object?> { ["studentId"] = other.Id })).IsError);
        Assert.True((await Call(client, "get_listening_calendar", args)).GetProperty("days").GetArrayLength() >= 28);
        Assert.True((await Call(client, "get_listening_day", new(args) { ["date"] = "2026-01-01" })).TryGetProperty("items", out _));
        var file = RandomNumberGenerator.GetBytes(48 * 1024 + 19);
        "%PDF-1.7\nprivate"u8.CopyTo(file);
        var input = new
        {
            requestId = Guid.NewGuid(), subject = 2, term = "8A", analysisDate = "2026-12-17", expectedRevision = 0,
            reason = "Initial", body = new { title = "Focus", scope = "quiz", summary = "Review",
                findings = new[] { new { title = "Finding", assessment = "Test" } }, evidence = new { hidden = "restricted" } },
            files = new[] { new { name = "notes.pdf", purpose = "notes", audience = "private", content = file,
                sha256 = Convert.ToHexStringLower(SHA256.HashData(file)) } }
        };
        var create = new Dictionary<string, object?>(args) { ["report"] = input };
        var receipt = await Call(client, "create_analysis_report", create);
        Assert.Equal(receipt.ToString(), (await Call(client, "create_analysis_report", create)).ToString());
        var id = receipt.GetProperty("id").GetGuid();
        var read = new Dictionary<string, object?>(args) { ["reportId"] = id, ["subject"] = 2 };
        Assert.Single((await Call(client, "list_analysis_reports", new(args) { ["subject"] = 2 })).GetProperty("items").EnumerateArray());
        Assert.True((await client.CallToolAsync("get_analysis_report", new Dictionary<string, object?>(read) { ["subject"] = 1 })).IsError);
        var revision = new Dictionary<string, object?>(args) { ["reportId"] = id,
            ["report"] = input with { requestId = Guid.NewGuid(), expectedRevision = 1, reason = "Correction" } };
        await Call(client, "revise_analysis_report", revision);
        revision["report"] = input with { requestId = Guid.NewGuid(), expectedRevision = 1 };
        Assert.True((await client.CallToolAsync("revise_analysis_report", revision)).IsError);
        var detail = await Call(client, "get_analysis_report", read);
        Assert.Equal(2, detail.GetProperty("revision").GetInt32());
        Assert.Contains("restricted", detail.ToString());
        Assert.Equal(2, (await Call(client, "list_report_revisions", read)).GetProperty("items").GetArrayLength());
        var material = new Dictionary<string, object?>(read)
            { ["revision"] = 2, ["fileId"] = detail.GetProperty("files")[0].GetProperty("id").GetGuid() };
        var first = await Call(client, "get_report_material", material);
        Assert.Equal(file.Length, first.GetProperty("totalBytes").GetInt32());
        var offset = first.GetProperty("nextOffset").GetInt32();
        Assert.Equal(48 * 1024, offset);
        var last = await Call(client, "get_report_material", new(material) { ["offset"] = offset });
        Assert.True(!last.TryGetProperty("nextOffset", out var next) || next.ValueKind == JsonValueKind.Null);
        Assert.Equal(file, first.GetProperty("content").GetBytesFromBase64()
            .Concat(last.GetProperty("content").GetBytesFromBase64()).ToArray());
        foreach (var (field, value) in new (string, object)[] { ("revision", 1), ("subject", 3),
            ("studentId", other.Id), ("offset", -1), ("offset", file.Length) })
            Assert.True((await client.CallToolAsync("get_report_material",
                new Dictionary<string, object?>(material) { [field] = value })).IsError);
        var (_, limited) = await keys.IssueAsync("reader", ["mcp","http"], [student.Id], [2],
            ["reports:read","reports:materials"], null, default);
        http.DefaultRequestHeaders.Authorization = new("Bearer", limited);
        await using var reader = await Connect(http);
        var safe = await Call(reader, "get_analysis_report", read);
        Assert.DoesNotContain("restricted", safe.ToString());
        Assert.Empty(safe.GetProperty("files").EnumerateArray());
        Assert.True((await reader.CallToolAsync("get_report_material", material)).IsError);
        var path = $"/api/students/{student.Id}/analysis-reports/{id}/revisions/1";
        Assert.DoesNotContain("restricted", await http.GetStringAsync(path));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(path + "?subject=1")).StatusCode);
    }
}
