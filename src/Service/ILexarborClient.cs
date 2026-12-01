namespace Ruoyu.Study.Student.Service;

public interface ILexarborClient
{
    Task<IReadOnlyList<LexarborBook>> GetBooksAsync(bool forUnitPractice = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LexarborUnit>> GetUnitsAsync(string bookId, CancellationToken cancellationToken = default);
}
