using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Student.Service;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class TextbookAudioHttpTests
{
    private const string Student = "11111111-1111-1111-1111-111111111111";
    private const string Document = "22222222-2222-2222-2222-222222222222";
    private const string Node = "33333333-3333-3333-3333-333333333333";
    private const string Audio = "44444444-4444-4444-4444-444444444444";
    private const string Token = "private-capability_TOKEN0123";
    private const string Documents = "/api/textbook-audio/documents";
    private const string Structure = "/api/textbook-audio/documents/" + Document + "/structure";
    private const string NodeAudio = "/api/textbook-audio/nodes/" + Node + "/audio";
    private const string Playback = NodeAudio + "/" + Audio + "/playback";
    private const string Content = NodeAudio + "/" + Audio + "/content";
    private static string Query(string path) => path + "?studentId=" + Student;

    private static string DocumentJson(string id, string title, int audioCount) =>
        $"{{\"id\":\"{id}\",\"title\":\"{title}\",\"subject\":\"English\",\"grade\":null,\"structureDefinitionId\":null,\"structureDefinitionName\":null,\"audioCount\":{audioCount}}}";
    private static string NodeJson(string id, int audioCount, string children = "") =>
        $"{{\"id\":\"{id}\",\"levelId\":\"55555555-5555-5555-5555-555555555555\",\"levelName\":\"Unit\",\"name\":\"N {id[..4]}\",\"path\":\"P {id[..4]}\",\"startSequence\":1,\"endSequence\":2,\"startPageNumber\":1,\"endPageNumber\":1,\"audioCount\":{audioCount},\"children\":[{children}]}}";
    private static string AudioJson(string link = "/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=" + Token) =>
        $"{{\"documentFileId\":\"{Document}\",\"parseId\":\"66666666-6666-6666-6666-666666666666\",\"nodeId\":\"{Node}\",\"items\":[{{\"id\":\"{Audio}\",\"fileName\":\"Unit1SectionA.mp3\",\"contentType\":\"audio/mpeg\",\"sizeBytes\":1024,\"playback\":{{\"url\":\"{link}\",\"expiresAt\":\"2026-10-23T10:05:00+00:00\",\"expiresInSeconds\":300}}}}]}}";

    [Fact]
    public async Task DocumentsAggregateAudioPagesSortedByTitleWithoutCredentialsAsync()
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = request => request.RequestUri!.Query.Contains("pageToken=")
            ? Json("{\"items\":[" + DocumentJson("99999999-9999-9999-9999-999999999999", "A textbook", 2) + "," + DocumentJson("88888888-8888-8888-8888-888888888888", "Dropped", 0) + "],\"nextPageToken\":null}")
            : Json("{\"items\":[" + DocumentJson(Document, "B textbook", 5) + "],\"nextPageToken\":\"next+/=\"}");
        using var response = await f.Client.GetAsync(Query(Documents) + "&ignored=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPrivateHeaders(response);
        var items = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["data"]!["items"]!.AsArray();
        Assert.Equal(new[] { "A textbook", "B textbook" }, items.Select(x => x!["title"]!.GetValue<string>()));
        Assert.Equal(new[] { "id", "title", "subject", "grade", "audioCount" }, items[0]!.AsObject().Select(x => x.Key));
        Assert.Equal(new[] { "/internal/v1/documents?hasAudio=true&pageSize=100", "/internal/v1/documents?hasAudio=true&pageSize=100&pageToken=next%2B%2F%3D" }, f.Upstream.Paths);
        Assert.False(f.Upstream.HasCredentials);
    }

    [Fact]
    public async Task DocumentPagingIsBoundedAsync()
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ => Json("{\"items\":[],\"nextPageToken\":\"again\"}");
        using var response = await f.Client.GetAsync(Query(Documents));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(DocthecaClient.MaxDocumentPages, f.Upstream.Paths.Count);
    }

    [Fact]
    public async Task StructureKeepsOnlyAudioBranchesWithWhitelistedFieldsAsync()
    {
        await using var f = await Fixture.CreateAsync();
        const string Empty = "77777777-7777-7777-7777-777777777777", Section = "88888888-8888-8888-8888-888888888888";
        f.Upstream.Body = $"{{\"documentFileId\":\"{Document}\",\"parseId\":\"66666666-6666-6666-6666-666666666666\",\"nodes\":[{NodeJson(Node, 0, NodeJson(Section, 2) + "," + NodeJson(Empty, 0))},{NodeJson(Empty, 0)}]}}";
        using var response = await f.Client.GetAsync(Query(Structure));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["data"]!;
        Assert.Equal(new[] { "documentId", "nodes" }, data.AsObject().Select(x => x.Key));
        var unit = data["nodes"]!.AsArray().Single()!;
        Assert.Equal(new[] { "id", "levelName", "name", "path", "audioCount", "children" }, unit.AsObject().Select(x => x.Key));
        Assert.Equal(Section, unit["children"]!.AsArray().Single()!["id"]!.GetValue<string>());
        Assert.Equal("/internal/v1/documents/" + Document + "/structure", f.Upstream.Paths.Single());
    }

    [Fact]
    public async Task StructureSupportsFiftyNestedLevelsAsync()
    {
        await using var f = await Fixture.CreateAsync();
        var node = NodeJson(Guid.NewGuid().ToString("D"), 1);
        for (var level = 1; level < 50; level++) node = NodeJson(Guid.NewGuid().ToString("D"), 0, node);
        f.Upstream.Body = $"{{\"documentFileId\":\"{Document}\",\"nodes\":[{node}]}}";
        using var response = await f.Client.GetAsync(Query(Structure));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task NodeAudioOmitsPlaybackAndPlaybackRewritesTheCapabilityAsync()
    {
        await using var f = await Fixture.CreateAsync(); f.Upstream.Body = AudioJson();
        using var list = await f.Client.GetAsync(Query(NodeAudio));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var data = JsonNode.Parse(await list.Content.ReadAsStringAsync())!["data"]!;
        Assert.Equal(new[] { "nodeId", "items" }, data.AsObject().Select(x => x.Key));
        Assert.Equal(new[] { "id", "fileName", "contentType", "sizeBytes" }, data["items"]![0]!.AsObject().Select(x => x.Key));
        Assert.DoesNotContain(Token, data.ToJsonString());
        using var play = await f.Client.GetAsync(Query(Playback));
        Assert.Equal(HttpStatusCode.OK, play.StatusCode);
        var link = JsonNode.Parse(await play.Content.ReadAsStringAsync())!["data"]!;
        Assert.Equal(new[] { "audioId", "url", "expiresAt" }, link.AsObject().Select(x => x.Key));
        Assert.Equal(Content + "?token=" + Token, link["url"]!.GetValue<string>());
        Assert.Equal(DateTimeOffset.Parse("2026-10-23T10:05:00Z"), DateTimeOffset.Parse(link["expiresAt"]!.GetValue<string>()));
        Assert.All(f.Upstream.Paths, path => Assert.Equal("/internal/v1/structure-nodes/" + Node + "/audio", path));
        Assert.DoesNotContain(f.Logs.Messages, message => message.Contains(Token));
    }

    [Fact]
    public async Task PlaybackForAudioOutsideTheNodeIsNotFoundAsync()
    {
        await using var f = await Fixture.CreateAsync(); f.Upstream.Body = AudioJson();
        using var response = await f.Client.GetAsync(Query(NodeAudio + "/99999999-9999-9999-9999-999999999999/playback"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("TEXTBOOK_AUDIO_NOT_FOUND", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/doctheca/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=" + Token, true)]
    [InlineData("/internal/v1/structure-nodes/" + Node + "/audio/99999999-9999-9999-9999-999999999999/content?token=" + Token, false)]
    [InlineData("/internal/v1/structure-nodes/99999999-9999-9999-9999-999999999999/audio/" + Audio + "/content?token=" + Token, false)]
    [InlineData("http://doctheca/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=" + Token, false)]
    [InlineData("//evil/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=" + Token, false)]
    [InlineData("/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=" + Token + "&extra=1", false)]
    [InlineData("/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=", false)]
    [InlineData("/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content", false)]
    public async Task OnlyTheDocumentedPlaybackLinkFormIsAcceptedAsync(string link, bool accepted)
    {
        await using var f = await Fixture.CreateAsync(); f.Upstream.Body = AudioJson(link);
        using var response = await f.Client.GetAsync(Query(Playback));
        Assert.Equal(accepted ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable, response.StatusCode);
        if (!accepted) Assert.DoesNotContain(Token, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?studentId=not-a-guid")]
    [InlineData("?studentId=00000000-0000-0000-0000-000000000000")]
    [InlineData("?studentId=" + Student + "&studentId=" + Student)]
    [InlineData("?studentId=" + Student + "&StudentId=" + Student)]
    public async Task StudentIdMustBeOneNonemptyGuidAsync(string query)
    {
        await using var f = await Fixture.CreateAsync();
        foreach (var path in new[] { Documents, Structure, NodeAudio, Playback })
        {
            using var response = await f.Client.GetAsync(path + query);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("TEXTBOOK_AUDIO_INVALID_REQUEST", await response.Content.ReadAsStringAsync());
            AssertPrivateHeaders(response);
        }
        Assert.Empty(f.Upstream.Paths);
    }

    [Theory]
    [InlineData("/api/textbook-audio/documents/not-a-guid/structure")]
    [InlineData("/api/textbook-audio/documents/00000000-0000-0000-0000-000000000000/structure")]
    [InlineData("/api/textbook-audio/documents/22222222222222222222222222222222/structure")]
    [InlineData("/api/textbook-audio/nodes/%20/audio")]
    [InlineData("/api/textbook-audio/nodes/" + Node + "/audio/not-a-guid/playback")]
    public async Task IdentifiersMustBeCanonicalGuidsAsync(string path)
    {
        await using var f = await Fixture.CreateAsync();
        using var response = await f.Client.GetAsync(Query(path));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(f.Upstream.Paths);
    }

    [Theory]
    [InlineData(404, "DOCTHECA_INTERNAL_NODE_NOT_FOUND", 404, "NOT_FOUND")]
    [InlineData(404, "DOCTHECA_INTERNAL_DOCUMENT_NOT_FOUND", 404, "NOT_FOUND")]
    [InlineData(404, "DOCTHECA_INTERNAL_STRUCTURE_NOT_FOUND", 404, "NOT_FOUND")]
    [InlineData(404, "DOCTHECA_INTERNAL_RESOURCE_NOT_FOUND", 404, "NOT_FOUND")]
    [InlineData(404, "DOCTHECA_INTERNAL_NOT_FOUND", 503, "UNAVAILABLE")]
    [InlineData(404, null, 503, "UNAVAILABLE")]
    [InlineData(400, "DOCTHECA_INTERNAL_INVALID", 503, "UNAVAILABLE")]
    [InlineData(503, "DOCTHECA_INTERNAL_AUDIO_UNAVAILABLE", 503, "UNAVAILABLE")]
    [InlineData(500, null, 503, "UNAVAILABLE")]
    [InlineData(201, null, 503, "UNAVAILABLE")]
    public async Task UpstreamStatusesMapSafelyAsync(int upstream, string? code, int expected, string mapped)
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ => new HttpResponseMessage((HttpStatusCode)upstream) { Content = new StringContent(code is null
            ? "private provider detail" : $"{{\"success\":false,\"errorCode\":\"{code}\",\"message\":\"private provider detail\"}}", Encoding.UTF8, "application/json") };
        foreach (var path in new[] { Documents, Structure, NodeAudio, Playback })
        {
            using var response = await f.Client.GetAsync(Query(path));
            Assert.Equal(expected, (int)response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("TEXTBOOK_AUDIO_" + mapped, body); Assert.DoesNotContain("private", body);
        }
    }

    [Theory]
    [InlineData(Documents, "{\"items\":[{\"id\":\"" + Document + "\",\"title\":null,\"subject\":null,\"grade\":null,\"audioCount\":1}],\"nextPageToken\":null}")]
    [InlineData(Documents, "{\"items\":[{\"id\":\"" + Document + "\",\"title\":\"T\",\"subject\":null,\"grade\":null,\"audioCount\":\"1\"}],\"nextPageToken\":null}")]
    [InlineData(Documents, "{\"items\":[{\"id\":\"" + Document + "\",\"title\":\"T\",\"subject\":null,\"audioCount\":1}],\"nextPageToken\":null}")]
    [InlineData(Documents, "{\"items\":[],\"nextPageToken\":\"\"}")]
    [InlineData(Documents, "{\"items\":null,\"nextPageToken\":null}")]
    [InlineData(Structure, "{\"documentFileId\":\"99999999-9999-9999-9999-999999999999\",\"nodes\":[]}")]
    [InlineData(Structure, "{\"documentFileId\":\"" + Document + "\",\"nodes\":[{\"id\":\"" + Node + "\",\"levelName\":\"Unit\",\"name\":\" \",\"path\":\"P\",\"audioCount\":1,\"children\":[]}]}")]
    [InlineData(Structure, "{\"documentFileId\":\"" + Document + "\",\"nodes\":[{\"id\":\"" + Node + "\",\"levelName\":\"Unit\",\"name\":\"N\",\"path\":\"P\",\"audioCount\":-1,\"children\":[]}]}")]
    [InlineData(Structure, "{\"documentFileId\":\"" + Document + "\",\"nodes\":[{\"id\":\"" + Node + "\",\"levelName\":\"Unit\",\"name\":\"N\",\"path\":\"P\",\"audioCount\":1}]}")]
    [InlineData(NodeAudio, "{\"nodeId\":\"99999999-9999-9999-9999-999999999999\",\"items\":[]}")]
    [InlineData(NodeAudio, "{\"nodeId\":\"" + Node + "\",\"items\":[{\"id\":\"" + Audio + "\",\"fileName\":\"a.svg\",\"contentType\":\"image/svg+xml\",\"sizeBytes\":1,\"playback\":{\"url\":\"/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=t\",\"expiresAt\":\"2026-10-23T10:05:00Z\"}}]}")]
    [InlineData(NodeAudio, "{\"nodeId\":\"" + Node + "\",\"items\":[{\"id\":\"" + Audio + "\",\"fileName\":\"a.mp3\",\"contentType\":\"audio/mpeg\",\"sizeBytes\":0,\"playback\":{\"url\":\"/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=t\",\"expiresAt\":\"2026-10-23T10:05:00Z\"}}]}")]
    [InlineData(NodeAudio, "{\"nodeId\":\"" + Node + "\",\"items\":[{\"id\":\"" + Audio + "\",\"fileName\":\"a.mp3\",\"contentType\":\"audio/mpeg\",\"sizeBytes\":1,\"playback\":{\"url\":\"/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=t\",\"expiresAt\":\"2026-10-23T10:05:00\"}}]}")]
    [InlineData(NodeAudio, "private invalid JSON")]
    public async Task MalformedUpstreamDataFailsSafelyAsync(string path, string data)
    {
        await using var f = await Fixture.CreateAsync(); f.Upstream.Body = data;
        using var response = await f.Client.GetAsync(Query(path));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("private", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://doctheca.example")]
    public async Task MissingBaseUrlNeverCallsDocthecaAsync(string baseUrl)
    {
        await using var f = await Fixture.CreateAsync(baseUrl: baseUrl);
        foreach (var path in new[] { Query(Documents), Query(Playback), Content + "?token=" + Token })
        {
            using var response = await f.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        Assert.Empty(f.Upstream.Paths);
    }

    [Fact]
    public async Task ContentRelaysAudioBytesWithoutCredentialsOrLoggedTokensAsync()
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ => Bytes(HttpStatusCode.OK, [1, 2, 3, 4]);
        using var response = await f.Client.GetAsync(Content + "?token=" + Token + "&ignored=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("audio/mpeg", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(4, response.Content.Headers.ContentLength);
        Assert.Equal("bytes", response.Headers.AcceptRanges.Single());
        AssertPrivateHeaders(response);
        Assert.Equal("/internal/v1/structure-nodes/" + Node + "/audio/" + Audio + "/content?token=" + Token, f.Upstream.Paths.Single());
        Assert.Null(f.Upstream.Ranges.Single());
        Assert.False(f.Upstream.HasCredentials);
        Assert.DoesNotContain(f.Logs.Messages, message => message.Contains(Token));
    }

    [Theory]
    [InlineData("bytes=2-", "bytes=2-")]
    [InlineData("bytes=0-1", "bytes=0-1")]
    [InlineData("bytes=-2", "bytes=-2")]
    [InlineData("bytes=0-1,2-3", null)]
    [InlineData("items=0-1", null)]
    [InlineData("bytes=-", null)]
    public async Task OnlyASingleByteRangeIsForwardedAsync(string range, string? forwarded)
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ =>
        {
            var partial = Bytes(HttpStatusCode.PartialContent, [3, 4]);
            partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 3, 4);
            return partial;
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, Content + "?token=" + Token);
        request.Headers.TryAddWithoutValidation("Range", range);
        using var response = await f.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal("bytes 2-3/4", response.Content.Headers.ContentRange!.ToString());
        Assert.Equal(new byte[] { 3, 4 }, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(forwarded, f.Upstream.Ranges.Single());
    }

    [Fact]
    public async Task UnsatisfiableRangeIsRelayedWithoutBodyAsync()
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ =>
        {
            var refused = new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable) { Content = new ByteArrayContent([]) };
            refused.Content.Headers.ContentRange = new ContentRangeHeaderValue(4);
            return refused;
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, Content + "?token=" + Token);
        request.Headers.TryAddWithoutValidation("Range", "bytes=9-");
        using var response = await f.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, response.StatusCode);
        Assert.Equal("bytes */4", response.Content.Headers.ContentRange!.ToString());
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData(404, "{\"success\":false,\"errorCode\":\"DOCTHECA_INTERNAL_AUDIO_NOT_FOUND\"}", 404)]
    [InlineData(404, "{\"success\":false,\"errorCode\":\"DOCTHECA_INTERNAL_NOT_FOUND\"}", 503)]
    [InlineData(503, "{\"success\":false,\"errorCode\":\"DOCTHECA_INTERNAL_AUDIO_UNAVAILABLE\"}", 503)]
    [InlineData(400, "{\"success\":false,\"errorCode\":\"DOCTHECA_INTERNAL_INVALID\"}", 503)]
    [InlineData(302, "", 503)]
    public async Task ContentFailuresBeforeBytesAreSafeJsonAsync(int upstream, string body, int expected)
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ => new HttpResponseMessage((HttpStatusCode)upstream) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var response = await f.Client.GetAsync(Content + "?token=" + Token);
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.StartsWith("application/json", response.Content.Headers.ContentType!.MediaType);
        AssertPrivateHeaders(response);
    }

    [Fact]
    public async Task NonAudioContentIsNeverRelayedAsync()
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<script>private</script>", Encoding.UTF8, "text/html") };
        using var response = await f.Client.GetAsync(Content + "?token=" + Token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("private", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("", 400)]
    [InlineData("?token=a&token=b", 400)]
    [InlineData("?token=", 404)]
    [InlineData("?token=has%20space", 404)]
    [InlineData("?token=padded%3D", 404)]
    public async Task InvalidTokensNeverReachDocthecaAsync(string query, int expected)
    {
        await using var f = await Fixture.CreateAsync();
        using var response = await f.Client.GetAsync(Content + query);
        Assert.Equal(expected, (int)response.StatusCode);
        using var tooLong = await f.Client.GetAsync(Content + "?token=" + new string('a', 2049));
        Assert.Equal(HttpStatusCode.NotFound, tooLong.StatusCode);
        Assert.Empty(f.Upstream.Paths);
    }

    [Fact]
    public async Task FailureAfterBytesStartAbortsInsteadOfAppendingJsonAsync()
    {
        await using var f = await Fixture.CreateAsync();
        f.Upstream.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new BreakingStream()) { Headers = { ContentType = new MediaTypeHeaderValue("audio/mpeg"), ContentLength = 1000 } }
        };
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var response = await f.Client.GetAsync(Content + "?token=" + Token, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await response.Content.ReadAsByteArrayAsync();
        });
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    public async Task TransportFailuresUseSafe503Async(string failure)
    {
        await using var f = await Fixture.CreateAsync(); f.Upstream.Failure = failure;
        foreach (var path in new[] { Query(Documents), Query(Playback), Content + "?token=" + Token })
        {
            using var response = await f.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.DoesNotContain("private", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task JsonDeadlineCoversTheResponseBodyAsync()
    {
        await using var f = await Fixture.CreateAsync(jsonTimeout: TimeSpan.FromMilliseconds(500)); f.Upstream.Failure = "read";
        using var response = await f.Client.GetAsync(Query(NodeAudio));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await f.Upstream.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CallerDisconnectCancelsDocthecaIoAsync()
    {
        await using var f = await Fixture.CreateAsync(); f.Upstream.Failure = "send"; using var ct = new CancellationTokenSource();
        var task = f.Client.GetAsync(Query(NodeAudio), ct.Token);
        await f.Upstream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); ct.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        await f.Upstream.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static void AssertPrivateHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }

    private static HttpResponseMessage Json(string data) =>
        new(HttpStatusCode.OK) { Content = new StringContent("{\"success\":true,\"data\":" + data + "}", Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Bytes(HttpStatusCode status, byte[] bytes) =>
        new(status) { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("audio/mpeg") } } };

    private sealed class Upstream : HttpMessageHandler
    {
        internal string Body = AudioJson();
        internal Func<HttpRequestMessage, HttpResponseMessage>? Respond;
        internal string? Failure;
        internal List<string> Paths { get; } = [];
        internal List<string?> Ranges { get; } = [];
        internal bool HasCredentials;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Paths)
            {
                Paths.Add(request.RequestUri!.PathAndQuery);
                Ranges.Add(request.Headers.TryGetValues("Range", out var range) ? range.Single() : null);
            }
            HasCredentials |= request.Headers.Any(h => h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                || h.Key.Contains("Secret", StringComparison.OrdinalIgnoreCase) || h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase));
            if (Failure == "network") throw new HttpRequestException("private");
            if (Failure == "timeout") throw new TaskCanceledException("private");
            if (Failure == "send")
            {
                Entered.TrySetResult(); try { await Task.Delay(Timeout.Infinite, ct); }
                catch (OperationCanceledException) { Cancelled.TrySetResult(); throw; }
            }
            if (Failure == "read") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new WaitingStream(this)) };
            return Respond?.Invoke(request) ?? Json(Body);
        }
    }

    private sealed class WaitingStream(Upstream upstream) : Stream
    {
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            upstream.Entered.TrySetResult(); try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { upstream.Cancelled.TrySetResult(); throw; } return 0;
        }
        public override void Flush() => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class BreakingStream : Stream
    {
        private int _reads;
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_reads++ > 0) throw new IOException("private");
            buffer.Span[..10].Fill(7);
            return ValueTask.FromResult(10);
        }
        public override void Flush() => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CaptureLogs : ILoggerProvider, ILogger
    {
        internal System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, error) + error);
        public void Dispose() { }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private WebApplication _app = null!;
        internal Upstream Upstream { get; } = new();
        internal CaptureLogs Logs { get; } = new();
        internal HttpClient Client { get; private set; } = null!;

        internal static async Task<Fixture> CreateAsync(string baseUrl = "http://doctheca.example", TimeSpan? jsonTimeout = null)
        {
            var f = new Fixture();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = Path.GetTempPath() });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Doctheca:BaseUrl"] = baseUrl,
                // Production keeps framework request diagnostics at Warning; every other category is captured.
                ["Logging:LogLevel:Default"] = "Trace",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning"
            });
            builder.Logging.ClearProviders(); builder.Logging.AddProvider(f.Logs);
            builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
            builder.Services.AddTextbookAudio(builder.Configuration);
            builder.Services.AddHttpClient(DocthecaClient.JsonClient).ConfigurePrimaryHttpMessageHandler(() => f.Upstream)
                .ConfigureHttpClient(client => client.Timeout = jsonTimeout ?? TimeSpan.FromSeconds(5));
            builder.Services.AddHttpClient(DocthecaClient.ContentClient).ConfigurePrimaryHttpMessageHandler(() => f.Upstream);
            f._app = builder.Build(); f._app.UseTextbookAudioNoStore(); f._app.MapTextbookAudioHttpEndpoints(); await f._app.StartAsync();
            f.Client = new HttpClient { BaseAddress = new Uri(f._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            return f;
        }

        public async ValueTask DisposeAsync() { Client.Dispose(); await _app.DisposeAsync(); }
    }
}
