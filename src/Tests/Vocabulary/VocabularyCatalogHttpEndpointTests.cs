using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Service;
using Xunit;
using static Ruoyu.Study.Student.Service.VocabularyCatalogErrorCodes;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// IKKT4U 词库浏览转发端点的 HTTP 层回归用例（自建 Kestrel + 伪造 ILexarborClient）：
/// LexarborCatalogException 必须映射为契约信封（404/422/503 + 固定 code），而不是冒泡成 500；
/// 成功路径返回 {success:true, data:…}。计划端点的同类映射已由 VocabularyPlanServiceTests 覆盖。
/// </summary>
public sealed class VocabularyCatalogHttpEndpointTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task BooksEndpointReturns503EnvelopeWhenCatalogIsUnavailable()
    {
        var catalog = new StubCatalogClient
        {
            BooksError = new LexarborCatalogException(CatalogUnavailable, retryable: true,
                "The vocabulary catalog is temporarily unavailable."),
        };
        await using var fixture = await Fixture.CreateAsync(catalog);

        using var response = await fixture.Client.GetAsync("/api/vocabulary/catalog/books");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var envelope = await ReadEnvelopeAsync(response);
        Assert.False(envelope.Success);
        Assert.Equal(CatalogUnavailable, envelope.Code);
        Assert.Equal("The vocabulary catalog is temporarily unavailable.", envelope.Message);
    }

    [Fact]
    public async Task UnitsEndpointReturns404EnvelopeForUnknownBook()
    {
        var catalog = new StubCatalogClient
        {
            UnitsError = new LexarborCatalogException(BookNotFound, retryable: false,
                "The vocabulary book was not found."),
        };
        await using var fixture = await Fixture.CreateAsync(catalog);

        using var response = await fixture.Client.GetAsync("/api/vocabulary/catalog/books/missing-book/units");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var envelope = await ReadEnvelopeAsync(response);
        Assert.False(envelope.Success);
        Assert.Equal(BookNotFound, envelope.Code);
        Assert.Equal("The vocabulary book was not found.", envelope.Message);
    }

    [Fact]
    public async Task UnitsEndpointReturns422EnvelopeForDisabledBook()
    {
        var catalog = new StubCatalogClient
        {
            UnitsError = new LexarborCatalogException(BookDisabled, retryable: false,
                "The vocabulary book is disabled."),
        };
        await using var fixture = await Fixture.CreateAsync(catalog);

        using var response = await fixture.Client.GetAsync("/api/vocabulary/catalog/books/disabled-book/units");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var envelope = await ReadEnvelopeAsync(response);
        Assert.False(envelope.Success);
        Assert.Equal(BookDisabled, envelope.Code);
        Assert.Equal("The vocabulary book is disabled.", envelope.Message);
    }

    [Fact]
    public async Task UnitsEndpointReturns503EnvelopeWhenCatalogIsUnavailable()
    {
        var catalog = new StubCatalogClient
        {
            UnitsError = new LexarborCatalogException(CatalogUnavailable, retryable: false,
                "The vocabulary catalog is not configured (Lexarbor:BaseUrl is empty)."),
        };
        await using var fixture = await Fixture.CreateAsync(catalog);

        using var response = await fixture.Client.GetAsync("/api/vocabulary/catalog/books/book-1/units");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var envelope = await ReadEnvelopeAsync(response);
        Assert.False(envelope.Success);
        Assert.Equal(CatalogUnavailable, envelope.Code);
        Assert.Equal("The vocabulary catalog is not configured (Lexarbor:BaseUrl is empty).", envelope.Message);
    }

    [Fact]
    public async Task BrowseEndpointsReturnSuccessEnvelopeWhenCatalogAnswers()
    {
        var catalog = new StubCatalogClient
        {
            Books = [new LexarborBook("b1", "Book One", null, null, null, null, null, null, true, null)],
            Units = [new LexarborUnit("u1", 1, "Unit One", 12, 14)],
        };
        await using var fixture = await Fixture.CreateAsync(catalog);

        using var books = await fixture.Client.GetAsync("/api/vocabulary/catalog/books");
        Assert.Equal(HttpStatusCode.OK, books.StatusCode);
        var booksEnvelope = await books.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(booksEnvelope.GetProperty("success").GetBoolean());
        var book = Assert.Single(booksEnvelope.GetProperty("data").GetProperty("books").EnumerateArray());
        Assert.Equal("b1", book.GetProperty("id").GetString());
        Assert.Equal("Book One", book.GetProperty("bookName").GetString());

        using var units = await fixture.Client.GetAsync("/api/vocabulary/catalog/books/%20%20book-1%20%20/units");
        Assert.Equal(HttpStatusCode.OK, units.StatusCode);
        var unitsEnvelope = await units.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(unitsEnvelope.GetProperty("success").GetBoolean());
        var unit = Assert.Single(unitsEnvelope.GetProperty("data").GetProperty("units").EnumerateArray());
        Assert.Equal("u1", unit.GetProperty("id").GetString());
        // bookId 在转发前已 trim，与计划端点口径一致。
        Assert.Equal("book-1", Assert.Single(catalog.RequestedBookIds));
    }

    private static async Task<(bool Success, string? Code, string? Message)> ReadEnvelopeAsync(HttpResponseMessage response)
    {
        var envelope = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        return (
            envelope.GetProperty("success").GetBoolean(),
            envelope.GetProperty("code").GetString(),
            envelope.GetProperty("message").GetString());
    }

    private sealed class StubCatalogClient : ILexarborClient
    {

        public IReadOnlyList<LexarborBook> Books { get; set; } = [];

        public LexarborCatalogException? BooksError { get; set; }

        public IReadOnlyList<LexarborUnit> Units { get; set; } = [];

        public LexarborCatalogException? UnitsError { get; set; }

        public List<string> RequestedBookIds { get; } = [];

        public Task<IReadOnlyList<LexarborBook>> GetBooksAsync(bool forUnitPractice = false, CancellationToken cancellationToken = default) =>
            BooksError is null ? Task.FromResult(Books) : Task.FromException<IReadOnlyList<LexarborBook>>(BooksError);

        public Task<IReadOnlyList<LexarborUnit>> GetUnitsAsync(string bookId, CancellationToken cancellationToken = default)
        {
            RequestedBookIds.Add(bookId);
            return UnitsError is null ? Task.FromResult(Units) : Task.FromException<IReadOnlyList<LexarborUnit>>(UnitsError);
        }

    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private Fixture(WebApplication app, HttpClient client)
        {
            _app = app;
            Client = client;
        }

        public HttpClient Client { get; }

        public static async Task<Fixture> CreateAsync(StubCatalogClient catalog)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Production",
                ContentRootPath = Path.GetTempPath(),
            });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
            builder.Services.AddSingleton<ILexarborClient>(catalog);
            var app = builder.Build();
            app.MapLexarborCatalog();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new Fixture(app, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(5) });
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync();
        }
    }
}
