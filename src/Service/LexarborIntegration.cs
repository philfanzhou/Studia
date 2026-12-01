using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// The Lexarbor submission API key enables integration. Older Lexarbor versions can use the legacy
/// opt-in RS256 credentials until the deployment switches to API keys.
/// </summary>
public sealed class LexarborIntegrationOptions
{
    public const string Section = "Lexarbor:Integration";
    public const string Scope = "meaning-submissions";

    public bool Enabled { get; private init; }
    public string BaseUrl { get; private init; } = string.Empty;
    internal string ApiKey { get; private init; } = string.Empty;
    public string Issuer { get; private init; } = "urn:ruoyu:student";
    public string Audience { get; private init; } = "urn:lexarbor:integration";
    public string Subject { get; private init; } = "ruoyu.student";
    public string KeyId { get; private init; } = string.Empty;
    internal RSAParameters PrivateKey { get; private init; }

    public static LexarborIntegrationOptions Read(IConfiguration configuration)
    {
        var section = configuration.GetSection(Section);
        var apiKey = section["ApiKey"] ?? string.Empty;
        var baseUrl = (configuration[$"{LexarborOptions.SectionName}:BaseUrl"] ?? string.Empty).Trim().TrimEnd('/');
        if (apiKey.Length > 0)
        {
            if (!LexarborApiKey.IsValid(apiKey)) throw Invalid("ApiKey");
            var allowInsecureHttp = configuration.GetValue<bool>("Lexarbor:AllowInsecureHttp");
            if (!LexarborApiKey.IsAllowedEndpoint(baseUrl, allowInsecureHttp))
                throw new InvalidOperationException(
                    $"{Section}:ApiKey requires an HTTPS Lexarbor:BaseUrl; controlled HTTP requires Lexarbor:AllowInsecureHttp.");
            return new LexarborIntegrationOptions { Enabled = true, BaseUrl = baseUrl, ApiKey = apiKey };
        }

        var enabled = Boolean(section, "Enabled");
        var insecure = Boolean(section, "AllowInsecureHttp");
        var issuer = Text(section, "Issuer", "urn:ruoyu:student");
        var audience = Text(section, "Audience", "urn:lexarbor:integration");
        var subject = Text(section, "Subject", "ruoyu.student");
        if (!enabled) return new LexarborIntegrationOptions();
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var address)
            || (address.Scheme != Uri.UriSchemeHttps && !(insecure && address.Scheme == Uri.UriSchemeHttp))
            || address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0)
            throw new InvalidOperationException(
                $"{Section}:Enabled requires an HTTPS Lexarbor:BaseUrl; controlled HTTP requires {Section}:AllowInsecureHttp.");
        var kid = section["KeyId"];
        if (kid is null || !Regex.IsMatch(kid, "^[A-Za-z0-9._-]{1,128}$")) throw Invalid("KeyId");
        try
        {
            var path = section["PrivateKeyPath"] ?? string.Empty;
            if (!OperatingSystem.IsWindows() &&
                (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                throw new CryptographicException();
            using var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(path));
            if (rsa.KeySize < 2048) throw new CryptographicException();
            return new LexarborIntegrationOptions
            {
                Enabled = true, BaseUrl = baseUrl, Issuer = issuer, Audience = audience, Subject = subject,
                KeyId = kid, PrivateKey = rsa.ExportParameters(true),
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException)
        {
            throw Invalid("PrivateKeyPath");
        }
    }

    private static bool Boolean(IConfiguration section, string key)
    {
        var value = section[key];
        if (value is null) return false;
        if (bool.TryParse(value, out var result)) return result;
        throw Invalid(key);
    }

    private static string Text(IConfiguration section, string key, string fallback)
    {
        var value = section[key] ?? fallback;
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace)) throw Invalid(key);
        return value;
    }

    private static InvalidOperationException Invalid(string key) => new($"{Section}:{key} is invalid or incomplete.");
}

