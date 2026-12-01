using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// Records how long a student actually listened to each textbook recording (ADR-0022). The first report checks
/// the content against Doctheca and snapshots its names; later reports only move the cumulative progress forward.
/// </summary>
public sealed class TextbookListeningService(ITextbookListeningRepository repository, DocthecaClient doctheca, TimeProvider clock)
{
    /// <summary>A first report may already carry this much listening; later time must fit real elapsed time.</summary>
    internal const long InitialAllowanceMs = 15_000;
    internal const long ToleranceMs = 5_000;

    public async Task ReportAsync(Guid studentId, Guid sessionId, TextbookListeningReport report, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        var progress = new TextbookListeningProgress(report.ListenedMs, report.MaxPositionMs, report.DurationMs, report.Completed);
        var existing = await repository.FindAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            var snapshot = await doctheca.GetListeningSnapshotAsync(report.DocumentId, report.ScopeNodeId, report.NodeId, report.AudioId,
                cancellationToken).ConfigureAwait(false);
            var listened = Math.Min(report.ListenedMs, InitialAllowanceMs);
            var created = new TextbookListeningSession(sessionId, report.VisitId, studentId, report.DocumentId, report.ScopeNodeId, report.NodeId,
                report.AudioId, snapshot, progress with { ListenedMs = listened }, now - TimeSpan.FromMilliseconds(listened), now);
            switch (await repository.TryAddAsync(created, cancellationToken).ConfigureAwait(false))
            {
                case TextbookListeningInsertResult.Inserted: return;
                case TextbookListeningInsertResult.StudentMissing: throw new TextbookAudioException(404);
            }
            existing = await repository.FindAsync(sessionId, cancellationToken).ConfigureAwait(false) ?? throw new TextbookAudioException(503);
        }
        // A session ID belongs to exactly one student, visit and recording.
        if (existing.StudentId != studentId || existing.VisitId != report.VisitId || existing.DocumentId != report.DocumentId
            || existing.ScopeNodeId != report.ScopeNodeId || existing.NodeId != report.NodeId || existing.AudioId != report.AudioId)
            throw new TextbookAudioException(409);
        if (!await repository.UpdateProgressAsync(sessionId, progress, now, ToleranceMs, cancellationToken).ConfigureAwait(false))
            throw new TextbookAudioException(503);
    }
}
