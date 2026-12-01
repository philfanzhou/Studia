using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Ruoyu.Study.Common.Ai;

/// <summary>
/// Unified client for OpenAI-compatible chat/completions API.
/// Non-streaming only (CallAsync). The SSE streaming path had no in-repo consumer after DocLibrary
/// moved to Doctheca (ADR-0012) and Mistake moved to Emenda (ADR-0031), so it was removed.
/// Handles Bearer token auth, per-attempt timeout, retry with linear backoff, and 4xx non-429 short-circuit.
///
/// Each instance is bound to a specific AiClientOptions (one client per service configuration).
/// HttpClient is provided by IHttpClientFactory / AddHttpClient&lt;T&gt; for lifecycle management.
/// </summary>
public class OpenAiCompatibleClient
{
    private readonly HttpClient _httpClient;
    private readonly AiClientOptions _options;
    private readonly ILogger _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Exposes the underlying HttpClient for callers that need to hit other endpoints
    /// on the same OpenAI-compatible API (e.g. GET /models/{id} for metadata queries).
    /// BaseAddress and Authorization are already configured by the constructor.
    /// </summary>
    public HttpClient HttpClient => _httpClient;

    /// <summary>
    /// HttpClient.Timeout is set to options.TimeoutSeconds as the hard timeout of a call.
    /// </summary>
    public OpenAiCompatibleClient(HttpClient httpClient, AiClientOptions options, ILogger logger)
    {
        _httpClient = httpClient;
        _options = options;
        _logger = logger;

        // Configure HttpClient - BaseUrl must end with / for relative path resolution
        var baseUrl = options.BaseUrl.TrimEnd('/');
        httpClient.BaseAddress = new Uri(baseUrl + "/");

        httpClient.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);

        if (!string.IsNullOrEmpty(options.ApiKey))
        {
            httpClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", options.ApiKey);
        }
    }

    /// <summary>
    /// Non-streaming call: returns the full response body as a string.
    /// Used for short-response scenarios (e.g. VL image analysis).
    /// </summary>
    public async Task<string> CallAsync(object requestBody, CancellationToken cancellationToken)
    {
        Exception? lastException = null;

        for (var attempt = 0; attempt <= _options.MaxRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (attempt > 0)
            {
                _logger.LogInformation("Retrying API call, attempt {Attempt}/{MaxRetries}", attempt, _options.MaxRetries);
                await Task.Delay(_options.RetryDelayMs * attempt, cancellationToken);
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

            try
            {
                using var requestMessage = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
                {
                    Content = JsonContent.Create(requestBody, options: JsonOptions),
                };
                using var response = await _httpClient.SendAsync(requestMessage, attemptCts.Token);

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync(cancellationToken);
                    _logger.LogInformation("API call completed in {ElapsedMs}ms, response length={Length}",
                        sw.ElapsedMilliseconds, content.Length);
                    return content;
                }

                var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("API call returned status {StatusCode}: {Error}", response.StatusCode, errorContent);

                // 4xx (non-429) = client error, retry won't help
                if ((int)response.StatusCode >= 400 && (int)response.StatusCode < 500
                    && response.StatusCode != System.Net.HttpStatusCode.TooManyRequests)
                {
                    throw new InvalidOperationException($"API client error ({response.StatusCode}): {errorContent}");
                }

                lastException = new InvalidOperationException($"API returned {response.StatusCode}: {errorContent}");
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "API HTTP request failed, attempt {Attempt}", attempt + 1);
                lastException = ex;
            }
            catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
            {
                _logger.LogWarning("API request timed out, attempt {Attempt}", attempt + 1);
                lastException = ex;
            }
        }

        throw lastException ?? new InvalidOperationException("API call failed after retries");
    }

}
