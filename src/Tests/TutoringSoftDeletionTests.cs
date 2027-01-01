using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ruoyu.Study.Student.Database.Entities;
using ModelContextProtocol.Client;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Host.Admin;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed partial class TutoringTests
{
    private static HttpClient ConsoleClient(StudentPostgresFixture fixture, Guid actor, string role = "admin")
    {
        var cookie = fixture.App!.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(KeyAdministration.Session);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", actor.ToString("D")),
            new Claim(ClaimTypes.Role, role)], KeyAdministration.Session));
        var ticket = cookie.TicketDataFormat.Protect(new AuthenticationTicket(user, KeyAdministration.Session));
        var handler = fixture.CreateTrustedHandler();
        var origin = fixture.Client!.BaseAddress!;
        handler.CookieContainer.Add(origin, new Cookie(cookie.Cookie.Name!, ticket, "/admin"));
        return new HttpClient(handler) { BaseAddress = origin };
    }

    private static async Task AddCsrfAsync(HttpClient admin)
    {
        var session = await admin.GetFromJsonAsync<JsonElement>("/admin/keys/session");
        admin.DefaultRequestHeaders.Add("X-Studia-CSRF", session.GetProperty("token").GetString());
    }

    private static async Task<HttpStatusCode> DeleteAsync(HttpClient admin, string path, string reason)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path) { Content = JsonContent.Create(new { reason }) };
        using var response = await admin.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task SoftDeletionUpgradePreservesHistoryAndFailedAuditRollsBack()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync(initialize: false);
        await using var db = fixture.Context();
        const string previous = "20261226000000_AddTutoringConversations";
        await db.Database.MigrateAsync(previous);
        var student = new StudentProfileEntity { Name = "sample", Grade = 7 };
        db.StudentProfiles.Add(student);
        await db.SaveChangesAsync();
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO tutoring_conversation(student_id,id,title) VALUES({student.Id},{id},'original');
            INSERT INTO tutoring_execution(student_id,id,conversation_id,agent,inputs,has_image,status,answer)
            VALUES({student.Id},{Guid.NewGuid()},{id},'legacy','[]',false,'completed','saved');
            """);
        await db.Database.MigrateAsync();
        var store = new TutoringStore(db, new SharedOriginalStore(db, fixture.Oss.Object));
        var actor = Guid.NewGuid();
        Assert.Equal("original", Assert.Single(await store.ListAsync(student.Id, id, null, 0, 1, default)).Title);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE tutoring_conversation_audit ADD CONSTRAINT simulate_failure CHECK (action <> 'delete')");
        await Assert.ThrowsAsync<PostgresException>(() => store.SetDeletedAsync(student.Id, id, true, actor, null, default));
        Assert.Single(await store.ListAsync(student.Id, id, null, 0, 1, default));
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE tutoring_conversation_audit DROP CONSTRAINT simulate_failure");
        Assert.Equal(TutoringStore.VisibilityResult.Success, await store.SetDeletedAsync(student.Id, id, true, actor, null, default));
        await DatabaseInitializer.InitializeAsync(db, NullLoggerFactory.Instance);
        Assert.Empty(await store.ListAsync(student.Id, id, null, 0, 1, default));
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync(previous));
        // Later migrations were already reverted before this refusal. Restore the schema that the store needs.
        await db.Database.MigrateAsync();
        Assert.Equal(TutoringStore.VisibilityResult.Success, await store.SetDeletedAsync(student.Id, id, false, actor, null, default));
        Assert.Equal("saved", Assert.Single(await store.AttemptsAsync(student.Id, id, null, true, default)).Answer);
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync(previous));
    }

    [Fact]
    public async Task SoftDeletionRequiresAdminAndCsrfAndAuditsOnlyTransitions()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, portal) = await Setup(fixture, admin: true);
        var path = $"/api/students/{student}/tutoring";
        var run = await StartPhoto(portal, path, SharedOriginalHttpTests.Png);
        var catalog = $"/admin/students/{student}/tutoring/conversations";
        var item = $"{catalog}/{run.ConversationId}";
        var actor = Guid.NewGuid();
        using var admin = ConsoleClient(fixture, actor);
        using var learner = ConsoleClient(fixture, actor, "student");
        Assert.Equal(HttpStatusCode.Unauthorized, (await portal.DeleteAsync(item)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await learner.DeleteAsync(item)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync(item)).StatusCode);
        await AddCsrfAsync(admin);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(item.Replace(student.ToString(), Guid.NewGuid().ToString()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await DeleteAsync(admin, item, new string('x', 501)));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(item)).StatusCode);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_conversation_audit"));
        (await Save(portal, path, run.Id)).EnsureSuccessStatusCode();
        var before = (await portal.GetFromJsonAsync<JsonElement>(path + "/conversations"))[0];
        Assert.True(before.GetProperty("titlePending").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, await DeleteAsync(admin, item, "  duplicate  "));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(item)).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>(catalog)).GetProperty("items").EnumerateArray());
        var deleted = (await admin.GetFromJsonAsync<JsonElement>(catalog + "?deleted=true")).GetProperty("items")[0];
        Assert.Equal(actor, deleted.GetProperty("deletedBy").GetGuid());
        Assert.Equal("duplicate", deleted.GetProperty("deleteReason").GetString());
        Assert.Equal(run.ConversationId, deleted.GetProperty("id").GetGuid());
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_conversation_audit"));
        var title = $"{path}/conversations/{run.ConversationId}/title";
        var result = new { executionId = run.Id, title = "late rename" };
        Assert.Equal(HttpStatusCode.NotFound, (await portal.PutAsJsonAsync(title, result)).StatusCode);
        using var restorer = ConsoleClient(fixture, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await restorer.PostAsync(item + "/restore", null)).StatusCode);
        await AddCsrfAsync(restorer);
        Assert.Equal(HttpStatusCode.NoContent, (await restorer.PostAsJsonAsync(item + "/restore", new { reason = "reviewed" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await restorer.PostAsync(item + "/restore", null)).StatusCode);
        Assert.Equal("delete:duplicate,restore:reviewed", await fixture.ScalarAsync<string>(
            "SELECT string_agg(action || ':' || reason, ',' ORDER BY id) FROM tutoring_conversation_audit"));
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(DISTINCT actor_id) FROM tutoring_conversation_audit"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_conversation WHERE deleted_at IS NOT NULL OR deleted_by IS NOT NULL OR delete_reason IS NOT NULL"));
        Assert.Equal(HttpStatusCode.Conflict, (await portal.PutAsJsonAsync(title, result)).StatusCode);
        var after = (await portal.GetFromJsonAsync<JsonElement>(path + "/conversations"))[0];
        Assert.False(after.GetProperty("titlePending").GetBoolean());
        foreach (var key in new[] { "id", "title", "revision", "updatedAt", "createdAt" })
            Assert.Equal(before.GetProperty(key).GetRawText(), after.GetProperty(key).GetRawText());
    }

    [Fact]
    public async Task SoftDeletionHidesAllReadPathsAndRestoresTheSamePhotoAndContext()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, portal) = await Setup(fixture, admin: true);
        var path = $"/api/students/{student}/tutoring";
        var bytes = new byte[60000];
        SharedOriginalHttpTests.Png.CopyTo(bytes, 0);
        var run = await StartPhoto(portal, path, bytes);
        (await Save(portal, path, run.Id)).EnsureSuccessStatusCode();
        var other = await StartPhoto(portal, path, [..bytes, 1]);
        (await Save(portal, path, other.Id)).EnsureSuccessStatusCode();
        var detail = $"{path}/conversations/{run.ConversationId}";
        var item = $"/admin/students/{student}/tutoring/conversations/{run.ConversationId}";
        using var admin = ConsoleClient(fixture, Guid.NewGuid());
        await AddCsrfAsync(admin);
        await using var db = fixture.Context();
        var image = await fixture.ScalarAsync<Guid>("SELECT image_id FROM shared_original WHERE byte_length=60000");
        var legacy = $"/api/students/{student}/conversations/{run.ConversationId}/originals/{image}";
        using var holder = new HttpClient(fixture.CreateTrustedHandler()) { BaseAddress = portal.BaseAddress };
        holder.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Name);
        Assert.Equal(bytes, await holder.GetByteArrayAsync(legacy));

        var key = await new AgentKeyStore(db).IssueAsync("reader", ["http", "mcp"], [student], [2],
            ["tutoring:read", "tutoring:images"], null, default);
        using var agent = new HttpClient(fixture.CreateTrustedHandler()) { BaseAddress = portal.BaseAddress };
        agent.DefaultRequestHeaders.Authorization = new("Bearer", key.Token);
        var api = $"/agent/v1/students/{student}/tutoring";
        var uri = $"{api}/executions/{run.Id}/images/0";
        var chunk = await agent.GetFromJsonAsync<JsonElement>(uri);
        var offset = chunk.GetProperty("nextOffset").GetInt32();
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.DeleteAsync(item)).StatusCode);
        (await admin.DeleteAsync(item)).EnsureSuccessStatusCode();
        var downloads = fixture.Downloads.Count;
        Assert.DoesNotContain(run.ConversationId.ToString(), await portal.GetStringAsync(path + "/conversations"));
        Assert.DoesNotContain(run.ConversationId.ToString(), await agent.GetStringAsync(api + "/conversations?needsAttention=true"));
        Assert.Equal(HttpStatusCode.NotFound, (await portal.GetAsync(detail)).StatusCode);
        var execution = $"{path}/executions/{run.Id}";
        Assert.Equal(HttpStatusCode.NotFound, (await portal.GetAsync(execution)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portal.GetAsync(execution + "/events")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portal.PostAsync(execution + "/stop", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portal.PostAsync(execution + "/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Save(portal, path, run.Id)).StatusCode);
        var follow = new { conversationId = run.ConversationId, messages = new[] { new TutorMessage("user", "more") } };
        Assert.Equal(HttpStatusCode.NotFound, (await portal.PostAsJsonAsync(path + "/chat", follow)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await holder.GetAsync(legacy)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync($"{api}/conversations/{run.ConversationId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync($"{uri}?offset={offset}")).StatusCode);
        await using (var mcp = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
            { Endpoint = new Uri(agent.BaseAddress!, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp }, agent)))
        {
            var denied = await mcp.CallToolAsync("get_tutoring_image", new Dictionary<string, object?>
                { ["studentId"] = student, ["executionId"] = run.Id, ["index"] = 0, ["offset"] = offset });
            Assert.True(denied.IsError);
        }
        Assert.Equal(downloads, fixture.Downloads.Count);
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM original_hold WHERE kind='chat'"));
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image"));
        Assert.Empty(fixture.Deletes);
        (await portal.GetAsync($"{path}/conversations/{other.ConversationId}")).EnsureSuccessStatusCode();
        (await admin.PostAsync(item + "/restore", null)).EnsureSuccessStatusCode();
        Assert.Equal(bytes, await holder.GetByteArrayAsync(legacy));
        var tail = await agent.GetFromJsonAsync<JsonElement>($"{uri}?offset={offset}");
        Assert.Equal(bytes[offset..], tail.GetProperty("content").GetBytesFromBase64());
        var response = await portal.PostAsJsonAsync(path + "/chat", follow);
        var resumed = (await response.Content.ReadFromJsonAsync<TutorAdmission>())!;
        Assert.Equal(3, resumed.Messages.Count);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(bytes), resumed.Messages[0].Image);
        Assert.Equal("answer", resumed.Messages[1].Content);
        Assert.Equal("more", resumed.Messages[2].Content);
    }

    [Fact]
    public async Task SoftDeletionSerializesWithAdmissionAndKeepsUnfinishedAttemptsRecoverable()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, portal) = await Setup(fixture, admin: true);
        var path = $"/api/students/{student}/tutoring";
        var run = await StartPhoto(portal, path, SharedOriginalHttpTests.Png);
        var retry = $"{path}/executions/{run.Id}/resume";
        var item = $"/admin/students/{student}/tutoring/conversations/{run.ConversationId}";
        using var admin = ConsoleClient(fixture, Guid.NewGuid());
        await AddCsrfAsync(admin);
        await using var db = fixture.Context();
        await db.Database.ExecuteSqlRawAsync("UPDATE tutoring_execution SET created_at=now()-interval '10 minutes'");
        var pair = await Task.WhenAll(admin.DeleteAsync(item), admin.DeleteAsync(item));
        Assert.All(pair, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_conversation_audit"));
        Assert.Equal("interrupted", await fixture.ScalarAsync<string>("SELECT status FROM tutoring_execution"));
        Assert.Equal(HttpStatusCode.NotFound, (await portal.PostAsync(retry, null)).StatusCode);
        portal.DefaultRequestHeaders.Add("X-Client-Execution-Id", run.Id.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await portal.PostAsJsonAsync(path + "/chat", Picture(SharedOriginalHttpTests.Png))).StatusCode);
        portal.DefaultRequestHeaders.Remove("X-Client-Execution-Id");
        (await admin.PostAsync(item + "/restore", null)).EnsureSuccessStatusCode();
        var race = await Task.WhenAll(admin.DeleteAsync(item), portal.PostAsync(retry, null));
        if (race[0].StatusCode == HttpStatusCode.NoContent)
        {
            Assert.Equal(HttpStatusCode.NotFound, race[1].StatusCode);
            (await admin.PostAsync(item + "/restore", null)).EnsureSuccessStatusCode();
            (await portal.PostAsync(retry, null)).EnsureSuccessStatusCode();
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, race[0].StatusCode);
            race[1].EnsureSuccessStatusCode();
        }
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM tutoring_visible_execution WHERE status='running' AND retry_of IS NOT NULL"));
    }
}
