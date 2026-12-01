using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ruoyu.Study.Student.Database.Entities;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class AdminStudentDirectoryPostgresTests
{
    [Fact]
    public async Task SearchRequiresItsOwnKeyAndReturnsOnlyPagedDirectoryFields()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await using (var db = fixture.Context())
        {
            db.StudentProfiles.AddRange(Enumerable.Range(1, 21).Select(_ => new StudentProfileEntity { Name = "小明", Grade = 3 }));
            db.StudentProfiles.Add(new StudentProfileEntity { Name = "小红", Grade = 4 });
            await db.SaveChangesAsync();
        }

        await fixture.StartAsync();
        var client = fixture.Client!;
        const string path = "/api/admin/integrations/student-directory/search";
        var config = fixture.App!.Configuration;
        var key = Guid.NewGuid().ToString("N");
        config["AdminStudentDirectory:EmendaApiKey"] = "";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(path + "?q=明")).StatusCode);
        config["AdminStudentDirectory:EmendaApiKey"] = key + " ";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(path + "?q=明")).StatusCode);
        config["AdminStudentDirectory:EmendaApiKey"] = key;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path + "?q=明")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/students?name=明")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Studia-Admin-Api-Key", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path + "?q=明")).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Studia-Admin-Api-Key");
        client.DefaultRequestHeaders.Add("X-Studia-Admin-Api-Key", key);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(path + "?q=%20")).StatusCode);
        using var first = await client.GetAsync(path + "?q=%20明%20");
        Assert.True(first.Headers.CacheControl?.NoStore);
        var data = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(2, data.GetProperty("nextPage").GetInt32());
        var items = data.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(20, items.Length);
        Assert.All(items, item =>
        {
            Assert.Equal(new[] { "grade", "id", "name" }, item.EnumerateObject().Select(p => p.Name).Order().ToArray());
            Assert.Equal("小明", item.GetProperty("name").GetString());
        });
        var last = (await client.GetFromJsonAsync<JsonElement>(path + "?q=明&page=2")).GetProperty("data");
        Assert.Equal(JsonValueKind.Null, last.GetProperty("nextPage").ValueKind);
        var id = Assert.Single(last.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        Assert.DoesNotContain(items, item => item.GetProperty("id").GetGuid() == id);
    }
}
