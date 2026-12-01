using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Repositories;

/// <summary>Listening sessions (ADR-0022). Writes are single statements and need no unit of work.</summary>
public interface ITextbookListeningRepository
{
    Task<TextbookListeningSession?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Inserts the session unless its ID already exists (a concurrent first report won).</summary>
    Task<TextbookListeningInsertResult> TryAddAsync(TextbookListeningSession session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies cumulative progress monotonically. Listened time is capped at the real time elapsed since
    /// the session started plus <paramref name="toleranceMs"/>; returns false when the session is missing.
    /// </summary>
    Task<bool> UpdateProgressAsync(Guid id, TextbookListeningProgress progress, DateTimeOffset now, long toleranceMs,
        CancellationToken cancellationToken = default);
}
