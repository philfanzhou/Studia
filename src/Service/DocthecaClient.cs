using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// Doctheca internal read API client for textbook recordings (ADR-0021). Anonymous trusted-network GETs carry no
/// credentials. Upstream bodies, provider messages, storage details and playback tokens are never logged or echoed.
/// </summary>
public sealed class DocthecaClient(IHttpClientFactory clients, IOptions<DocthecaOptions> options)
{
    internal const string JsonClient = "DocthecaTextbookAudio";
    internal const string ContentClient = "DocthecaTextbookAudioContent";
    internal const int MaxDocumentPages = 20;
    private const int PageSize = 100;
    private const int MaxTokenLength = 2048;

    // A 50-level tree nests two JSON values per level, beyond the default depth of 64.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    { NumberHandling = JsonNumberHandling.Strict, MaxDepth = 256 };

    private static readonly HashSet<string> NotFoundCodes = new(StringComparer.Ordinal)
    {
        "DOCTHECA_INTERNAL_DOCUMENT_NOT_FOUND", "DOCTHECA_INTERNAL_STRUCTURE_NOT_FOUND", "DOCTHECA_INTERNAL_NODE_NOT_FOUND",
        "DOCTHECA_INTERNAL_RESOURCE_NOT_FOUND", "DOCTHECA_INTERNAL_AUDIO_NOT_FOUND"
    };

    private static readonly HashSet<string> AudioTypes = new(StringComparer.OrdinalIgnoreCase)
    { "audio/mpeg", "audio/mp4", "audio/wav", "audio/ogg", "audio/flac" };

