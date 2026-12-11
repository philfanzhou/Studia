using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Mvc;
using static Ruoyu.Study.Student.Service.VocabularyCatalogErrorCodes;

namespace Ruoyu.Study.Student.Service;

public static class LexarborCatalogEndpoints
{
    public static void MapLexarborCatalog(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/vocabulary");
        group.MapGet("/catalog/books", (ILexarborClient catalog, CancellationToken ct) =>
            GetCatalogBooksAsync(catalog, false, ct));
        group.MapGet("/catalog/books/unit-practice", (ILexarborClient catalog, CancellationToken ct) =>
            GetCatalogBooksAsync(catalog, true, ct));
        group.MapGet("/catalog/books/{bookId}/units", GetCatalogBookUnits);
        group.MapGet("/notebook/search", Search);
    }

    private static async Task<IResult> Search(string? keyword, [FromServices] LexarborIntegrationClient client,
        CancellationToken ct)
    {
        var text = keyword?.Trim();
        if (text is null || text.Length is 0 or > 100)
            return Error(400, VocabularyCatalogErrorTexts.NotebookInvalidCode, VocabularyCatalogErrorTexts.NotebookInvalidText);
        try
        {
            var items = await client.SearchAsync(text, ct);
            return Results.Ok(new { success = true, data = new { items } });
        }
        catch (LexarborCatalogException error) { return CatalogError(error); }
    }

    private static async Task<IResult> GetCatalogBooksAsync(ILexarborClient lexarbor, bool forUnitPractice, CancellationToken cancellationToken)
    {
        try
        {
            var books = await lexarbor.GetBooksAsync(forUnitPractice, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { success = true, data = new { books } });
        }
        catch (LexarborCatalogException error)
        {
            return CatalogError(error);
        }
    }

    private static async Task<IResult> GetCatalogBookUnits(
        string bookId,
        ILexarborClient lexarbor,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(bookId))
        {
            return Error(400, "VOCAB_BOOK_ID_REQUIRED", "Book id is required.");
        }

        try
        {
            var units = await lexarbor.GetUnitsAsync(bookId.Trim(), cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { success = true, data = new { units } });
        }
        catch (LexarborCatalogException error)
        {
            return CatalogError(error);
        }
    }

    private static IResult CatalogError(LexarborCatalogException error) =>
        Error(error.ErrorCode switch { BookNotFound => 404, BookDisabled => 422, VocabularyCatalogErrorTexts.NotebookInvalidCode => 400, _ => 503 },
            error.ErrorCode, error.Message);

    private static IResult Error(int status, string code, string message) =>
        Results.Json(new { success = false, code, message }, statusCode: status);
}
