using System.Text.Json.Serialization;

namespace Ruoyu.Study.Student.Service;

/// <summary>Cumulative report for one listening session; the student comes from the trusted caller's query.</summary>
public sealed record TextbookListeningReport(
    [property: JsonRequired] Guid VisitId,
    [property: JsonRequired] Guid DocumentId,
    [property: JsonRequired] Guid ScopeNodeId,
    [property: JsonRequired] Guid NodeId,
    [property: JsonRequired] Guid AudioId,
    [property: JsonRequired] long ListenedMs,
    [property: JsonRequired] long MaxPositionMs,
    [property: JsonRequired] long? DurationMs,
    [property: JsonRequired] bool Completed)
{
    private const long Day = 24L * 60 * 60 * 1000;

    public bool IsValid => new[] { VisitId, DocumentId, ScopeNodeId, NodeId, AudioId }.All(id => id != Guid.Empty)
        && ListenedMs is >= 0 and <= Day && MaxPositionMs is >= 0 and <= Day && DurationMs is null or (> 0 and <= Day);
}