internal sealed class LexarborIntegrationAuthenticationHandler(LexarborIntegrationOptions options) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!options.Enabled) throw new InvalidOperationException("Lexarbor integration is not enabled.");
        if (options.ApiKey.Length > 0)
        {
            request.Headers.Add(LexarborApiKey.HeaderName, options.ApiKey);
            return base.SendAsync(request, cancellationToken);
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportParameters(options.PrivateKey);
            var issued = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var token = new JwtSecurityToken(options.Issuer, options.Audience,
                [new Claim("sub", options.Subject), new Claim("scope", LexarborIntegrationOptions.Scope),
                    new Claim("iat", issued.ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
                    new Claim("jti", Guid.NewGuid().ToString("N"))],
                DateTimeOffset.FromUnixTimeSeconds(issued).UtcDateTime,
                DateTimeOffset.FromUnixTimeSeconds(issued + 60).UtcDateTime,
                new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = options.KeyId, CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } },
                    SecurityAlgorithms.RsaSha256));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Lexarbor service authentication signing failed.");
        }
        return base.SendAsync(request, cancellationToken);
    }
}

public sealed class LexarborIntegrationClient
{
    public const string HttpClientName = "LexarborIntegration";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _clients;
    private readonly LexarborIntegrationOptions _options;
    private readonly ILogger<LexarborIntegrationClient>? _logger;

    public LexarborIntegrationClient(IHttpClientFactory clients, LexarborIntegrationOptions options, ILogger<LexarborIntegrationClient>? logger = null)
    {
        _clients = clients;
        _options = options;
        _logger = logger;
    }

    public async Task<IReadOnlyList<VocabCatalogMeaning>> SearchAsync(string keyword, CancellationToken cancellationToken = default)
    {
        var data = await SendAsync<ItemList<VocabCatalogMeaning>>(HttpMethod.Get,
            "integration/vocabulary/search?keyword=" + Uri.EscapeDataString(keyword), null, cancellationToken).ConfigureAwait(false);
        return data?.Items ?? throw new LexarborCatalogException(VocabularyCatalogErrorCodes.CatalogUnavailable, true, "The vocabulary catalog is temporarily unavailable.");
    }

    private async Task<T?> SendAsync<T>(HttpMethod method, string relativeUrl, object? body, CancellationToken cancellationToken)
        where T : class
    {
        if (!_options.Enabled) throw new LexarborCatalogException(VocabularyCatalogErrorCodes.CatalogUnavailable, true, "The vocabulary catalog is temporarily unavailable.");
        using var request = Request(method, relativeUrl, body);
        using var response = await SendRawAsync(request, cancellationToken).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        if (status == 200)
        {
            try
            {
                var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, cancellationToken).ConfigureAwait(false);
                if (envelope is { Success: true, Data: not null }) return envelope.Data;
            }
            catch (JsonException)
            {
            }
            throw new LexarborCatalogException(VocabularyCatalogErrorCodes.CatalogUnavailable, true, "The vocabulary catalog is temporarily unavailable.");
        }

        if (status == 400) throw new LexarborCatalogException("VOCAB_NOTEBOOK_INVALID", false, "The notebook word or meaning is missing or too long.");
        _logger?.LogWarning("Lexarbor integration endpoint answered {Status}.", status);
        throw new LexarborCatalogException(VocabularyCatalogErrorCodes.CatalogUnavailable, true, "The vocabulary catalog is temporarily unavailable.");
    }

    private HttpRequestMessage Request(HttpMethod method, string relativeUrl, object? body)
    {
        var request = new HttpRequestMessage(method, _options.BaseUrl + "/" + relativeUrl);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        return request;
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger?.LogWarning("Lexarbor integration request timed out.");
            throw new LexarborCatalogException(VocabularyCatalogErrorCodes.CatalogUnavailable, true, "The vocabulary catalog is temporarily unavailable.");
        }
        catch (HttpRequestException)
        {
            _logger?.LogWarning("Lexarbor integration request failed.");
            throw new LexarborCatalogException(VocabularyCatalogErrorCodes.CatalogUnavailable, true, "The vocabulary catalog is temporarily unavailable.");
        }
    }

    private sealed record Envelope<T>(bool Success, T? Data);

    private sealed record ItemList<T>(List<T> Items);
}
