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
        Guid? conversation = null, params TutorMessage[] questions)
    {
        var run = await Admit(http, path + "/chat", new { conversationId = conversation, messages = questions });
        (await Save(http, path, run.Id, answer: answer)).EnsureSuccessStatusCode();
        return run;
    }

    private static (string?, Guid, Guid?)[] Answers(JsonElement detail) => detail.GetProperty("messages").EnumerateArray()
        .Where(m => m.GetProperty("role").GetString() == "assistant")
        .Select(m => (m.GetProperty("content").GetString(), m.GetProperty("executionId").GetGuid(), Link(m))).ToArray();

    private static Guid? Link(JsonElement value) => value.GetProperty("reviewOf") is { ValueKind: JsonValueKind.String } link ? link.GetGuid() : null;

    [Fact]
    public async Task ReviewLinksToItsAnswerAndRecordsNoQuestion()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var first = await Answered(http, path, "one", questions: new TutorMessage("user", "first"));
        var conversation = first.ConversationId;
        var second = await Answered(http, path, "two", conversation, new("user", "", Photo), new("user", "caption", Photo));
        var images = await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image");

        var run = await Admit(http, path + "/chat", new { conversationId = conversation, reviewOf = second.Id });
        Assert.Equal(second.Id, run.ReviewOf);
        TutorMessage[] history = [new("user", "first"), new("assistant", "one"), new("user", "", Photo), new("user", "caption", Photo), new("assistant", "two")];
        Assert.Equal(history, run.Messages);
        using (var stop = await http.PostAsJsonAsync($"{path}/executions/{run.Id}/stop", new { }))
        {
            var stopped = await stop.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("cancelled", stopped.GetProperty("status").GetString());
            Assert.Equal(second.Id, Link(stopped));
            Assert.Equal(0, stopped.GetProperty("inputs").GetArrayLength());
        }

        // A stopped review leaves the original answer in place, and a retry keeps the link.
        var before = await http.GetFromJsonAsync<JsonElement>($"{path}/conversations/{conversation}");
        Assert.Equal<(string?, Guid, Guid?)[]>([("one", first.Id, null), ("two", second.Id, null)], Answers(before));
        var retry = await Admit(http, $"{path}/executions/{run.Id}/resume", new { });
        Assert.Equal(second.Id, retry.ReviewOf);
        Assert.Equal(history, retry.Messages);
        (await Save(http, path, retry.Id, answer: "checked")).EnsureSuccessStatusCode();
        Assert.Equal(images, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_image"));

        var detail = await http.GetFromJsonAsync<JsonElement>($"{path}/conversations/{conversation}");
        Assert.Equal<(string?, Guid, Guid?)[]>([("one", first.Id, null), ("two", second.Id, null), ("checked", retry.Id, second.Id)], Answers(detail));
        Assert.Equal(second.Id, Link(detail.GetProperty("execution")));

        using var follow = await http.PostAsJsonAsync(path + "/chat",
            new { conversationId = conversation, messages = new[] { new TutorMessage("user", "why") } });
        var raw = await follow.Content.ReadAsStringAsync();
        Assert.DoesNotContain("reviewOf", raw);
        Assert.Equal(["first", "one", "", "caption", "two", "checked", "why"],
            JsonSerializer.Deserialize<TutorAdmission>(raw, JsonSerializerOptions.Web)!.Messages.Select(m => m.Content));

        await using var db = fixture.Context();
        var key = await new AgentKeyStore(db).IssueAsync("reader", ["http"], [student], [2], ["tutoring:read"], null, default);
        http.DefaultRequestHeaders.Remove("X-Ruoyu-Account-Id");
        http.DefaultRequestHeaders.Authorization = new("Bearer", key.Token);
        var page = await http.GetFromJsonAsync<JsonElement>($"/agent/v1/students/{student}/tutoring/conversations/{conversation}?page=4");
        Assert.Equal(second.Id, Link(page));
        Assert.Equal(run.Id, page.GetProperty("retryOf").GetGuid());
        Assert.Equal(0, page.GetProperty("inputs").GetArrayLength());

        // Deleting the learner removes attempts that refer to each other.
        await fixture.SqlAsync("DELETE FROM student_profile");
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution"));
    }

    [Fact]
    public async Task ReviewLinksOnlyToACompletedAnswerOfItsOwnConversation()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var (student, http) = await Setup(fixture);
        var path = $"/api/students/{student}/tutoring";
        var other = await Answered(http, path, "elsewhere", questions: new TutorMessage("user", "other"));
        var first = await Answered(http, path, "one", questions: new TutorMessage("user", "first"));
        var conversation = first.ConversationId;
        async Task<(HttpStatusCode, string?)> Review(object body)
        {
            using var response = await http.PostAsJsonAsync(path + "/chat", body);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            return (response.StatusCode, json.TryGetProperty("error", out var error) ? error.GetProperty("code").GetString() : null);
        }
        object To(Guid target) => new { conversationId = conversation, reviewOf = target };
        var invalid = (HttpStatusCode.BadRequest, "INVALID_REQUEST");
        Assert.Equal(invalid, await Review(new { reviewOf = first.Id }));
        Assert.Equal(invalid, await Review(new { conversationId = conversation }));
        Assert.Equal(invalid, await Review(new { conversationId = conversation, reviewOf = first.Id, messages = new[] { new TutorMessage("user", "forged") } }));
        Assert.Equal((HttpStatusCode.NotFound, "EXECUTION_NOT_FOUND"), await Review(To(other.Id)));
        Assert.Equal((HttpStatusCode.NotFound, "EXECUTION_NOT_FOUND"), await Review(To(Guid.NewGuid())));
        Assert.Equal((HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND"), await Review(new { conversationId = Guid.NewGuid(), reviewOf = first.Id }));

        var asked = await Admit(http, path + "/chat", new { conversationId = conversation, messages = new[] { new TutorMessage("user", "next") } });
        Assert.Equal((HttpStatusCode.Conflict, "CONVERSATION_BUSY"), await Review(To(first.Id)));
        (await Save(http, path, asked.Id, "failed", "")).EnsureSuccessStatusCode();
        Assert.Equal((HttpStatusCode.Conflict, "EXECUTION_STATE_CHANGED"), await Review(To(asked.Id)));
        Assert.Equal(3L, await fixture.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution"));
    }

    [Fact]
    public async Task UpgradeKeepsHistoryAndDowngradeRefusesToLoseAReview()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync(initialize: false);
        await using var db = fixture.Context();
        var migrator = db.GetService<IMigrator>();
        const string previous = "20261226010000_AddTutoringSoftDeletion";
        await migrator.MigrateAsync(previous);
        var learner = new StudentProfileEntity { Name = "sample", Grade = 7 };
        db.StudentProfiles.Add(learner);
        await db.SaveChangesAsync();
        Guid conversation = Guid.NewGuid(), saved = Guid.NewGuid();
        await fixture.SqlAsync($"INSERT INTO tutoring_conversation(student_id,id,title) VALUES ('{learner.Id}','{conversation}','saved')");
        // The columns that the previous release writes.
        Task Insert(Guid id) => fixture.SqlAsync($"""
            INSERT INTO tutoring_execution(student_id,id,conversation_id,agent,inputs,has_image,status,answer)
            VALUES ('{learner.Id}','{id}','{conversation}','old','[]',false,'completed','answer')
            """);
        await Insert(saved);
        await migrator.MigrateAsync();
        await migrator.MigrateAsync(previous);
        await db.Database.MigrateAsync();

        var store = new TutoringStore(db, new SharedOriginalStore(db, fixture.Oss.Object));
        var run = await store.AdmitAsync(learner.Id, Guid.NewGuid(), conversation, null, [], "test", default, saved);
        await store.StopAsync(learner.Id, run.Id, default);
        await Insert(Guid.NewGuid());
        await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        var rows = await store.AttemptsAsync(learner.Id, conversation, null, false, default);
        Assert.Equal<Guid?[]>([null, saved, null], rows.Select(row => row.ReviewOf).ToArray());
        await DatabaseInitializer.InitializeAsync(db, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
    }
}
