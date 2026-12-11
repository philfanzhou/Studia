using System.Text.Json.Serialization;
namespace Ruoyu.Study.Student.Service;

/// <summary>One playback pass, measured as played content, independently of speed.</summary>
public sealed record ListeningPassReport(
    [property: JsonRequired] Guid VisitId, [property: JsonRequired] Guid DocumentId,
    [property: JsonRequired] Guid ScopeNodeId, [property: JsonRequired] Guid NodeId, [property: JsonRequired] Guid AudioId,
    [property: JsonRequired] long ListenedMs, [property: JsonRequired] long CoveredMs,
    [property: JsonRequired] long DurationMs, [property: JsonRequired] bool Completed)
{
    public bool IsValid => ListeningReportValidation.HasAllIds(VisitId, DocumentId, ScopeNodeId, NodeId, AudioId)
        && DurationMs is > 0 and <= ListeningReportValidation.MaxDayMs && ListenedMs >= 0 && ListenedMs <= DurationMs && CoveredMs >= 0 && CoveredMs <= ListenedMs;
}
