namespace Ruoyu.Study.Student.Domain.Models;

/// <summary>
/// One recording played during one visit to 听课文 (ADR-0022). Doctheca IDs identify the content;
/// the snapshot keeps the names valid at creation time.
/// </summary>
public sealed record TextbookListeningSession(
    Guid Id,
    Guid VisitId,
    Guid StudentId,
    Guid DocumentId,
    Guid ScopeNodeId,
    Guid NodeId,
    Guid AudioId,
    TextbookListeningSnapshot Snapshot,
    TextbookListeningProgress Progress,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt);
