using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Ruoyu.Study.Student.Database.Entities;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class AnalysisArchiveTests
{
    [Fact]
    public async Task ReadBackVersionsUnderScopedRolesWithoutLeakingPrivateEvidence()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var student = new StudentProfileEntity { Name = "Archive fixture", Grade = 9 };
        await using (var db = fixture.Context())
        {
            db.StudentProfiles.Add(student);
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync();
        var config = fixture.App!.Configuration;
        var tool = Guid.NewGuid().ToString("N");
        var portal = Guid.NewGuid().ToString("N");
        var teacher = Guid.NewGuid().ToString("N");
        config["AnalysisArchive:StudentPortalKey"] = portal;
        config["AnalysisArchive:TeacherPortalKey"] = teacher;
        const string prefix = "AnalysisArchive:Tools:0:";
        config[prefix + "Key"] = tool;
        config[prefix + "Write"] = "true";
        config[prefix + "Author"] = "test";
        config[prefix + "Subject"] = "2";
        config[prefix + "StudentId"] = student.Id.ToString();
        config[prefix + "ExpiresAt"] = DateTimeOffset.UtcNow.AddHours(1).ToString("O");

        var client = fixture.Client!;
        var path = $"/api/students/{student.Id}/analysis-reports";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", tool);
        var pdf = "%PDF-1.7\nfixture"u8.ToArray();
        var file = new { name = "report.pdf", content = pdf, sha256 = Convert.ToHexStringLower(SHA256.HashData(pdf)), purpose = "report", audience = "student" };
        var input = new
        {
            requestId = Guid.NewGuid(), subject = 2, term = "9A", analysisDate = "2026-12-13", expectedRevision = 0,
            reason = "Initial analysis",
            body = new { title = "Report", summary = "Focus", scope = "Samples", evidence = new { item = new { text = "restricted" } },
                findings = new[] { new { title = "Review", assessment = "Hypothesis", evidence = new[] { "item" }, nextQuestion = "What changes?" } } },
            files = new[] { file, file with { name = "key.pdf", purpose = "answer", audience = "teacher" },
                file with { name = "worksheet.pdf", purpose = "exercise" },
                file with { name = "restricted.pdf", purpose = "exercise", audience = "teacher" } }
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, input with { files = new[] { file with { sha256 = "broken" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, input with { subject = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/students/{Guid.NewGuid()}/analysis-reports")).StatusCode);
        var first = await client.PostAsJsonAsync(path, input);
        first.EnsureSuccessStatusCode();
        var receipt = await first.Content.ReadFromJsonAsync<JsonElement>();
        var id = receipt.GetProperty("id").GetGuid();
        var revisions = $"{path}/{id}/revisions";
        Assert.Equal(await first.Content.ReadAsStringAsync(), await (await client.PostAsJsonAsync(path, input)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, input with { reason = "Conflict" })).StatusCode);

        var update = input with { requestId = Guid.NewGuid(), expectedRevision = 1, reason = "Correction", body = input.body with { summary = "Updated" } };
        var responses = await Task.WhenAll(client.PostAsJsonAsync(revisions, update),
            client.PostAsJsonAsync(revisions, update with { requestId = Guid.NewGuid() }));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var unfiltered = await client.GetFromJsonAsync<JsonElement>(path + "?term=");
        Assert.Single(unfiltered.GetProperty("items").EnumerateArray());
        var page = await client.GetFromJsonAsync<JsonElement>(path + "?term=9A");
        Assert.Equal("Updated", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("summary").GetString());
        var detail = await client.GetFromJsonAsync<JsonElement>(revisions + "/1");
        Assert.Equal(2, detail.GetProperty("versions").GetArrayLength());
        Assert.Equal("Focus", detail.GetProperty("body").GetProperty("summary").GetString());
        Assert.Contains("restricted", detail.ToString());
        var next = new
        {
            requestId = Guid.NewGuid(), input.subject, input.term, analysisDate = "2026-12-14",
            previousReport = id, previousRevision = 2, input.expectedRevision, input.reason, input.body, input.files
        };
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, next with { previousRevision = 3 })).StatusCode);
        (await client.PostAsJsonAsync(path, next)).EnsureSuccessStatusCode();
        var key = detail.GetProperty("files")[0].GetProperty("id").GetGuid();
        var download = $"{revisions}/1/files/{key}";
        var exercise = detail.GetProperty("files").EnumerateArray()
            .Single(f => f.GetProperty("name").GetString() == "worksheet.pdf").GetProperty("id").GetGuid();
        var link = $"{revisions}/1/files/{exercise}/homework?subject=2";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsync(link, null)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Archive-Audience", "student");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Archive-Audience");
        client.DefaultRequestHeaders.Authorization = new("Bearer", teacher);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(download + "?subject=3")).StatusCode);
        Assert.Equal(pdf, await client.GetByteArrayAsync(download + "?subject=2"));
        foreach (var f in detail.GetProperty("files").EnumerateArray().Where(f => f.GetProperty("id").GetGuid() != exercise))
            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync(
                $"{revisions}/1/files/{f.GetProperty("id").GetGuid()}/homework?subject=2", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync(link.Replace("subject=2", "subject=3"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync($"{revisions}/2/files/{exercise}/homework?subject=2", null)).StatusCode);
        var attempts = await Task.WhenAll(client.PutAsync(link, null), client.PutAsync(link, null));
        var reserve = await attempts[0].EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        var homework = reserve.GetProperty("homeworkId").GetGuid();
        Assert.False(reserve.GetProperty("confirmed").GetBoolean());
        Assert.Equal(homework, (await attempts[1].EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("homeworkId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync(link + "&confirm=" + Guid.NewGuid(), null)).StatusCode);
        var pending = await client.GetStringAsync(revisions + "/1?subject=2");
        Assert.Contains("\"publicationPending\":true", pending);
        Assert.DoesNotContain(homework.ToString(), pending);
        (await client.PutAsync(link + "&confirm=" + homework, null)).EnsureSuccessStatusCode();
        (await client.PutAsync(link + "&confirm=" + homework, null)).EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new("Bearer", portal);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(download)).StatusCode);
        var visible = await client.GetStringAsync(revisions + "/1");
        Assert.DoesNotContain("restricted", visible);
        Assert.DoesNotContain("key.pdf", visible);
        Assert.Contains(homework.ToString(), visible);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsync(link, null)).StatusCode);
        Assert.DoesNotContain(homework.ToString(), await client.GetStringAsync(revisions + "/2"));
        Assert.Contains("What changes?", visible);
        Assert.Equal(pdf, await client.GetByteArrayAsync($"{revisions}/1/files/{detail.GetProperty("files")[1].GetProperty("id").GetGuid()}"));
        client.DefaultRequestHeaders.Authorization = new("Bearer", tool);
        Assert.Contains(homework.ToString(), await client.GetStringAsync(revisions + "/1"));
        config[prefix + "ExpiresAt"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
    }
}
