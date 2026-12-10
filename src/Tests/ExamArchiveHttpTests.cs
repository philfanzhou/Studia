using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ruoyu.Study.Student.Database.Entities;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class ExamArchiveHttpTests
{
    [Fact]
    public async Task OrderedOriginalsAndScoresSurviveRetriesAndRemainStudentScoped()
    {
        await using var f = await StudentPostgresFixture.CreateAsync();
        var student = Guid.NewGuid();
        await using (var db = f.Context())
        {
            db.StudentProfiles.Add(new StudentProfileEntity { Id = student, Name = "Exam fixture", Grade = 8 });
            await db.SaveChangesAsync();
        }
        await f.StartAsync();
        using var client = f.Client!;
        var id = Guid.NewGuid();
        var root = $"/api/students/{student}/exams";
        var path = $"{root}/{id}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(root)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", f.Name);
        var red = SharedOriginalHttpTests.Png;
        var white = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4//8/AAX+Av4N70a4AAAAAElFTkSuQmCC");
        MultipartFormDataContent Paper(string title)
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent(title), "title" }, { new StringContent("2"), "subject" },
                { new StringContent("2026-11-12"), "examDate" }
            };
            foreach (var bytes in new[] { white, red, white })
                form.Add(new ByteArrayContent(bytes), "pages", "page.png");
            return form;
        }
        using var first = Paper("Midterm");
        (await client.PutAsync(path, first)).EnsureSuccessStatusCode();
        Assert.Equal(0L, await f.ScalarAsync<long>("SELECT count(*) FROM image_upload_record"));
        Assert.Equal(2L, await f.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
        Assert.Equal(white, await client.GetByteArrayAsync(path + "/pages/1"));
        Assert.Equal(red, await client.GetByteArrayAsync(path + "/pages/2"));
        Assert.Equal(white, await client.GetByteArrayAsync(path + "/pages/3"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/students/{Guid.NewGuid()}/exams/{id}/pages/1")).StatusCode);
        (await client.PutAsJsonAsync(path + "/score", new { score = 96.5, maxScore = 120 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(path + "/score", new { score = 121, maxScore = 120 })).StatusCode);
        using var retry = Paper("Midterm");
        (await client.PutAsync(path, retry)).EnsureSuccessStatusCode();
        using var changed = Paper("Final");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsync(path, changed)).StatusCode);
        var exam = (await client.GetFromJsonAsync<JsonElement>(root + "?subject=2")).GetProperty("data").GetProperty("items")[0];
        Assert.Equal(96.5m, exam.GetProperty("score").GetDecimal());
        Assert.Equal(3, exam.GetProperty("pageCount").GetInt32());
        var job = Guid.NewGuid();
        (await client.PutAsync(path + "/analysis/" + job, null)).EnsureSuccessStatusCode();
        (await client.PutAsync(path + "/analysis/" + job, null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsync(path + "/analysis/" + Guid.NewGuid(), null)).StatusCode);
        var results = path + "/analysis/" + job + "/result";
        (await client.PutAsJsonAsync(results, new { version = 2, total = 17, incorrect = 2, uncertain = 1 })).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync(results, new { version = 1, total = 12, incorrect = 1, uncertain = 0 })).EnsureSuccessStatusCode();
        var snapshot = (await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal(17, snapshot.GetProperty("resultTotal").GetInt32());
        Assert.Equal(2, snapshot.GetProperty("resultVersion").GetInt32());
        Assert.Equal(white, await client.GetByteArrayAsync(path + "/pages/1"));
    }
}
