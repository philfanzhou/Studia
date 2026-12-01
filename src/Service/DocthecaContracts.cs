using System.Text.Json.Serialization;

namespace Ruoyu.Study.Student.Service;

// Strict projections of the Doctheca internal API v1. Unknown upstream fields are intentionally discarded.

internal sealed record DocthecaEnvelope<T>(bool Success, T? Data);

internal sealed record DocthecaError(string? ErrorCode);

internal sealed record DocthecaDocumentPage(
    [property: JsonRequired] List<DocthecaDocument?>? Items,
    [property: JsonRequired] string? NextPageToken);

internal sealed record DocthecaDocument(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] string? Title,
    [property: JsonRequired] string? Subject,
    [property: JsonRequired] string? Grade,
    [property: JsonRequired] int AudioCount);

internal sealed record DocthecaStructure(
    [property: JsonRequired] Guid DocumentFileId,
    [property: JsonRequired] List<DocthecaNode?>? Nodes);

internal sealed record DocthecaNode(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] string? LevelName,
    [property: JsonRequired] string? Name,
    [property: JsonRequired] string? Path,
    [property: JsonRequired] int AudioCount,
    [property: JsonRequired] List<DocthecaNode?>? Children);

internal sealed record DocthecaNodeAudio(
    Guid? DocumentFileId,
    [property: JsonRequired] Guid NodeId,
    [property: JsonRequired] List<DocthecaAudio?>? Items);

internal sealed record DocthecaAudio(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] string? FileName,
    [property: JsonRequired] string? ContentType,
    [property: JsonRequired] long SizeBytes,
    [property: JsonRequired] DocthecaPlayback? Playback);

internal sealed record DocthecaPlayback(
    [property: JsonRequired] string? Url,
    [property: JsonRequired, JsonConverter(typeof(AudioExpiryConverter))] DateTimeOffset ExpiresAt);
