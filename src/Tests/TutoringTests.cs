using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Client;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed partial class TutoringTests
{
    private static async Task<(Guid Student, HttpClient Http)> Setup(StudentPostgresFixture fixture, bool admin = false)
    {
        await using var db = fixture.Context();
        var learner = new StudentProfileEntity { Name = "private-name", Grade = 7 };
        db.StudentProfiles.Add(learner);
        db.StudentUserMappings.Add(new() { StudentId = learner.Id, UserId = "linked" });
        await db.SaveChangesAsync();
        await fixture.StartAsync(agents: true, admin: admin);
        var http = fixture.Client!;
        http.DefaultRequestHeaders.Add("X-Ruoyu-Account-Id", "linked");
        return (learner.Id, http);
    }

    private static Task<HttpResponseMessage> Save(HttpClient http, string path, Guid id,
        string status = "completed", string answer = "answer") =>
        http.PutAsJsonAsync($"{path}/executions/{id}/progress", new { status, answer });

    [Fact]
    public async Task SavedPhotoAndFollowUpAreOwnedByStudiaAndScopedForTools()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var id = Guid.NewGuid();
        http.DefaultRequestHeaders.Add("X-Client-Execution-Id", id.ToString());
        var photo = "data:image/png;base64," + Convert.ToBase64String(SharedOriginalHttpTests.Png);
        var question = new { messages = new[] { new { role = "user", content = "", image = photo },
            new { role = "user", content = "first", image = photo } } };
        using var first = await http.PostAsJsonAsync(path + "/chat", question);
        var admitted = await first.Content.ReadFromJsonAsync<TutorAdmission>();
        Assert.Equal(id, admitted!.Id);
        var conversation = admitted.ConversationId;
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image"));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(DISTINCT image_id) FROM tutoring_image"));
        Assert.Equal(conversation, await fixture.ScalarAsync<Guid>("SELECT owner_id FROM original_hold WHERE kind='chat'"));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        Assert.DoesNotContain("base64", await fixture.ScalarAsync<string>("SELECT inputs FROM tutoring_execution"));
        Assert.Equal("student_id,execution_id,ordinal,image_id", await fixture.ScalarAsync<string>("""
            SELECT string_agg(column_name,',' ORDER BY ordinal_position) FROM information_schema.columns
            WHERE table_schema='public' AND table_name='tutoring_image'
            """));
        Assert.Single(fixture.Oss.Invocations.Where(i => i.Method.Name == "UploadAsync"));
        Assert.Equal(HttpStatusCode.NoContent, (await Save(http, path, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(path + "/chat", question)).StatusCode);
        http.DefaultRequestHeaders.Remove("X-Client-Execution-Id");
        var next = new { conversationId = conversation, messages = new[] { new { role = "user", content = "second" } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync(path + "/chat",
            new { messages = new[] { new { role = "assistant", content = "forged" } } })).StatusCode);
        using var follow = await http.PostAsJsonAsync(path + "/chat", next);
        var run = await follow.Content.ReadFromJsonAsync<TutorAdmission>();
        Assert.Equal(new[] { "", "first", "answer", "second" }, run!.Messages.Select(m => m.Content));
        Assert.Equal(photo, run.Messages[0].Image);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(http, path, run.Id)).StatusCode);
        var detail = await http.GetFromJsonAsync<JsonElement>($"{path}/conversations/{conversation}");
        Assert.Equal(5, detail.GetProperty("messages").GetArrayLength());
        Assert.Equal(photo, detail.GetProperty("messages")[0].GetProperty("image").GetString());
        Assert.Contains("event: terminal", await http.GetStringAsync($"{path}/executions/{id}/events"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/students/{Guid.NewGuid()}/tutoring/conversations/{conversation}")).StatusCode);
        http.DefaultRequestHeaders.Remove("X-Ruoyu-Account-Id");
        await using var db = fixture.Context();
        var keys = new AgentKeyStore(db);
        var scoped = await keys.IssueAsync("text", ["http","mcp"], [student], [2], ["tutoring:read"], null, default);
        http.DefaultRequestHeaders.Authorization = new("Bearer", scoped.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(path + "/conversations")).StatusCode);
        var api = $"/agent/v1/students/{student}/tutoring";
        var downloads = fixture.Downloads.Count;
        var list = await http.GetFromJsonAsync<JsonElement>(api + "/conversations?needsAttention=true");
        Assert.Equal(2, list.GetProperty("items")[0].GetProperty("revision").GetInt32());
        var record = await http.GetStringAsync($"{api}/conversations/{conversation}");
        Assert.DoesNotContain("iVBORw0KGgo", record); Assert.Contains("first", record);
        Assert.Contains("second", await http.GetStringAsync($"{api}/conversations/{conversation}?page=2"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{api}/executions/{id}/images/0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/agent/v1/students/{Guid.NewGuid()}/tutoring/conversations")).StatusCode);
        await using (var mcp = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
            { Endpoint = new Uri(http.BaseAddress!, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp }, http)))
        {
            var tools = await mcp.ListToolsAsync();
            Assert.Contains(tools, t => t.Name == "get_tutoring_conversation");
            Assert.DoesNotContain(tools, t => t.Name == "get_tutoring_image");
            var result = await mcp.CallToolAsync("get_tutoring_conversation", new Dictionary<string, object?>
                { ["studentId"] = student, ["conversationId"] = conversation });
            Assert.False(result.IsError == true);
        }
        Assert.Equal(downloads, fixture.Downloads.Count);
        Assert.DoesNotContain("uploads/originals/", record);
        var reader = await keys.IssueAsync("images", ["http"], [student], [2], ["tutoring:read","tutoring:images"], null, default);
        http.DefaultRequestHeaders.Authorization = new("Bearer", reader.Token);
        var chunk = await http.GetFromJsonAsync<JsonElement>($"{api}/executions/{id}/images/1");
        Assert.Equal(SharedOriginalHttpTests.Png, chunk.GetProperty("content").GetBytesFromBase64());
        await keys.RevokeAsync(reader.Id, default);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"{api}/executions/{id}/images/1")).StatusCode);
    }

    private static object Picture(byte[] bytes) => new
    {
        messages = new[] { new TutorMessage("user", "", "data:image/png;base64," + Convert.ToBase64String(bytes)) }
    };

    private static async Task<TutorAdmission> StartPhoto(HttpClient http, string path, byte[] bytes)
    {
        using var response = await http.PostAsJsonAsync(path + "/chat", Picture(bytes));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TutorAdmission>())!;
    }

    [Fact]
    public async Task RetryReusesTheOriginalButIndependentUploadsConflict()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        await using var db = fixture.Context();
        var originals = new SharedOriginalStore(db, fixture.Oss.Object);
        var job = Guid.NewGuid();
        var bytes = SharedOriginalHttpTests.Png;
        var first = await StartPhoto(http, path, bytes);
        var existing = await originals.LinkAsync(student.ToString("D"), first.ConversationId, job,
            await fixture.ScalarAsync<Guid>("SELECT image_id FROM tutoring_image"), default) ?? throw new InvalidOperationException();
        (await Save(http, path, first.Id, "failed", "partial")).EnsureSuccessStatusCode();
        await originals.ReleaseAsync(student.ToString("D"), "emenda-job", job, existing.ImageId, default);
        using var retry = await http.PostAsJsonAsync($"{path}/executions/{first.Id}/resume", new { });
        var run = (await retry.Content.ReadFromJsonAsync<TutorAdmission>())!;
        Assert.Equal(first.ConversationId, run.ConversationId);
        Assert.Equal(Assert.Single(first.Messages), Assert.Single(run.Messages));
        (await Save(http, path, run.Id)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(path + "/chat", Picture(bytes))).StatusCode);
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image"));
        Assert.Equal(existing.ImageId, await fixture.ScalarAsync<Guid>("SELECT image_id FROM tutoring_image LIMIT 1"));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM original_hold WHERE kind='chat'"));
        Assert.Single(fixture.Oss.Invocations.Where(i => i.Method.Name == "UploadAsync"));

        var other = new StudentProfileEntity { Name = "other", Grade = 7 };
        db.StudentProfiles.Add(other);
        db.StudentUserMappings.Add(new() { StudentId = other.Id, UserId = "linked" });
        await db.SaveChangesAsync();
        await StartPhoto(http, $"/api/students/{other.Id}/tutoring", bytes);
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(DISTINCT object_key) FROM shared_original"));
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(DISTINCT image_id) FROM tutoring_image"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM image_upload_record"));
    }

    [Fact]
    public async Task AdmissionRollsBackOnVerificationFailureAndRefusesCorruptOriginals()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var png = SharedOriginalHttpTests.Png;
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync(path + "/chat", Picture([1,2,3]))).StatusCode);
        var reads = 0;
        fixture.BeforeDownload = _ => ++reads == 2 ? throw new IOException("Post-upload read failed.") : Task.CompletedTask;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.PostAsJsonAsync(path + "/chat", Picture(png))).StatusCode);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        fixture.BeforeDownload = null;
        var run = await StartPhoto(http, path, png);
        (await Save(http, path, run.Id)).EnsureSuccessStatusCode();
        var key = await fixture.ScalarAsync<string>("SELECT object_key FROM shared_original");
        Assert.StartsWith("uploads/originals/", key);
        await fixture.Files.WriteAsync(key, new byte[png.Length]);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync($"{path}/conversations/{run.ConversationId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(path + "/chat", Picture(png))).StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution"));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        Assert.Single(fixture.Oss.Invocations.Where(i => i.Method.Name == "UploadAsync"));
    }

    [Fact]
    public async Task MultiplePhotosCommitTogetherAndKeepTheirInputPositions()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var png = SharedOriginalHttpTests.Png;
        var first = "data:image/png;base64," + Convert.ToBase64String(png);
        var second = "data:image/png;base64," + Convert.ToBase64String([.. png, 0]);
        TutorMessage[] inputs =
        [
            new("user", "", first),
            new("user", "Compare these photos"),
            new("user", "", "data:image/jpeg;base64," + Convert.ToBase64String(png))
        ];
        using var invalid = await http.PostAsJsonAsync(path + "/chat", new { messages = inputs });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM shared_original"));

        inputs[2] = inputs[2] with { Image = second };
        using var response = await http.PostAsJsonAsync(path + "/chat", new { messages = inputs });
        var run = (await response.Content.ReadFromJsonAsync<TutorAdmission>())!;
        (await Save(http, path, run.Id)).EnsureSuccessStatusCode();
        var detail = await http.GetFromJsonAsync<JsonElement>($"{path}/conversations/{run.ConversationId}");
        var messages = detail.GetProperty("messages");
        Assert.Equal(first, messages[0].GetProperty("image").GetString());
        Assert.False(messages[1].TryGetProperty("image", out _));
        Assert.Equal(second, messages[2].GetProperty("image").GetString());
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
        Assert.Equal(2, fixture.Oss.Invocations.Count(i => i.Method.Name == "UploadAsync"));
    }

    [Fact]
    public async Task ChunkReadsRecheckTheConversationHoldEvenWhenCached()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var bytes = new byte[60000];
        SharedOriginalHttpTests.Png.CopyTo(bytes, 0);
        var run = await StartPhoto(http, path, bytes);
        await using var db = fixture.Context();
        var key = await new AgentKeyStore(db).IssueAsync("images", ["http"], [student], [2],
            ["tutoring:read", "tutoring:images"], null, default);
        http.DefaultRequestHeaders.Remove("X-Ruoyu-Account-Id");
        http.DefaultRequestHeaders.Authorization = new("Bearer", key.Token);
        var uri = $"/agent/v1/students/{student}/tutoring/executions/{run.Id}/images/0";
        var count = fixture.Downloads.Count;
        var start = await http.GetFromJsonAsync<JsonElement>(uri);
        var offset = start.GetProperty("nextOffset").GetInt32();
        Assert.Equal(48 * 1024, offset);
        var tail = await http.GetFromJsonAsync<JsonElement>($"{uri}?offset={offset}");
        Assert.Equal(bytes[..offset], start.GetProperty("content").GetBytesFromBase64());
        Assert.Equal(bytes[offset..], tail.GetProperty("content").GetBytesFromBase64());
        Assert.Equal(count + 1, fixture.Downloads.Count);
        var keys = new AgentKeyStore(db);
        await keys.RevokeAsync(key.Id, default);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"{uri}?offset={offset}")).StatusCode);
        var replacement = await keys.IssueAsync("new-reader", ["http"], [student], [2],
            ["tutoring:read", "tutoring:images"], null, default);
        http.DefaultRequestHeaders.Authorization = new("Bearer", replacement.Token);
        await db.Database.ExecuteSqlAsync($"DELETE FROM original_hold WHERE kind='chat' AND owner_id={run.ConversationId}");
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{uri}?offset={offset}")).StatusCode);
        http.DefaultRequestHeaders.Authorization = null;
        http.DefaultRequestHeaders.Add("X-Ruoyu-Account-Id", "linked");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync($"{path}/conversations/{run.ConversationId}")).StatusCode);
    }

    [Fact]
    public async Task UpgradePreservesTheSavedTitleAndDoesNotRenameImportedHistory()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync(initialize: false);
        await using var db = fixture.Context();
        await db.Database.MigrateAsync("20261225000000_AddTutoring");
        var learner = new StudentProfileEntity { Name = "sample", Grade = 7 };
        db.StudentProfiles.Add(learner);
        await db.SaveChangesAsync();
        var conversation = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO tutoring_execution(student_id,id,conversation_id,agent,title,inputs,has_image,status,answer)
            VALUES ({learner.Id},{Guid.NewGuid()},{conversation},'legacy','Saved topic','[]',false,'completed','answer')
            """);
        await db.Database.MigrateAsync();
        var store = new TutoringStore(db, new SharedOriginalStore(db, fixture.Oss.Object));
        var run = await store.AdmitAsync(learner.Id, Guid.NewGuid(), conversation, null,
            [new("user", "more")], "test", default);
        Assert.Equal(TutoringStore.SaveResult.Saved,
            await store.SaveAsync(learner.Id, run.Id, "answer", "completed", null, default));
        var summary = Assert.Single(await store.ListAsync(learner.Id, conversation, null, 0, 1, default));
        Assert.Equal("Saved topic", summary.Title);
        Assert.False(summary.TitlePending);
        Assert.Equal(2, summary.Revision);
    }

    [Fact]
    public async Task FirstSuccessfulAnswerCanNameTheConversationOnceEvenAfterAFollowUp()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var first = await StartPhoto(http, path, SharedOriginalHttpTests.Png);
        var detail = $"{path}/conversations/{first.ConversationId}";
        Assert.Equal("图片提问", (await http.GetFromJsonAsync<JsonElement>(detail)).GetProperty("title").GetString());
        var failed = await Save(http, path, first.Id, "failed", "partial");
        Assert.False(failed.Headers.Contains("X-Tutoring-Title-Requested"));
        var retry = await http.PostAsJsonAsync($"{path}/executions/{first.Id}/resume", new { });
        var run = (await retry.Content.ReadFromJsonAsync<TutorAdmission>())!;
        var success = await Save(http, path, run.Id);
        Assert.Equal("1", success.Headers.GetValues("X-Tutoring-Title-Requested").Single());
        var follow = await http.PostAsJsonAsync(path + "/chat", new { conversationId = first.ConversationId,
            messages = new[] { new TutorMessage("user", "another") } });
        var next = (await follow.Content.ReadFromJsonAsync<TutorAdmission>())!;
        var completed = await Save(http, path, next.Id);
        Assert.False(completed.Headers.Contains("X-Tutoring-Title-Requested"));
        var before = (await http.GetFromJsonAsync<JsonElement>(path + "/conversations"))[0];
        Assert.True(before.GetProperty("titlePending").GetBoolean());
        const string title = "三角形全等的判定与证明";
        async Task<HttpStatusCode> Finish(Guid executionId, string text) =>
            (await http.PutAsJsonAsync(detail + "/title", new { executionId, title = text })).StatusCode;
        Assert.Equal(HttpStatusCode.Conflict, await Finish(next.Id, "wrong"));
        Assert.Equal(HttpStatusCode.BadRequest, await Finish(run.Id, "invalid\ntitle"));
        Assert.Equal(HttpStatusCode.NoContent, await Finish(run.Id, title));
        Assert.Equal(HttpStatusCode.Conflict, await Finish(run.Id, "duplicate"));
        var after = (await http.GetFromJsonAsync<JsonElement>(path + "/conversations"))[0];
        Assert.False(after.GetProperty("titlePending").GetBoolean());
        Assert.Equal(before.GetProperty("updatedAt").GetString(), after.GetProperty("updatedAt").GetString());
        Assert.Equal(2, after.GetProperty("revision").GetInt32());
        Assert.Equal(title, after.GetProperty("title").GetString());
        Assert.Equal(title, (await http.GetFromJsonAsync<JsonElement>(detail)).GetProperty("title").GetString());
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_conversation"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("""
            SELECT count(*) FROM information_schema.columns WHERE table_name='tutoring_execution' AND column_name='title'
            """));
    }

    [Fact]
    public async Task EmptyTitleKeepsAllFirstTurnCaptionsAndClosesTheRequest()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var start = await http.PostAsJsonAsync(path + "/chat", new { messages = new[]
            { new TutorMessage("user", "one"), new TutorMessage("user", "two") } });
        var run = (await start.Content.ReadFromJsonAsync<TutorAdmission>())!;
        (await Save(http, path, run.Id)).EnsureSuccessStatusCode();
        var detail = $"{path}/conversations/{run.ConversationId}";
        var result = await http.PutAsJsonAsync(detail + "/title", new { executionId = run.Id, title = (string?)null });
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        var summary = await http.GetFromJsonAsync<JsonElement>(detail);
        Assert.Equal("one two", summary.GetProperty("title").GetString());
        Assert.False(summary.GetProperty("titlePending").GetBoolean());
    }

    [Fact]
    public async Task InterruptedAttemptCanBeRetriedOnceAndOnlyCompletedAnswersEnterHistory()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var input = new { messages = new[] { new { role = "user", content = "retry" } } };
        var admitted = (await (await http.PostAsJsonAsync(path + "/chat", input)).Content.ReadFromJsonAsync<TutorAdmission>())!;
        Assert.Equal(HttpStatusCode.NoContent, (await Save(http, path, admitted.Id, "running", "part")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Save(http, path, admitted.Id, "running", "rewritten")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(http, path, admitted.Id, "failed", "partial")).StatusCode);
        var proposed = Guid.NewGuid();
        http.DefaultRequestHeaders.Add("X-Client-Execution-Id", proposed.ToString("D"));
        using var retry = await http.PostAsJsonAsync($"{path}/executions/{admitted.Id}/resume", new { });
        http.DefaultRequestHeaders.Remove("X-Client-Execution-Id");
        var run = (await retry.Content.ReadFromJsonAsync<TutorAdmission>())!;
        Assert.Equal(proposed, run.Id);
        Assert.Equal("retry", Assert.Single(run.Messages).Content);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(http, path, run.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync($"{path}/executions/{admitted.Id}/resume", new { })).StatusCode);
        await using var db = fixture.Context();
        var rows = await new TutoringStore(db, new SharedOriginalStore(db, fixture.Oss.Object))
            .AttemptsAsync(student, admitted.ConversationId, null, false, default);
        Assert.Equal(2, rows.Count);
        Assert.Equal("partial", rows[0].Answer);
        Assert.Equal(rows[0].Id, rows[1].RetryOf);
        Assert.Equal(2, TutoringStore.History(rows).Count);
    }

    [Fact]
    public async Task PortalMustHaveCurrentMappingAndCannotUseAnAgentCredential()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring/conversations";
        http.DefaultRequestHeaders.Add("Origin", "https://browser.invalid");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(path)).StatusCode);
        http.DefaultRequestHeaders.Remove("Origin");
        await using var db = fixture.Context();
        db.StudentUserMappings.Remove(await db.StudentUserMappings.SingleAsync());
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(path)).StatusCode);
        http.DefaultRequestHeaders.Remove("X-Ruoyu-Account-Id");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task StoppedOrAbandonedRunsCannotOverwriteHistory()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var input = new { messages = new[] { new { role = "user", content = "test" } } };
        using var first = await http.PostAsJsonAsync(path + "/chat", input);
        var run = (await first.Content.ReadFromJsonAsync<TutorAdmission>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(path + "/chat", input)).StatusCode);
        var stop = await http.PostAsJsonAsync($"{path}/executions/{run.Id}/stop", new { });
        Assert.Contains("cancelled", await stop.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Save(http, path, run.Id)).StatusCode);
        await using var db = fixture.Context();
        var store = new TutoringStore(db, new SharedOriginalStore(db, fixture.Oss.Object));
        var lost = await store.AdmitAsync(student, Guid.NewGuid(), null, null, [new("user", "orphan")], "test", default);
        await db.Database.ExecuteSqlAsync($"UPDATE tutoring_execution SET created_at=now()-interval '6 minutes' WHERE id={lost.Id}");
        var execution = await http.GetFromJsonAsync<JsonElement>($"{path}/executions/{lost.Id}");
        Assert.Equal("interrupted", execution.GetProperty("status").GetString());
        Assert.Equal("EXECUTION_TIMEOUT", execution.GetProperty("errorCode").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Save(http, path, lost.Id)).StatusCode);
    }
}
