using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class Shared42IntegratedProbeStudent
{
    private sealed class CrossServiceFactAttribute : FactAttribute
    {
        public CrossServiceFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHARED42_DIR")))
                Skip = "Requires the coordinated Portal and AI Tutor probe.";
        }
    }

    [CrossServiceFact]
    public async Task EmendaAndChatsShareOriginalWithoutUploadIntake()
    {
        var dir = Environment.GetEnvironmentVariable("SHARED42_DIR")!;
        var student = Environment.GetEnvironmentVariable("SHARED42_STUDENT")!;
        var key = Environment.GetEnvironmentVariable("SHARED42_PORTAL_KEY")!;
        string At(string name) => Path.Combine(dir, name);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        async Task Wait(string name) { while (!File.Exists(At(name))) { if (File.Exists(At("abort"))) throw new Exception("Peer probe aborted"); await Task.Delay(80, timeout.Token); } }
        await using var f = await StudentPostgresFixture.CreateAsync();
        Assert.Equal(15, await f.ScalarAsync<int>("SELECT current_setting('server_version_num')::integer / 10000"));
        var matchedPosts = new ConcurrentBag<string>();
        var requests = new ConcurrentBag<(string, string)>();
        await f.StartAsync(ctx =>
        {
            requests.Add((ctx.Request.Method, ctx.Request.Path.Value!));
            if (ctx.Request.Method == "POST" && ctx.GetEndpoint() is RouteEndpoint)
                matchedPosts.Add(ctx.Request.Path.Value!);
        });
        var config = f.App!.Services.GetRequiredService<IConfiguration>();
        config["SharedOriginals:EnabledStudents:1"] = student;
        config["SharedOriginals:PortalKey"] = key;
        var client = f.Client!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        File.WriteAllText(At("ca.pem"), f.TrustedCaPem);
        File.WriteAllText(At("student-url"), client.BaseAddress!.AbsoluteUri);
        var png = Convert.FromBase64String(File.ReadAllText(At("image")));
        async Task CheckStorage(int jobHolds) {
            Assert.Equal(0L, await f.ScalarAsync<long>("SELECT count(*) FROM image_upload_record"));
            Assert.Equal(1L, await f.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
            Assert.Equal(2L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold WHERE kind='chat'"));
            Assert.Equal((long)jobHolds, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold WHERE kind='emenda-job'"));
            var file = Assert.Single(Directory.GetFiles(Path.Combine(f.Root, "objects"), "*", SearchOption.AllDirectories));
            Assert.Equal(png, await File.ReadAllBytesAsync(file));
        }
        await Wait("chats-done"); await CheckStorage(0);
        var ids = File.ReadAllLines(At("chats-done")).Select(Guid.Parse).ToArray();
        var image = await f.ScalarAsync<string>("SELECT image_id::text FROM shared_original");
        var root = $"/api/students/{student}";
        string Chat(Guid id) => $"{root}/conversations/{id}/originals";
        foreach (var id in ids) {
            Assert.Single(matchedPosts.Where(x => x == Chat(id)));
            Assert.Contains(("GET", $"{Chat(id)}/{image}"), requests);
        }
        File.WriteAllText(At("image-id"), image);
        File.WriteAllText(At("storage-ready"), "");
        await Wait("model-done"); await CheckStorage(0);
        // A 404 from an append handler looking up an unknown record is not route retirement.
        var staging = new { stagingPaths = new[] { $"uploads/staging/{Guid.NewGuid():N}/upload.jpg" } };
        var uploads = root + "/uploads";
        foreach (var route in new[] { uploads, uploads + "/by-paths", $"{uploads}/{Guid.NewGuid()}/append", $"{Chat(ids[0])}/{image}/submit" }) {
            using var response = route.EndsWith("/submit") ? await client.PostAsync(route, null) : await client.PostAsJsonAsync(route, staging);
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            Assert.DoesNotContain(route, matchedPosts);
        }
        var job = $"{root}/emenda-jobs/{Guid.NewGuid()}/originals";
        using var bytes = new ByteArrayContent(png);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var held = await f.SendAsync(HttpMethod.Post, job, "originals.hold", bytes);
        held.EnsureSuccessStatusCode();
        var descriptor = (await held.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(image, descriptor.GetProperty("imageId").GetString());
        async Task ReadJob() {
            using var response = await f.SendAsync(HttpMethod.Get, $"{job}/{image}", "originals.hold");
            response.EnsureSuccessStatusCode(); Assert.Equal(png, await response.Content.ReadAsByteArrayAsync());
        }
        await ReadJob(); await CheckStorage(1);
        config["SharedOriginals:EnabledStudents:1"] = null;
        File.WriteAllText(At("emenda-ready"), "");
        await Wait("portal-done");
        using var denied = await f.SendAsync(HttpMethod.Get, $"{root}/emenda-jobs/{Guid.NewGuid()}/originals/{image}", "originals.hold");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        await ReadJob(); await CheckStorage(1);
        File.WriteAllText(At("student-done"), "");
    }
}
