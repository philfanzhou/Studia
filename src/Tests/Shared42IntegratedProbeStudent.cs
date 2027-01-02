using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
        var student = Guid.Parse(Environment.GetEnvironmentVariable("SHARED42_STUDENT")!).ToString("D");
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
        await f.SqlAsync($"""
            INSERT INTO student_profile VALUES ('{student}','e2e-shared42',7,now(),now());
            INSERT INTO student_user_mapping(student_id,user_id) VALUES ('{student}','account-canary');
            """);
        var config = f.App!.Services.GetRequiredService<IConfiguration>();
        config["SharedOriginals:EnabledStudents:1"] = student;
        config["SharedOriginals:PortalKey"] = key;
        var client = f.Client!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        File.WriteAllText(At("ca.pem"), f.TrustedCaPem);
        File.WriteAllText(At("student-url"), client.BaseAddress!.AbsoluteUri);
        var photos = new[] { "image", "second" }.Select(name => File.ReadAllText(At(name))).ToArray();
        var png = Convert.FromBase64String(photos[0]);
        async Task CheckStorage(int jobHolds)
        {
            Assert.Equal(0L, await f.ScalarAsync<long>("SELECT count(*) FROM image_upload_record"));
            Assert.Equal(2L, await f.ScalarAsync<long>("SELECT count(*) FROM shared_original"));
            Assert.Equal(2L, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold WHERE kind='chat'"));
            Assert.Equal((long)jobHolds, await f.ScalarAsync<long>("SELECT count(*) FROM original_hold WHERE kind='emenda-job'"));
            Assert.Equal(2L, await f.ScalarAsync<long>("SELECT count(*) FROM tutoring_image"));
            var files = Directory.GetFiles(Path.Combine(f.Root, "objects"), "*", SearchOption.AllDirectories);
            Assert.Equal(photos.Order(), files.Select(path => Convert.ToBase64String(File.ReadAllBytes(path))).Order());
            var rows = await f.ScalarAsync<string>("SELECT json_agg(e)::text FROM tutoring_execution e");
            foreach (var marker in photos.Append("data:image/")) Assert.DoesNotContain(marker, rows);
        }
        await Wait("chats-done");
        await CheckStorage(0);
        var ids = File.ReadAllLines(At("chats-done")).Select(Guid.Parse).ToArray();
        Assert.Equal(2, ids.Distinct().Count());
        var root = $"/api/students/{student}";
        string Chat(Guid id) => $"{root}/conversations/{id}/originals";
        var images = new List<string>();
        foreach (var id in ids)
        {
            Assert.Contains(("GET", $"{root}/tutoring/conversations/{id}"), requests);
            images.Add(await f.ScalarAsync<string>($"""
                SELECT i.image_id::text FROM tutoring_image i
                JOIN tutoring_execution e ON e.student_id=i.student_id AND e.id=i.execution_id
                JOIN original_hold h ON h.image_id=i.image_id AND h.kind='chat' AND h.owner_id=e.conversation_id
                WHERE e.student_id='{student}' AND e.conversation_id='{id}' AND e.status='completed'
                    AND e.inputs::jsonb->0->>'image'='image/png'
                """));
        }
        Assert.Equal(2, images.Distinct().Count());
        var image = images[0];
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
        var jobId = Guid.NewGuid();
        var job = $"{root}/emenda-jobs/{jobId}/originals";
        using var bytes = new ByteArrayContent(png);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var duplicate = await f.SendAsync(HttpMethod.Post, job, "originals.hold", bytes);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        await CheckStorage(0);
        using var linked = await client.PutAsync($"{Chat(ids[0])}/{image}/emenda-jobs/{jobId}", null);
        linked.EnsureSuccessStatusCode();
        using var unrelated = await f.SendAsync(HttpMethod.Get, $"{job}/{images[1]}", "originals.hold");
        Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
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
        Assert.Equal(3L, await f.ScalarAsync<long>("SELECT count(*) FROM tutoring_execution WHERE status='completed'"));
        Assert.Equal(3, matchedPosts.Count(p => p == $"{root}/tutoring/chat"));
        File.WriteAllText(At("student-done"), "");
    }
}
