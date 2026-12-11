namespace Ruoyu.Study.Student.Service;

/// <summary>Shared rules for the listening report contracts.</summary>
internal static class ListeningReportValidation
{
    /// <summary>One day of listening time in milliseconds; the ceiling for every reported time quantity.</summary>
    internal const long MaxDayMs = 86_400_000;

    /// <summary>Returns whether every identifier of a listening report is set.</summary>
    internal static bool HasAllIds(Guid visitId, Guid documentId, Guid scopeNodeId, Guid nodeId, Guid audioId) =>
        new[] { visitId, documentId, scopeNodeId, nodeId, audioId }.All(id => id != Guid.Empty);
}
