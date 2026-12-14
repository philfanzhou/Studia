using System.Globalization;
using Ruoyu.Study.Common.Learning;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
namespace Ruoyu.Study.Student.Service;

public sealed class ListeningCalendarService(IListeningCalendarRepository repository, DocthecaClient doctheca, TimeProvider clock)
{
    private const long Goal = ListeningCalendar.CheckInGoalMs;
    public async Task ReportAsync(Guid student, Guid id, ListeningPassReport report, CancellationToken ct)
    {
        var now = clock.GetUtcNow().ToUniversalTime();
        var pass = await repository.FindAsync(id, ct);
        if (pass is null)
        {
            // Registration fixes the date on the server before any content is admitted.
            if (report.ListenedMs != 0 || report.CoveredMs != 0 || report.Completed) throw new TextbookAudioException(400);
            if (await repository.TrackingFromAsync(student, ct) is null) throw new TextbookAudioException(404);
            var snapshot = await doctheca.GetListeningSnapshotAsync(report.DocumentId, report.ScopeNodeId, report.NodeId, report.AudioId, ct);
            await repository.InsertAsync(new(id, student, report.VisitId, report.DocumentId, report.ScopeNodeId, report.NodeId, report.AudioId, report.DurationMs, 0, 0, false, now), snapshot, ct);
            pass = await repository.FindAsync(id, ct) ?? throw new TextbookAudioException(503);
        }
        if (pass.LegacySessionId is not null || pass.StudentId != student || pass.VisitId != report.VisitId || pass.DocumentId != report.DocumentId || pass.ScopeNodeId != report.ScopeNodeId
           || pass.NodeId != report.NodeId || pass.AudioId != report.AudioId || pass.DurationMs != report.DurationMs) throw new TextbookAudioException(409);
        await repository.UpdateAsync(id, report.ListenedMs, report.CoveredMs, report.Completed, now, ct);
    }
    private async Task<(DateOnly Today, DateOnly Tracking)> LoadContextAsync(Guid student, CancellationToken ct)
    {
        var today = LearningDay.Today(clock);
        var tracking = await repository.TrackingFromAsync(student, ct) ?? throw new TextbookAudioException(404);
        return (today, tracking);
    }
    public async Task<ListeningCalendar> CalendarAsync(Guid student, DateOnly month, CancellationToken ct)
    {
        var (today, tracking) = await LoadContextAsync(student, ct);
        var last = month.AddMonths(1).AddDays(-1); var totals = await repository.TotalsAsync(student, month, last, ct);
        var days = new List<ListeningCalendar.Day>();
        for (var date = month; date <= last; date = date.AddDays(1))
        {
            var ms = totals.GetValueOrDefault(date); var state = date < tracking ? "noData" : date > today ? "future" : ms > Goal ? "checkedIn" : date == today ? "pending" : "missed";
            days.Add(new(date, date < tracking || date > today ? null : ms, ms > Goal, state));
        }
        return new(student, today, tracking, month.ToString("yyyy-MM", CultureInfo.InvariantCulture), Goal, days);
    }
    public async Task<ListeningCalendar.Details> DetailsAsync(Guid student, DateOnly date, int page, int size, CancellationToken ct)
    {
        var (today, tracking) = await LoadContextAsync(student, ct);
        if (date < tracking || date > today) return new(student, today, tracking, date, Goal, null, false, page, size, 0, []);
        var (count, ms, items) = await repository.DetailsAsync(student, date, page, size, ct);
        return new(student, today, tracking, date, Goal, ms, ms > Goal, page, size, count, items);
    }
}
