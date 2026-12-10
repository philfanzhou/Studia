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
        async Task<Guid> Upload(byte[] bytes)
        {
            using var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new("image/png");
            using var response = await client.PutAsync($"/api/students/{student}/worksheet-pages", content);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("imageId").GetGuid();
        }
        var pages = new[] { await Upload(white), await Upload(red), await Upload(white) };
        Assert.Equal(pages[0], pages[2]);
        JsonContent Paper(string title) => JsonContent.Create(new { title, subject = 2, examDate = "2026-11-12", pages });
        using var foreign = Paper("Forbidden page reference");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync($"/api/students/{Guid.NewGuid()}/exams/{id}", foreign)).StatusCode);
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
        var longPaper = new { title = "Full exam", subject = 2, examDate = "2026-11-12", pages = Enumerable.Repeat(pages[0], 60) };
        var longPath = $"{root}/{Guid.NewGuid()}";
        (await client.PutAsJsonAsync(longPath, longPaper)).EnsureSuccessStatusCode();
        var manifest = (await client.GetFromJsonAsync<JsonElement>(longPath + "/page-ids")).GetProperty("data");
        Assert.Equal(60, manifest.GetArrayLength());
        Assert.Equal(pages[0], manifest[59].GetGuid());
        var job = Guid.NewGuid();
        (await client.PutAsync(path + "/analysis/" + job, null)).EnsureSuccessStatusCode();
        (await client.PutAsync(path + "/analysis/" + job, null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsync(path + "/analysis/" + Guid.NewGuid(), null)).StatusCode);
        var holds = $"/api/students/{student}/emenda-jobs/{job}/originals";
        using var resolve = JsonContent.Create(new { pages });
        using var descriptors = await f.SendAsync(HttpMethod.Post, $"/api/students/{student}/worksheet-pages/resolve", "originals.hold", resolve);
        var ordered = (await descriptors.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(pages, ordered.EnumerateArray().Select(row => row.GetProperty("imageId").GetGuid()));
        Assert.Equal(0L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        using var selection = JsonContent.Create(new { pages });
        (await f.SendAsync(HttpMethod.Post, holds + "/references", "originals.hold", selection)).EnsureSuccessStatusCode();
        Assert.Equal(2L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        using var held = await f.SendAsync(HttpMethod.Get, holds + "/" + pages[0], "originals.hold");
        Assert.Equal(white, await held.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync());
        using var other = JsonContent.Create(new { pages });
        Assert.Equal(HttpStatusCode.NotFound, (await f.SendAsync(HttpMethod.Post,
            holds.Replace(student.ToString(), Guid.NewGuid().ToString()) + "/references", "originals.hold", other)).StatusCode);
        async Task<HttpResponseMessage> AttachDerivedAsync(byte marker)
        {
            using var content = new ByteArrayContent([.. red, marker]);
            content.Headers.ContentType = new("image/png");
            return await f.SendAsync(HttpMethod.Post, holds, "originals.hold", content);
        }
        using var derived = await AttachDerivedAsync(1);
        var derivedId = (await derived.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("imageId").GetGuid();
        foreach (var original in pages.Distinct())
            (await f.SendAsync(HttpMethod.Delete, holds + "/" + original)).EnsureSuccessStatusCode();
        using var second = await AttachDerivedAsync(2);
        var secondId = (await second.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("imageId").GetGuid();
        foreach (var original in new[] { derivedId, secondId })
            (await f.SendAsync(HttpMethod.Delete, holds + "/" + original)).EnsureSuccessStatusCode();
        using var revoked = await AttachDerivedAsync(3);
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        var results = path + "/analysis/" + job + "/result";
        (await client.PutAsJsonAsync(results, new { version = 2, total = 17, incorrect = 2, uncertain = 1 })).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync(results, new { version = 1, total = 12, incorrect = 1, uncertain = 0 })).EnsureSuccessStatusCode();
        var snapshot = (await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal(17, snapshot.GetProperty("resultTotal").GetInt32());
        Assert.Equal(2, snapshot.GetProperty("resultVersion").GetInt32());
        Assert.Equal(white, await client.GetByteArrayAsync(path + "/pages/1"));
    }
}
