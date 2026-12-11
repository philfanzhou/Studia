using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ruoyu.Study.Student.Service;

public sealed class MistakeServiceAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    /// <summary>The Authorization header prefix that carries the Mistake service token.</summary>
    private const string BearerPrefix = "Bearer ";

    /// <summary>The size limit of the accepted token, in bytes.</summary>
    private const int MaxTokenSizeInBytes = 8192;

    /// <summary>The tolerated clock skew of the token lifetime check, in seconds.</summary>
    private const int ClockSkewSeconds = 5;

    /// <summary>The longest accepted token lifetime, in seconds.</summary>
    private const int MaxTokenLifetimeSeconds = 60;

    /// <summary>The tolerated distance between the issue time and the server clock, in seconds.</summary>
    private const int MaxIssuedClockSkewSeconds = 5;

    /// <summary>The number of claims a valid token carries for one claim type.</summary>
    private const int RequiredClaimCount = 1;

    private readonly MistakeIntegrationTrust _trust;

    public MistakeServiceAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder, MistakeIntegrationTrust trust) : base(options, logger, encoder) => _trust = trust;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());
        try
        {
            var encoded = authorization[BearerPrefix.Length..];
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false, MaximumTokenSizeInBytes = MaxTokenSizeInBytes };
            var untrusted = handler.ReadJwtToken(encoded);
            if (untrusted.Header.Alg != SecurityAlgorithms.RsaSha256 ||
                untrusted.Header.Kid is null || !_trust.Keys.TryGetValue(untrusted.Header.Kid, out var key))
                return Rejected();
            var principal = handler.ValidateToken(encoded, new TokenValidationParameters
            {
                ValidIssuer = _trust.Issuer,
                ValidAudience = _trust.Audience,
                IssuerSigningKey = key,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(ClockSkewSeconds),
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                TryAllIssuerSigningKeys = false
            }, out var verified);
            var token = (JwtSecurityToken)verified;
            var issued = Time(token, "iat");
            var notBefore = Time(token, "nbf");
            var expires = Time(token, "exp");
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (token.Subject != _trust.Subject || issued <= 0 || notBefore <= 0 || expires <= issued ||
                expires - issued > MaxTokenLifetimeSeconds || issued > now + MaxIssuedClockSkewSeconds || notBefore > expires ||
                token.Claims.Count(claim => claim.Type == "sub") != RequiredClaimCount)
                return Rejected();
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
        catch (Exception error) when (error is SecurityTokenException or ArgumentException or FormatException or InvalidOperationException)
        {
            return Rejected();
        }
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        await Response.WriteAsJsonAsync(new { success = false, message = "Mistake service authentication required." }, Context.RequestAborted);
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        await Response.WriteAsJsonAsync(new { success = false, message = "Mistake service scope required." }, Context.RequestAborted);
    }

    private static long Time(JwtSecurityToken token, string name)
    {
        var claims = token.Claims.Where(claim => claim.Type == name).ToArray();
        return claims.Length == RequiredClaimCount && long.TryParse(claims[0].Value, NumberStyles.None,
            CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static Task<AuthenticateResult> Rejected() =>
        Task.FromResult(AuthenticateResult.Fail("Mistake service authentication failed."));
}
