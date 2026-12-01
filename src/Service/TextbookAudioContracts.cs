using System.Text.Json.Serialization;

namespace Ruoyu.Study.Student.Service;

// Exact textbook recording response shapes. IDs are lowercase hyphenated GUIDs.

public sealed record TextbookDocument(string Id, string Title, string? Subject, string? Grade, int AudioCount);

public sealed record TextbookDocumentList(IReadOnlyList<TextbookDocument> Items);

public sealed record TextbookNode(string Id, string LevelName, string Name, string Path, int AudioCount,
    IReadOnlyList<TextbookNode> Children);

public sealed record TextbookStructure(string DocumentId, IReadOnlyList<TextbookNode> Nodes);

public sealed record TextbookAudioItem(string Id, string FileName, string ContentType, long SizeBytes);

public sealed record TextbookNodeAudio(string NodeId, IReadOnlyList<TextbookAudioItem> Items);

public sealed record TextbookPlayback(string AudioId, string Url,
    [property: JsonConverter(typeof(AudioExpiryConverter))] DateTimeOffset ExpiresAt);
