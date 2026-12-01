using Ruoyu.Study.Student.Domain.Models;
namespace Ruoyu.Study.Student.Domain.Repositories;

public interface IListeningCalendarRepository
{
    Task<ListeningCalendar.Pass?> FindAsync(Guid id, CancellationToken ct);
    Task InsertAsync(ListeningCalendar.Pass pass, TextbookListeningSnapshot snapshot, CancellationToken ct);
    Task UpdateAsync(Guid id, long listenedMs, long coveredMs, bool completed, DateTimeOffset now, CancellationToken ct);
    Task<DateOnly?> TrackingFromAsync(Guid student, CancellationToken ct);
    Task<IReadOnlyDictionary<DateOnly, long>> TotalsAsync(Guid student, DateOnly from, DateOnly to, CancellationToken ct);
    Task<(long Count, long TotalMs, IReadOnlyList<ListeningCalendar.Entry> Items)> DetailsAsync(Guid student, DateOnly date, int page, int size, CancellationToken ct);
}