    /// <summary>All documents with linked audio, ordered by title then ID.</summary>
    public async Task<TextbookDocumentList> GetDocumentsAsync(CancellationToken cancellationToken = default)
    {
        var documents = new List<TextbookDocument>();
        string? token = null;
        for (var page = 0; page < MaxDocumentPages; page++)
        {
            var path = $"internal/v1/documents?hasAudio=true&pageSize={PageSize}"
                + (token is null ? "" : "&pageToken=" + Uri.EscapeDataString(token));
            var data = await GetAsync<DocthecaDocumentPage>(path, cancellationToken).ConfigureAwait(false);
            if (data.Items is null || data.Items.Count > PageSize) throw Unavailable();
            foreach (var item in data.Items)
            {
                if (item is null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Title) || item.AudioCount < 0)
                    throw Unavailable();
                // A concurrent unlink can leave a filtered document without audio; it is no longer listenable.
                if (item.AudioCount > 0) documents.Add(new(Id(item.Id), item.Title, item.Subject, item.Grade, item.AudioCount));
            }
            if (data.NextPageToken is null)
                return new(documents.OrderBy(d => d.Title, StringComparer.Ordinal).ThenBy(d => d.Id, StringComparer.Ordinal).ToArray());
            if (data.NextPageToken.Length is 0 or > MaxTokenLength) throw Unavailable();
            token = data.NextPageToken;
        }
        throw Unavailable();
    }

    /// <summary>The current tree, keeping only nodes with direct audio and their ancestors.</summary>
    public async Task<TextbookStructure> GetStructureAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        var nodes = await ReadStructureNodesAsync(documentId, cancellationToken).ConfigureAwait(false);
        return new(Id(documentId), Prune(nodes));
    }

    public async Task<TextbookNodeAudio> GetNodeAudioAsync(Guid nodeId, CancellationToken cancellationToken = default)
    {
        var items = await ReadNodeAudioTokensAsync(nodeId, cancellationToken).ConfigureAwait(false);
        return new(Id(nodeId), items.Select(x => new TextbookAudioItem(Id(x.Audio.Id), x.Audio.FileName!, x.Audio.ContentType!,
            x.Audio.SizeBytes)).ToArray());
    }

    /// <summary>A fresh playback link rewritten to the textbook content route; the Doctheca token is the capability.</summary>
    public async Task<TextbookPlayback> GetPlaybackAsync(Guid nodeId, Guid audioId, CancellationToken cancellationToken = default)
    {
        var items = await ReadNodeAudioTokensAsync(nodeId, cancellationToken).ConfigureAwait(false);
        foreach (var (audio, token) in items)
            if (audio.Id == audioId) return new(Id(audioId), ContentPath(nodeId, audioId) + "?token=" + token, audio.Playback!.ExpiresAt);
        throw new TextbookAudioException(404);
    }

    /// <summary>
    /// Confirms that the audio belongs to <paramref name="nodeId"/>, that the node is <paramref name="scopeNodeId"/> or one of
    /// its descendants in the document's current tree, and returns the names to snapshot. Mismatches are 404.
    /// </summary>
    public async Task<TextbookListeningSnapshot> GetListeningSnapshotAsync(Guid documentId, Guid scopeNodeId, Guid nodeId, Guid audioId,
        CancellationToken cancellationToken = default)
    {
        var audio = await ReadNodeAudioAsync(nodeId, cancellationToken).ConfigureAwait(false);
        if (audio.DocumentFileId != documentId) throw new TextbookAudioException(404);
        var fileName = audio.Items!.FirstOrDefault(item => item?.Id == audioId)?.FileName;
        if (string.IsNullOrWhiteSpace(fileName)) throw new TextbookAudioException(404);
        var nodes = await ReadStructureNodesAsync(documentId, cancellationToken).ConfigureAwait(false);
        var chain = Chain(nodes, nodeId) ?? throw new TextbookAudioException(404);
        var scope = chain.FirstOrDefault(node => node.Id == scopeNodeId) ?? throw new TextbookAudioException(404);
        var node = chain[^1];
        if (new[] { scope.Path, node.Path, node.LevelName }.Any(string.IsNullOrWhiteSpace)) throw Unavailable();
        var title = (await GetDocumentsAsync(cancellationToken).ConfigureAwait(false)).Items.FirstOrDefault(item => item.Id == Id(documentId))?.Title
            ?? throw new TextbookAudioException(404);
        return new(title, scope.Path!, node.Path!, node.LevelName!, fileName);
    }

    // Root-to-target path, or null when the target is not in the tree.
    private static List<DocthecaNode>? Chain(List<DocthecaNode?> nodes, Guid target)
    {
        foreach (var node in nodes)
        {
            if (node is null) throw Unavailable();
            if (node.Id == target) return [node];
            if (node.Children is not null && Chain(node.Children, target) is { } below) { below.Insert(0, node); return below; }
        }
        return null;
    }

    /// <summary>
    /// Sends one byte request and hands 200/206/416 responses to <paramref name="relay"/> while the response is open.
    /// Other outcomes throw <see cref="TextbookAudioException"/> before any bytes are relayed.
    /// </summary>
    public async Task RelayContentAsync(Guid nodeId, Guid audioId, string token, string? range,
        Func<HttpResponseMessage, Task> relay, CancellationToken cancellationToken)
    {
        if (!IsToken(token)) throw new TextbookAudioException(404);
        var baseUrl = BaseUrl() ?? throw Unavailable();
        using var client = clients.CreateClient(ContentClient);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            baseUrl + $"internal/v1/structure-nodes/{Id(nodeId)}/audio/{Id(audioId)}/content?token={token}");
        if (range is not null) request.Headers.TryAddWithoutValidation("Range", range);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw Unavailable(); }
        catch (HttpRequestException) { cancellationToken.ThrowIfCancellationRequested(); throw Unavailable(); }
        using (response)
        {
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent or HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                await relay(response).ConfigureAwait(false);
                return;
            }
            if (response.StatusCode == HttpStatusCode.NotFound && await IsNotFoundAsync(response, cancellationToken).ConfigureAwait(false))
                throw new TextbookAudioException(404);
            throw Unavailable();
        }
    }

    public static string ContentPath(Guid nodeId, Guid audioId) => $"/api/textbook-audio/nodes/{Id(nodeId)}/audio/{Id(audioId)}/content";

    /// <summary>Doctheca tokens are canonical unpadded base64url of at most 2048 characters.</summary>
    public static bool IsToken(string? value) => value is { Length: > 0 and <= MaxTokenLength }
        && value.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    public static bool IsAudioType(string? value) => value is not null && AudioTypes.Contains(value);

    private async Task<DocthecaNodeAudio> ReadNodeAudioAsync(Guid nodeId, CancellationToken cancellationToken)
    {
        var audio = await GetAsync<DocthecaNodeAudio>($"internal/v1/structure-nodes/{Id(nodeId)}/audio", cancellationToken)
            .ConfigureAwait(false);
        if (audio.NodeId != nodeId || audio.Items is null) throw Unavailable();
        return audio;
    }

    private async Task<(DocthecaAudio Audio, string Token)[]> ReadNodeAudioTokensAsync(Guid nodeId, CancellationToken cancellationToken)
    {
        var audio = await ReadNodeAudioAsync(nodeId, cancellationToken).ConfigureAwait(false);
        return audio.Items!.Select(item => item is { Playback: not null } && item.Id != Guid.Empty
            && !string.IsNullOrWhiteSpace(item.FileName) && IsAudioType(item.ContentType) && item.SizeBytes > 0
            && Token(item.Playback.Url, nodeId, item.Id) is { } token ? (item, token) : throw Unavailable()).ToArray();
    }

    // Doctheca documents the link as {PathBase}/internal/v1/structure-nodes/{nodeId}/audio/{audioId}/content?token=...
    private static string? Token(string? url, Guid nodeId, Guid audioId)
    {
        if (url is null || !url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal)) return null;
        var query = url.IndexOf('?');
        if (query < 0 || !url[..query].EndsWith($"/internal/v1/structure-nodes/{Id(nodeId)}/audio/{Id(audioId)}/content",
                StringComparison.OrdinalIgnoreCase)) return null;
        var parameters = url[(query + 1)..];
        return parameters.StartsWith("token=", StringComparison.Ordinal) && IsToken(parameters[6..]) ? parameters[6..] : null;
    }

    private async Task<List<DocthecaNode?>> ReadStructureNodesAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var structure = await GetAsync<DocthecaStructure>($"internal/v1/documents/{Id(documentId)}/structure", cancellationToken)
            .ConfigureAwait(false);
        if (structure.DocumentFileId != documentId || structure.Nodes is null) throw Unavailable();
        return structure.Nodes;
    }

    private static TextbookNode[] Prune(List<DocthecaNode?> nodes)
    {
        var kept = new List<TextbookNode>();
        foreach (var node in nodes)
        {
            if (node is null || node.Id == Guid.Empty || string.IsNullOrWhiteSpace(node.LevelName) || string.IsNullOrWhiteSpace(node.Name)
                || string.IsNullOrWhiteSpace(node.Path) || node.AudioCount < 0 || node.Children is null) throw Unavailable();
            var children = Prune(node.Children);
            if (node.AudioCount > 0 || children.Length > 0)
                kept.Add(new(Id(node.Id), node.LevelName, node.Name, node.Path, node.AudioCount, children));
        }
        return kept.ToArray();
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) where T : class
    {
        var baseUrl = BaseUrl() ?? throw Unavailable();
        using var client = clients.CreateClient(JsonClient);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (client.Timeout != Timeout.InfiniteTimeSpan) deadline.CancelAfter(client.Timeout);
        try
        {
            using var response = await client.GetAsync(baseUrl + path, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound && await IsNotFoundAsync(response, deadline.Token).ConfigureAwait(false))
                throw new TextbookAudioException(404);
            if (response.StatusCode != HttpStatusCode.OK) throw Unavailable();
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var envelope = await JsonSerializer.DeserializeAsync<DocthecaEnvelope<T>>(stream, JsonOptions, deadline.Token)
                .ConfigureAwait(false);
            return envelope is { Success: true, Data: not null } ? envelope.Data : throw Unavailable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw Unavailable(); }
        catch (HttpRequestException) { cancellationToken.ThrowIfCancellationRequested(); throw Unavailable(); }
        catch (IOException) { cancellationToken.ThrowIfCancellationRequested(); throw Unavailable(); }
        catch (JsonException) { cancellationToken.ThrowIfCancellationRequested(); throw Unavailable(); }
    }

    // Only a resource-level code is a real 404; a disabled internal API or unknown route is a deployment fault.
    private static async Task<bool> IsNotFoundAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var error = await JsonSerializer.DeserializeAsync<DocthecaError>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            return error?.ErrorCode is { } code && NotFoundCodes.Contains(code);
        }
        catch (JsonException) { return false; }
        catch (IOException) { cancellationToken.ThrowIfCancellationRequested(); return false; }
    }

    private string? BaseUrl()
    {
        var value = (options.Value.BaseUrl ?? string.Empty).Trim().TrimEnd('/');
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? value + "/" : null;
    }

    private static string Id(Guid id) => id.ToString("D");

    private static TextbookAudioException Unavailable() => new(503);
}
