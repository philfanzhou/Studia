using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Ruoyu.Study.Student.Service.VocabularyCatalogErrorCodes;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// Lexarbor catalog client for book and unit browsing.
/// Its dedicated HTTP pipeline attaches the configured catalog API key.
/// 超时 5 秒由 HttpClient 注册处设置。错误映射（状态码语义已在 prepare 阶段与 Lexarbor #239 核对）：
/// 404 → VOCAB_BOOK_NOT_FOUND / VOCAB_UNIT_NOT_FOUND；422 → VOCAB_BOOK_DISABLED；
/// 429/5xx/超时/网络故障 → VOCAB_CATALOG_UNAVAILABLE（可重试）。异常消息为固定英文描述，
/// 不包含 Lexarbor 响应体内容。
/// </summary>
public sealed class LexarborClient : ILexarborClient
{
    private static readonly JsonSerializerOptions ReadJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly LexarborOptions _options;
    private readonly ILogger<LexarborClient>? _logger;

    public LexarborClient(HttpClient httpClient, IOptions<LexarborOptions> options, ILogger<LexarborClient>? logger = null)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>启用词书；补充词书（ADR-0027）不在计划可选书单中。</summary>
    public async Task<IReadOnlyList<LexarborBook>> GetBooksAsync(bool forUnitPractice = false, CancellationToken cancellationToken = default)
    {
        var path = forUnitPractice ? "api/vocabulary-books/unit-practice" : "api/vocabulary-books/all";
        var list = await GetAsync<LexarborBookList>(path, BookNotFound, cancellationToken).ConfigureAwait(false);
        return list.Books.Where(book => !IsSupplementary(book.Id)).ToList();
    }

    public Task<IReadOnlyList<LexarborUnit>> GetUnitsAsync(string bookId, CancellationToken cancellationToken = default)
    {
        RejectSupplementary(bookId);
        return GetListAsync<LexarborUnitList, IReadOnlyList<LexarborUnit>>($"api/vocabulary-books/{EscapeSegment(bookId)}/units", BookNotFound, static list => (IReadOnlyList<LexarborUnit>)list.Units, cancellationToken);
    }

    private async Task<TResult> GetListAsync<TList, TResult>(string relativeUrl, string notFoundError, Func<TList, TResult> select, CancellationToken cancellationToken)
        where TList : class
    {
        var list = await GetAsync<TList>(relativeUrl, notFoundError, cancellationToken).ConfigureAwait(false);
        return select(list);
    }

    private async Task<T> GetAsync<T>(string relativeUrl, string notFoundError, CancellationToken cancellationToken)
    {
        var baseUrl = GetBaseUrl();
        if (baseUrl.Length == 0)
        {
            throw new LexarborCatalogException(CatalogUnavailable, retryable: false,
                "The vocabulary catalog is not configured (Lexarbor:BaseUrl is empty).");
        }

        var requestUri = baseUrl + "/" + relativeUrl;
        HttpResponseMessage response;
        try
        {
            response = await _httpClient.GetAsync(requestUri, cancellationToken).ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient 超时（请求未取消）：可重试的暂时不可用。
            _logger?.LogWarning("Vocabulary catalog request timed out: {Url}", relativeUrl);
            throw new LexarborCatalogException(CatalogUnavailable, retryable: true,
                "The vocabulary catalog did not respond in time.");
        }
        catch (HttpRequestException)
        {
            _logger?.LogWarning("Vocabulary catalog request failed: {Url}", relativeUrl);
            throw new LexarborCatalogException(CatalogUnavailable, retryable: true,
                "The vocabulary catalog is unreachable.");
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            switch (status)
            {
                case 200:
                    T? payload;
                    var envelope = await ReadEnvelopeAsync<T>(response, cancellationToken).ConfigureAwait(false);
                    if (envelope is null || !envelope.Success || envelope.Data is null)
                    {
                        throw new LexarborCatalogException(CatalogUnavailable, retryable: false,
                            "The vocabulary catalog returned an unreadable response.");
                    }
                    payload = envelope.Data;
                    return payload!;

                case 404:
                    throw new LexarborCatalogException(notFoundError, retryable: false,
                        notFoundError == BookNotFound
                            ? VocabularyCatalogErrorTexts.BookNotFoundText
                            : VocabularyCatalogErrorTexts.UnitNotFoundText);

                case 422:
                    throw new LexarborCatalogException(BookDisabled, retryable: false,
                        VocabularyCatalogErrorTexts.BookDisabledText);

                case 429:
                case >= 500:
                    _logger?.LogWarning("Vocabulary catalog answered {Status} for {Url}", status, relativeUrl);
                    throw new LexarborCatalogException(CatalogUnavailable, retryable: true,
                        VocabularyCatalogErrorTexts.CatalogUnavailableText);

                default:
                    _logger?.LogWarning("Vocabulary catalog answered unexpected {Status} for {Url}", status, relativeUrl);
                    throw new LexarborCatalogException(CatalogUnavailable, retryable: false,
                        "The vocabulary catalog answered an unexpected status.");
            }
        }
    }

    private static async Task<LexarborEnvelope<T>?> ReadEnvelopeAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync<LexarborEnvelope<T>>(stream, ReadJsonOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private bool IsSupplementary(string? bookId) =>
        !string.IsNullOrWhiteSpace(_options.SupplementaryBookId)
        && string.Equals(bookId?.Trim(), _options.SupplementaryBookId.Trim(), StringComparison.Ordinal);

    private string GetBaseUrl() => (_options.BaseUrl ?? string.Empty).Trim().TrimEnd('/');

    /// <summary>补充词书不能作为计划范围：按“书不存在”回答，计划创建与修改因此被拒绝。</summary>
    private void RejectSupplementary(string bookId)
    {
        if (IsSupplementary(bookId))
            throw new LexarborCatalogException(BookNotFound, retryable: false, VocabularyCatalogErrorTexts.BookNotFoundText);
    }

    private static string EscapeSegment(string segment) => Uri.EscapeDataString((segment ?? string.Empty).Trim());

    private sealed record LexarborEnvelope<T>(bool Success, T? Data, string? Message);
}
