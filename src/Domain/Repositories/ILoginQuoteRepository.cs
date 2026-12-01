using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Repositories;

public interface ILoginQuoteRepository
{
    Task<IReadOnlyList<LoginQuote>> ListAsync(CancellationToken ct);

    /// <summary>One enabled line picked at random, or null when none is enabled.</summary>
    Task<string?> RandomEnabledAsync(CancellationToken ct);

    /// <summary>Adds lines that are not in the pool yet (exact text); returns the ones added.</summary>
    Task<IReadOnlyList<LoginQuote>> AddAsync(IReadOnlyList<string> texts, string source, DateTimeOffset now, CancellationToken ct);

    Task<bool> SetEnabledAsync(Guid id, bool enabled, CancellationToken ct);

    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}
