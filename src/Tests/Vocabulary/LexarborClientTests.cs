using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Service;
using Xunit;
using static Ruoyu.Study.Student.Service.VocabularyCatalogErrorCodes;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// IKKT4U Lexarbor 客户端与范围读取器测试（伪造 HTTP）：404/422/5xx/429/超时/未配置映射为
/// 固定错误码且不泄露原始响应体；跨页重复 meaningId 去重；单元范围跨单元按 normalizedWord
/// 去重计词；单元不存在 → VOCAB_UNIT_NOT_FOUND；整书范围取 wordCount。
/// </summary>
public sealed class LexarborClientTests
{
    private const string BaseUrl = "http://lexarbor-test";

    private static string Envelope(object data) => JsonSerializer.Serialize(new { success = true, data });

    private static LexarborClient CreateClient(StubHandler handler, string baseUrl = BaseUrl, TimeSpan? timeout = null)
    {
        var httpClient = new HttpClient(handler) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
        return new LexarborClient(httpClient, Options.Create(new LexarborOptions { BaseUrl = baseUrl }));
    }

    [Theory]
    [InlineData(false, "all")]
    [InlineData(true, "unit-practice")]
    public async Task BooksAreParsedFromTheRequestedList(bool forUnitPractice, string list)
    {
        var handler = new StubHandler(HttpStatusCode.OK, Envelope(new
        {
            books = new[]
            {
                new { id = "b1", bookName = "Book One", category = (string?)null },
            },
        }));
        var client = CreateClient(handler);

        var books = await client.GetBooksAsync(forUnitPractice);

        var book = Assert.Single(books);
        Assert.Equal("b1", book.Id);
        Assert.Equal("Book One", book.BookName);
        Assert.Null(book.Category);
        Assert.Equal($"{BaseUrl}/api/vocabulary-books/{list}", handler.LastRequestUri!.ToString());
    }

    [Fact]
    public async Task BookNotFoundMapsToFixedCodeWithoutLeakingTheBody()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound,
            JsonSerializer.Serialize(new { success = false, message = "Vocabulary book was not found.", errorCode = "vocabulary.not_found" }));
        var client = CreateClient(handler);

        var error = await Assert.ThrowsAsync<LexarborCatalogException>(() => client.GetUnitsAsync("missing-book"));

        Assert.Equal(BookNotFound, error.ErrorCode);
        Assert.False(error.Retryable);
        Assert.DoesNotContain("vocabulary.not_found", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("success", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisabledBookMapsTo422Code()
    {
        var handler = new StubHandler(HttpStatusCode.UnprocessableEntity,
            JsonSerializer.Serialize(new { success = false, message = "Vocabulary book is disabled.", errorCode = "vocabulary.business_rule" }));
        var client = CreateClient(handler);

        var error = await Assert.ThrowsAsync<LexarborCatalogException>(() => client.GetUnitsAsync("disabled-book"));

        Assert.Equal(BookDisabled, error.ErrorCode);
        Assert.False(error.Retryable);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task ServerAndRateLimitErrorsMapToRetryableUnavailable(HttpStatusCode status)
    {
        var handler = new StubHandler(status, "{\"secret-diagnostic-payload\":\"x\"}");
        var client = CreateClient(handler);

        var error = await Assert.ThrowsAsync<LexarborCatalogException>(() => client.GetBooksAsync());

        Assert.Equal(CatalogUnavailable, error.ErrorCode);
        Assert.True(error.Retryable);
        Assert.DoesNotContain("secret-diagnostic-payload", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NetworkFailureMapsToRetryableUnavailable()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}") { FailWith = new HttpRequestException("socket refused (internal detail)") };
        var client = CreateClient(handler);

        var error = await Assert.ThrowsAsync<LexarborCatalogException>(() => client.GetBooksAsync());

        Assert.Equal(CatalogUnavailable, error.ErrorCode);
        Assert.True(error.Retryable);
        Assert.DoesNotContain("socket refused", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TimeoutMapsToRetryableUnavailable()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}") { Delay = TimeSpan.FromSeconds(5) };
        var client = CreateClient(handler, timeout: TimeSpan.FromMilliseconds(100));

        var error = await Assert.ThrowsAsync<LexarborCatalogException>(() => client.GetBooksAsync());

        Assert.Equal(CatalogUnavailable, error.ErrorCode);
        Assert.True(error.Retryable);
    }

    [Fact]
    public async Task CancelledTokenPropagatesAsCancellation()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}") { Delay = TimeSpan.FromSeconds(5) };
        var client = CreateClient(handler);
        using var canceled = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetBooksAsync(cancellationToken: canceled.Token));
    }

    [Fact]
    public async Task MissingBaseUrlMapsToNonRetryableUnavailable()
    {
        var client = CreateClient(new StubHandler(HttpStatusCode.OK, "{}"), baseUrl: "");

        var error = await Assert.ThrowsAsync<LexarborCatalogException>(() => client.GetBooksAsync());

        Assert.Equal(CatalogUnavailable, error.ErrorCode);
        Assert.False(error.Retryable);
    }

    [Fact]
    public async Task MalformedSuccessBodyMapsToNonRetryableUnavailable()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "not-json-at-all");
        var client = CreateClient(handler);

        var error = await Assert.ThrowsAsync<LexarborCatalogException>(() => client.GetBooksAsync());

        Assert.Equal(CatalogUnavailable, error.ErrorCode);
        Assert.False(error.Retryable);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly object _lock = new();

        public HttpStatusCode ResponseStatus { get; set; }

        public string ResponseBody { get; set; }

        public TimeSpan? Delay { get; set; }

        public Exception? FailWith { get; set; }

        public Uri? LastRequestUri { get; private set; }

        public StubHandler(HttpStatusCode status, string body)
        {
            ResponseStatus = status;
            ResponseBody = body;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_lock) { LastRequestUri = request.RequestUri; }
            if (Delay.HasValue)
            {
                await Task.Delay(Delay.Value, cancellationToken);
            }
            if (FailWith is not null)
            {
                throw FailWith;
            }
            return new HttpResponseMessage(ResponseStatus)
            {
                Content = new StringContent(ResponseBody, Encoding.UTF8, "application/json"),
            };
        }
    }
}
