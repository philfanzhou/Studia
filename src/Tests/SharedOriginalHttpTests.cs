using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ruoyu.Study.Student.Domain.Services;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class SharedOriginalHttpTests
{
    internal static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");
    private static ByteArrayContent Image()
    {
        var body = new ByteArrayContent(Png);
        body.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return body;
    }

    [Fact]
    public async Task ChatPreservesOriginalAboveOldLimitAndRejectsOversize()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await fixture.SeedAsync();
        await fixture.StartAsync();
        var client = fixture.Client!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Name);
        var path = $"/api/students/student-a/conversations/{Guid.NewGuid()}/originals";
        var bytes = new byte[10 * 1024 * 1024];
        Png.CopyTo(bytes, 0);
        using var body = new ByteArrayContent(bytes);
        body.Headers.ContentType = new("image/png");
        var response = await client.PostAsync(path, body);
        var data = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(bytes, await client.GetByteArrayAsync($"{path}/{data.GetProperty("imageId").GetGuid()}"));
        using var oversized = new ByteArrayContent(new byte[bytes.Length + 1]);
        oversized.Headers.ContentType = new("image/png");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync(path, oversized)).StatusCode);
    }

    [Fact]
    public async Task RetiredWritesLeaveHistoricalRecordAndAttachedOriginalUnchanged()
    {
        await using var f = await StudentPostgresFixture.CreateAsync();
        var history = await f.SeedAsync();
        await f.StartAsync();
        var client = f.Client!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", f.Name);
        const string uploads = "/api/students/student-a/uploads";
        var record = $"{uploads}/{history.Id}";
        var chat = $"/api/students/student-a/conversations/{Guid.NewGuid()}/originals";
        var attached = await client.PostAsync(chat, Image());
        var id = (await attached.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("imageId").GetGuid();
        var key = await f.ScalarAsync<string>("SELECT object_key FROM shared_original");
        var stage = $"uploads/staging/{Guid.NewGuid():N}/upload.jpg";
        await f.Files.WriteAsync(stage, Png);
        var body = new { stagingPaths = new[] { stage }, objectPath = key };
        var before = await client.GetStringAsync(record);
        var entry = JsonDocument.Parse(before).RootElement.GetProperty("data").GetProperty("imageEntries")[0];
        Assert.Equal(history.ImagePaths[0].Path, entry.GetProperty("path").GetString());
        Assert.False(entry.TryGetProperty("imageId", out _));
        var storageCalls = f.Oss.Invocations.Count;

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsJsonAsync(uploads, body)).StatusCode);
        foreach (var path in new[] { uploads + "/by-paths", uploads + "/returned", record + "/append", $"{chat}/{id}/submit",
            $"{chat}/{id}/from-upload/{history.Id}", record + "/originals/presigned-url", "/api/oss/presigned-url" })
        {
            var status = (await client.PostAsJsonAsync(path, body)).StatusCode;
            Assert.True(status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"POST {path} returned {status}");
        }
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync($"{chat}/{id}")).StatusCode);

        Assert.Equal(before, await client.GetStringAsync(record));
        Assert.Equal(storageCalls, f.Oss.Invocations.Count);
        Assert.Equal(1L, await f.ScalarAsync<long>("SELECT count(*) FROM image_upload_record"));
        Assert.Equal(1L, await f.ScalarAsync<long>("SELECT count(*) FROM image_fingerprint"));
        Assert.True(await f.ScalarAsync<bool>("SELECT to_regclass('returned_record_operation') IS NULL"));
        Assert.True(await f.ScalarAsync<bool>("SELECT to_regclass('original_upload_hold') IS NULL"));
        Assert.Equal(1L, await f.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
        Assert.Equal(1L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        Assert.Equal(Png, await client.GetByteArrayAsync($"{chat}/{id}"));
        // No background worker drains the fixture's queue: a sentinel must be first.
        var queue = f.App!.Services.GetRequiredService<IUploadAnalysisQueue>();
        var sentinel = Guid.NewGuid();
        Assert.True(queue.Enqueue(sentinel));
        Assert.Equal(sentinel, await queue.DequeueAsync(CancellationToken.None));
    }

    [Fact]
    public async Task UnavailableStorageNeverPublishesAndLostPutResponseDoesNotWriteAgain()
    {
        await using var f = await StudentPostgresFixture.CreateAsync(); await f.StartAsync();
        var client = f.Client!; client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", f.Name);
        var chat = $"/api/students/student-a/conversations/{Guid.NewGuid()}/originals";
        int downloads=0;
        f.BeforeDownload = _ => ++downloads == 2 ? throw new IOException("Simulated response failure after put.") : Task.CompletedTask;
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsync(chat,Image())).StatusCode);
        Assert.Equal(0L,await f.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
        Assert.Equal(0L,await f.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        f.BeforeDownload=null;
        var success=await client.PostAsync(chat,Image()); success.EnsureSuccessStatusCode();
        Assert.Single(f.Oss.Invocations.Where(i=>i.Method.Name=="UploadAsync"));
        var image=(await success.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("imageId").GetGuid();
        var key=await f.ScalarAsync<string>("SELECT object_key FROM shared_original");
        await f.Files.WriteAsync(key,new byte[Png.Length]);
        Assert.Equal(HttpStatusCode.InternalServerError,(await client.GetAsync(chat+"/"+image)).StatusCode);
        Assert.Equal(0L,await f.ScalarAsync<long>("SELECT count(*) FROM image_upload_record"));
        Assert.Single(f.Oss.Invocations.Where(i=>i.Method.Name=="UploadAsync"));
    }

    [Fact]
    public async Task ConcurrentChatAndJobHoldsDoNotSubmitAndOnlyTheirOwnerCanRead()
    {
        await using var f = await StudentPostgresFixture.CreateAsync();
        await f.StartAsync();
        var conversation = Guid.NewGuid();
        var chat = $"/api/students/student-a/conversations/{conversation}/originals";
        var jobId = Guid.NewGuid();
        var job = $"/api/students/student-a/emenda-jobs/{jobId}/originals";
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Client!.PostAsync(chat, Image())).StatusCode);
        f.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", f.Name);
        f.Client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var posts = await Task.WhenAll(f.Client.PostAsync(chat, Image()), f.Client.PostAsync(chat, Image()));
        foreach (var post in posts) post.EnsureSuccessStatusCode();
        var descriptors = await Task.WhenAll(posts.Select(async post => (await post.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data")));
        var id = descriptors[0].GetProperty("imageId").GetGuid();
        Assert.All(descriptors, d => { Assert.Equal(id, d.GetProperty("imageId").GetGuid()); Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Png)), d.GetProperty("sha256").GetString()); });
        Assert.All(descriptors, d => Assert.False(d.TryGetProperty("objectKey", out _)));
        Assert.Equal(HttpStatusCode.Conflict, (await f.SendAsync(HttpMethod.Post, job, "originals.hold", Image())).StatusCode);
        Assert.Equal(1L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        var link = $"{chat}/{id}/emenda-jobs/{jobId}";
        (await f.Client.PutAsync(link, null)).EnsureSuccessStatusCode();
        (await f.Client.PutAsync(link, null)).EnsureSuccessStatusCode();
        Assert.Equal(2L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        Assert.Equal(Png, await f.Client.GetByteArrayAsync(chat + "/" + id));
        Assert.Equal(HttpStatusCode.NotFound,(await f.Client.GetAsync(chat.Replace("student-a", "student-b") + "/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.Client.GetAsync(chat.Replace(conversation.ToString(), Guid.NewGuid().ToString()) + "/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await f.SendAsync(HttpMethod.Get, job + "/" + id, "other.scope")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await f.SendAsync(HttpMethod.Delete, job.Replace("student-a", "student-b") + "/" + id, "originals.hold")).StatusCode);
        Assert.Equal(Png, await (await f.SendAsync(HttpMethod.Get, job + "/" + id, "originals.hold")).Content.ReadAsByteArrayAsync());
        var update = $"{job}/{id}/content?expectedRevision=1";
        using var changed = new ByteArrayContent([..Png, 1]);
        changed.Headers.ContentType = new("image/png");
        Assert.Equal(HttpStatusCode.OK, (await f.SendAsync(HttpMethod.Put, update, "originals.hold", changed)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await f.SendAsync(HttpMethod.Put, update, "originals.hold", Image())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await f.SendAsync(HttpMethod.Get, $"{job}/{id}?revision=1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await f.SendAsync(HttpMethod.Delete, job + "/" + id, "originals.hold")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.SendAsync(HttpMethod.Get, job + "/" + id, "originals.hold")).StatusCode);
        Assert.Equal(Png.Append((byte)1).ToArray(), await f.Client.GetByteArrayAsync(chat + "/" + id));
        Assert.Equal(1L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold"));
        Assert.Equal(0L, await f.ScalarAsync<long>("SELECT count(*) FROM image_upload_record"));
        Assert.Equal(0L, await f.ScalarAsync<long>("SELECT count(*) FROM image_fingerprint"));
    }
}
