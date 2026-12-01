namespace Ruoyu.Study.Student.Domain.Models;

/// <summary>Cumulative progress reported by the player; listened time only grows and is bounded by real elapsed time.</summary>
public sealed record TextbookListeningProgress(long ListenedMs, long MaxPositionMs, long? DurationMs, bool Completed);
