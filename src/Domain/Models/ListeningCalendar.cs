namespace Ruoyu.Study.Student.Domain.Models;

public sealed record ListeningCalendar(Guid StudentId, DateOnly Today, DateOnly TrackingFrom, string Month, long GoalMs, IReadOnlyList<ListeningCalendar.Day> Days)
{
    /// <summary>A day is checked in once its effective listening is strictly greater than this many milliseconds.</summary>
    public const long CheckInGoalMs = 600_000;
    public sealed record Day(DateOnly Date, long? ListenedMs, bool Completed, string State);
    public sealed record Entry(Guid Id, DateTimeOffset StartedAt, string DocumentTitle, string ScopePath, string NodePath, string FileName, long ListenedMs);
    public sealed record Details(Guid StudentId, DateOnly Today, DateOnly TrackingFrom, DateOnly Date, long GoalMs, long? ListenedMs,
        bool Completed, int Page, int PageSize, long TotalCount, IReadOnlyList<Entry> Items);
    public sealed record Pass(Guid Id, Guid StudentId, Guid VisitId, Guid DocumentId, Guid ScopeNodeId, Guid NodeId, Guid AudioId,
        long? DurationMs, long ListenedMs, long CoveredMs, bool Completed, DateTimeOffset StartedAt, Guid? LegacySessionId = null);
}
