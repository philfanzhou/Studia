using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed partial class TutoringTests
{
    private static readonly string Photo = "data:image/png;base64," + Convert.ToBase64String(SharedOriginalHttpTests.Png);

    private static async Task<TutorAdmission> Admit(HttpClient http, string path, object body)
    {
        using var response = await http.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TutorAdmission>())!;
    }

    private static async Task<TutorAdmission> Answered(HttpClient http, string path, string answer,
        Guid? conversation = null, string? mode = null, params TutorMessage[] questions)
    {
        var run = await Admit(http, path + "/chat", new { conversationId = conversation, messages = questions, answerMode = mode });
        (await Save(http, path, run.Id, answer: answer)).EnsureSuccessStatusCode();
        return run;
    }

    private static string?[] Labels(JsonElement detail) => detail.GetProperty("messages").EnumerateArray()
        .Select(m => m.TryGetProperty("answerMode", out var mode) ? mode.GetString() : null).ToArray();

    [Fact]
    public async Task DeepQuestionKeepsItsModeThroughRetryAndAppliesToOneTurn()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        using (var list = await http.GetAsync(path + "/conversations"))
            Assert.Equal("deep, review", Assert.Single(list.Headers.GetValues("X-Tutor-Answer-Modes")));
        Assert.Equal("""{"modes":["deep","review"]}""", await http.GetStringAsync(path + "/answer-modes"));

        TutorMessage[] question = [new("user", "hard")];
        foreach (var unknown in new[] { "standard", "review", "Deep", "" })
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync(path + "/chat",
                new { messages = question, answerMode = unknown })).StatusCode);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution"));

        var first = await Admit(http, path + "/chat", new { messages = question, answerMode = "deep" });
        Assert.Equal("deep", first.AnswerMode);
        Assert.Null(first.ReviewedAnswer);
        (await Save(http, path, first.Id, "failed", "partial")).EnsureSuccessStatusCode();
        var stored = await http.GetFromJsonAsync<JsonElement>($"{path}/executions/{first.Id}");
        Assert.Equal("deep", stored.GetProperty("answerMode").GetString());

        // The saved mode decides a retry, whatever the caller sends.
        var retry = await Admit(http, $"{path}/executions/{first.Id}/resume", new { answerMode = "review" });
        Assert.Equal("deep", retry.AnswerMode);
        (await Save(http, path, retry.Id)).EnsureSuccessStatusCode();

        using var follow = await http.PostAsJsonAsync(path + "/chat",
            new { conversationId = first.ConversationId, messages = new[] { new TutorMessage("user", "next") } });
        var raw = await follow.Content.ReadAsStringAsync();
        Assert.DoesNotContain("answerMode", raw);
        Assert.DoesNotContain("reviewedAnswer", raw);
        (await Save(http, path, JsonSerializer.Deserialize<TutorAdmission>(raw, JsonSerializerOptions.Web)!.Id)).EnsureSuccessStatusCode();
        var detail = await http.GetFromJsonAsync<JsonElement>($"{path}/conversations/{first.ConversationId}");
        Assert.Equal<string?[]>([null, "deep", null, null], Labels(detail));
        Assert.Null(detail.GetProperty("execution").GetProperty("answerMode").GetString());
    }

    [Fact]
    public async Task ReviewRepeatsTheOriginalQuestionAndKeepsBothAnswers()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var first = await Answered(http, path, "one", questions: new TutorMessage("user", "first"));
        var conversation = first.ConversationId;
        var second = await Answered(http, path, "two", conversation, "deep",
            new("user", "", Photo), new("user", "caption", Photo));
        var images = await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image");

        var run = await Admit(http, $"{path}/executions/{second.Id}/review", new { conversationId = conversation });
        Assert.Equal("review", run.AnswerMode);
        Assert.Equal("two", run.ReviewedAnswer);
        TutorMessage[] expected = [new("user", "first"), new("assistant", "one"), new("user", "", Photo), new("user", "caption", Photo)];
        Assert.Equal(expected, run.Messages);
        using (var stop = await http.PostAsJsonAsync($"{path}/executions/{run.Id}/stop", new { }))
        {
            var stopped = await stop.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("cancelled", stopped.GetProperty("status").GetString());
            Assert.Equal("review", stopped.GetProperty("answerMode").GetString());
            Assert.Equal(0, stopped.GetProperty("inputs").GetArrayLength());
        }

        // A stopped review leaves the original answer in place and is retried as the same review.
        var before = await http.GetFromJsonAsync<JsonElement>($"{path}/conversations/{conversation}");
        Assert.Equal<string?[]>([null, null, null, null, "deep"], Labels(before));
        var retry = await Admit(http, $"{path}/executions/{run.Id}/resume", new { });
        Assert.Equal(("review", "two"), (retry.AnswerMode, retry.ReviewedAnswer));
        Assert.Equal(expected, retry.Messages);
        (await Save(http, path, retry.Id, answer: "checked")).EnsureSuccessStatusCode();
        Assert.Equal(images, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image"));

        var detail = await http.GetFromJsonAsync<JsonElement>($"{path}/conversations/{conversation}");
        Assert.Equal<string?[]>([null, null, null, null, "deep", "review"], Labels(detail));
        Assert.Equal("two,checked", string.Join(",", detail.GetProperty("messages").EnumerateArray().TakeLast(2)
            .Select(m => m.GetProperty("content").GetString())));
        Assert.Equal("review", detail.GetProperty("execution").GetProperty("answerMode").GetString());

        var follow = await Admit(http, path + "/chat", new { conversationId = conversation, messages = new[] { new TutorMessage("user", "why") } });
        Assert.Null(follow.AnswerMode);
        Assert.Equal(["first", "one", "", "caption", "two", "checked", "why"], follow.Messages.Select(m => m.Content));

        await using var db = fixture.Context();
        var key = await new AgentKeyStore(db).IssueAsync("reader", ["http"], [student], [2], ["tutoring:read"], null, default);
        http.DefaultRequestHeaders.Remove("X-Ruoyu-Account-Id");
        http.DefaultRequestHeaders.Authorization = new("Bearer", key.Token);
        var page = await http.GetFromJsonAsync<JsonElement>($"/agent/v1/students/{student}/tutoring/conversations/{conversation}?page=4");
        Assert.Equal("review", page.GetProperty("answerMode").GetString());
        Assert.Equal(second.Id, page.GetProperty("reviewOf").GetGuid());
        Assert.Equal(run.Id, page.GetProperty("retryOf").GetGuid());
        Assert.Equal(0, page.GetProperty("inputs").GetArrayLength());
        Assert.Equal(3, page.GetProperty("summary").GetProperty("revision").GetInt32());

        // Deleting the learner removes attempts that refer to each other.
        await fixture.SqlAsync("DELETE FROM student_profile");
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution"));
    }

    [Fact]
    public async Task ReviewAcceptsOnlyTheNewestAnswerOfItsOwnConversation()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var other = await Answered(http, path, "elsewhere", questions: new TutorMessage("user", "other"));
        var first = await Answered(http, path, "one", questions: new TutorMessage("user", "first"));
        var conversation = first.ConversationId;
        var second = await Answered(http, path, "two", conversation, questions: new TutorMessage("user", "second"));
        async Task<(HttpStatusCode, string?)> Review(Guid target, object body)
        {
            using var response = await http.PostAsJsonAsync($"{path}/executions/{target}/review", body);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            return (response.StatusCode, json.TryGetProperty("error", out var error) ? error.GetProperty("code").GetString() : null);
        }
        var valid = new { conversationId = conversation };
        var invalid = (HttpStatusCode.BadRequest, "INVALID_REQUEST");
        Assert.Equal(invalid, await Review(second.Id, new { }));
        Assert.Equal(invalid, await Review(second.Id, new { conversationId = conversation, messages = new[] { new TutorMessage("user", "forged") } }));
        Assert.Equal(invalid, await Review(second.Id, new { conversationId = conversation, answerMode = "deep" }));
        Assert.Equal((HttpStatusCode.NotFound, "EXECUTION_NOT_FOUND"), await Review(other.Id, valid));
        Assert.Equal((HttpStatusCode.NotFound, "EXECUTION_NOT_FOUND"), await Review(Guid.NewGuid(), valid));
        Assert.Equal((HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND"), await Review(second.Id, new { conversationId = Guid.NewGuid() }));
        var changed = (HttpStatusCode.Conflict, "EXECUTION_STATE_CHANGED");
        Assert.Equal(changed, await Review(first.Id, valid));

        var asked = await Admit(http, path + "/chat", new { conversationId = conversation, messages = new[] { new TutorMessage("user", "third") } });
        Assert.Equal((HttpStatusCode.Conflict, "CONVERSATION_BUSY"), await Review(second.Id, valid));
        (await Save(http, path, asked.Id, "failed", "")).EnsureSuccessStatusCode();
        Assert.Equal(changed, await Review(asked.Id, valid));
        Assert.Equal(3L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution WHERE status='completed'"));

        var run = await Admit(http, $"{path}/executions/{second.Id}/review", valid);
        (await Save(http, path, run.Id, answer: "checked")).EnsureSuccessStatusCode();
        Assert.Equal(changed, await Review(run.Id, valid));
        Assert.Equal(changed, await Review(second.Id, valid));

        // The original answer and its review both count towards the saved history.
        var longest = await Answered(http, path, "start", questions: new TutorMessage("user", "start"));
        await fixture.SqlAsync($"""
            INSERT INTO tutoring_execution(student_id,id,conversation_id,agent,inputs,has_image,status,answer)
            SELECT '{student}',gen_random_uuid(),'{longest.ConversationId}','test','[{"{"}"role":"user","content":"q"{"}"}]',false,'completed','a'
            FROM generate_series(1,38)
            """);
        var last = await Answered(http, path, "end", longest.ConversationId, questions: new TutorMessage("user", "end"));
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, "PAYLOAD_TOO_LARGE"),
            await Review(last.Id, new { conversationId = longest.ConversationId }));
    }

    [Fact]
    public async Task UpgradeKeepsHistoryAndNoOlderReleaseCanDowngradeASavedMode()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync(initialize: false);
        await using var db = fixture.Context();
        var migrator = db.GetService<IMigrator>();
        const string previous = "20261226010000_AddTutoringSoftDeletion";
        await migrator.MigrateAsync(previous);
        var learner = new StudentProfileEntity { Name = "sample", Grade = 7 };
        db.StudentProfiles.Add(learner);
        await db.SaveChangesAsync();
        var conversation = Guid.NewGuid();
        await fixture.SqlAsync($"INSERT INTO tutoring_conversation(student_id,id,title) VALUES ('{learner.Id}','{conversation}','saved')");
        // The columns that the previous release writes.
        Task Insert(Guid id, Guid? retry, string status) => fixture.SqlAsync($"""
            INSERT INTO tutoring_execution(student_id,id,conversation_id,retry_of,agent,inputs,has_image,status,answer)
            VALUES ('{learner.Id}','{id}','{conversation}',{(retry is null ? "NULL" : $"'{retry}'")},'old','[]',false,'{status}','answer')
            """);
        await Insert(Guid.NewGuid(), Guid.NewGuid(), "completed");
        await migrator.MigrateAsync();
        await migrator.MigrateAsync(previous);
        await db.Database.MigrateAsync();

        var store = new TutoringStore(db, new SharedOriginalStore(db, fixture.Oss.Object));
        var run = await store.AdmitAsync(learner.Id, Guid.NewGuid(), conversation, null, [new("user", "hard")], "test", default, "deep");
        await store.StopAsync(learner.Id, run.Id, default);
        var error = await Assert.ThrowsAsync<PostgresException>(() => Insert(Guid.NewGuid(), run.Id, "failed"));
        Assert.Equal("fk_tutoring_retry_mode", error.ConstraintName);
        await Insert(Guid.NewGuid(), null, "completed");
        await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        var rows = await store.AttemptsAsync(learner.Id, conversation, null, false, default);
        Assert.Equal<string?[]>([null, "deep", null], rows.Select(row => row.AnswerMode).ToArray());
        await DatabaseInitializer.InitializeAsync(db, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
    }
}
