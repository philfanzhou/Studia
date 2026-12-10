namespace Ruoyu.Study.Student.Service;

/// <summary>Shared normalization of the page and page-size query parameters of the paged list endpoints.</summary>
internal static class PageQuery
{
    private const int MinPage = 1;
    private const int DefaultPageSize = 20;
    private const int MinPageSize = 1;
    private const int MaxPageSize = 100;

    /// <summary>Normalizes the requested page number, falling back to the first page.</summary>
    internal static int NormalizePage(int? page) => Math.Max(page ?? MinPage, MinPage);

    /// <summary>Normalizes the requested page size, falling back to 20 and clamping it to 1-100.</summary>
    internal static int NormalizePageSize(int? pageSize) =>
        Math.Clamp(pageSize is > 0 ? pageSize.Value : DefaultPageSize, MinPageSize, MaxPageSize);
}
