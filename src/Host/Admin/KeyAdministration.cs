using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Npgsql;
using Ruoyu.Study.Common.Constants;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Host.Admin;

internal static class KeyAdministration
{
    internal const string Session = "Studia.Admin";
    internal const string Oidc = "Studia.SignaCore";
    private const string SignedOut = "/admin/signed-out";
    private const string LogoutReturn = "/admin/auth/oidc/logout/return";
    private const string Callback = "/admin/auth/oidc/callback";
    private sealed record ConsoleState(bool Configured);
    internal sealed record IssueRequest(string Name, string[] Protocols, Guid[] Students, int[] Subjects,
        string[] Permissions, DateTimeOffset? ExpiresAt);

    private static bool WebUrl(Uri? uri) => uri is { IsAbsoluteUri: true, Scheme: "http" or "https",
        UserInfo: "", Query: "", Fragment: "" };

    internal static void AddKeyAdministration(this IServiceCollection services, IConfiguration config)
    {
        var section = config.GetSection("Admin:Oidc");
        var client = section["ClientId"];
        var secret = section["ClientSecret"];
        Uri.TryCreate(section["Authority"], UriKind.Absolute, out var authority);
        Uri.TryCreate(section["RedirectUri"], UriKind.Absolute, out var redirect);
        var configured = WebUrl(authority) && WebUrl(redirect) && redirect!.AbsolutePath == Callback
            && !string.IsNullOrWhiteSpace(client) && !string.IsNullOrWhiteSpace(secret);
        services.AddSingleton(new ConsoleState(configured));
        if (!configured) return;

        // Only the two front-channel destinations may use a separate trusted origin.
        var browserOrigin = section["BrowserOrigin"];
        if (!string.IsNullOrEmpty(browserOrigin) &&
            (!Uri.TryCreate(browserOrigin, UriKind.Absolute, out var origin)
             || !string.IsNullOrEmpty(origin.UserInfo)
             || browserOrigin != origin.GetLeftPart(UriPartial.Authority)
             || !(origin.Scheme == "https" || (origin.Scheme == "http"
                && redirect!.Scheme == "http" && origin.Host == redirect!.Host))))
            throw new InvalidOperationException("Invalid OIDC browser origin.");

        string BrowserEndpoint(string address)
        {
            if (string.IsNullOrEmpty(browserOrigin)) return address;
            var endpoint = new Uri(address, UriKind.Absolute);
            return browserOrigin + endpoint.PathAndQuery;
        }

        var secure = redirect!.Scheme == "https" ? CookieSecurePolicy.Always : CookieSecurePolicy.None;
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-Studia-CSRF";
            options.Cookie.Name = "Studia.Admin.Csrf";
            options.Cookie.Path = "/admin";
            options.Cookie.SecurePolicy = secure;
        });
        // The existing service JWT scheme remains the application default.
        services.AddAuthentication().AddCookie(Session, o =>
        {
            o.Cookie.Name = "Studia.Admin.Session";
            o.Cookie.Path = "/admin";
            o.Cookie.SecurePolicy = secure;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(30);
            o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
        }).AddOpenIdConnect(Oidc, o =>
        {
            o.Authority = authority!.AbsoluteUri.TrimEnd('/');
            o.RequireHttpsMetadata = authority.Scheme == "https";
            o.ClientId = client;
            o.ClientSecret = secret;
            o.SignInScheme = Session;
            o.ResponseType = OpenIdConnectResponseType.Code;
            o.ResponseMode = OpenIdConnectResponseMode.Query;
            o.UsePkce = true;
            o.MapInboundClaims = false;
            o.CallbackPath = Callback;
            o.RemoteSignOutPath = PathString.Empty;
            o.SignOutScheme = Session;
            o.SignedOutCallbackPath = LogoutReturn;
            o.SignedOutRedirectUri = SignedOut;
            o.Events.OnRedirectToIdentityProviderForSignOut = ctx =>
            {
                ctx.ProtocolMessage.IssuerAddress = BrowserEndpoint(ctx.ProtocolMessage.IssuerAddress);
                ctx.ProtocolMessage.PostLogoutRedirectUri = new Uri(redirect, LogoutReturn).AbsoluteUri;
                ctx.Properties.RedirectUri = SignedOut;
                return Task.CompletedTask;
            };
            o.Events.OnSignedOutCallbackRedirect = ctx =>
            {
                if (ctx.Properties?.RedirectUri != SignedOut)
                {
                    ctx.HandleResponse();
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                }
                return Task.CompletedTask;
            };
            o.TokenValidationParameters.NameClaimType = "name";
            o.TokenValidationParameters.RoleClaimType = "role";
            o.TokenValidationParameters.RequireSignedTokens = true;
            o.CorrelationCookie.SameSite = o.NonceCookie.SameSite = SameSiteMode.Lax;
            o.CorrelationCookie.SecurePolicy = o.NonceCookie.SecurePolicy = secure;
            o.Events.OnRedirectToIdentityProvider = ctx =>
            {
                ctx.ProtocolMessage.IssuerAddress = BrowserEndpoint(ctx.ProtocolMessage.IssuerAddress);
                ctx.ProtocolMessage.RedirectUri = redirect.AbsoluteUri;
                return Task.CompletedTask;
            };
            o.Events.OnMessageReceived = async ctx =>
            {
                var query = ctx.Request.Query;
                var metadata = await ctx.Options.ConfigurationManager!.GetConfigurationAsync(ctx.HttpContext.RequestAborted);
                if ((metadata.AuthorizationResponseIssParameterSupported || query.ContainsKey("iss"))
                    && (query["iss"].Count != 1 || query["iss"][0] != metadata.Issuer))
                    ctx.Fail("Unexpected authorization response issuer.");
            };
            o.Events.OnTokenValidated = ctx =>
            {
                if (ctx.SecurityToken?.SignatureAlgorithm is null or "" or "none" || ctx.Principal?.IsInRole("admin") != true)
                    ctx.Fail("Administrator role required.");
                else if (ctx.TokenEndpointResponse?.IdToken is { Length: > 0 } idToken)
                    ctx.Properties!.StoreTokens([new AuthenticationToken { Name = "id_token", Value = idToken }]);
                else
                    ctx.Fail("Missing ID token.");
                return Task.CompletedTask;
            };
            o.Events.OnRemoteFailure = ctx =>
            {
                ctx.HandleResponse();
                ctx.Response.StatusCode = 403;
                return ctx.Response.WriteAsync("SignaCore administrator sign-in failed.");
            };
        });
        services.AddAuthorizationBuilder().AddPolicy(Session, policy =>
            policy.AddAuthenticationSchemes(Session).RequireAuthenticatedUser().RequireRole("admin"));
    }

    internal static void MapKeyAdministration(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<ConsoleState>().Configured)
        {
            app.MapGet("/admin", () => Results.Text("请先配置 Studia 的 SignaCore 管理员登录。", statusCode: 503));
            return;
        }
        app.MapGet("/admin", async (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            if ((await ctx.AuthenticateAsync(Session)).Principal?.IsInRole("admin") != true)
                return Results.Challenge(new AuthenticationProperties { RedirectUri = "/admin" }, [Oidc]);
            ctx.Response.Headers.ContentSecurityPolicy =
                "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'";
            return Results.Text(Resource("Keys.html"), "text/html; charset=utf-8");
        });
        app.MapGet(SignedOut, () => Results.Text("已退出 Studia 管理页。"));
        var console = app.MapGroup("/admin").RequireAuthorization(Session);
        console.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (!HttpMethods.IsGet(http.Request.Method)
                && !await http.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
                return Results.BadRequest();
            return await next(ctx);
        });
        console.MapTutoringAdministration();
        var admin = console.MapGroup("/keys");
        admin.MapGet("/app.js", () => Results.Text(Resource("Keys.js"), "text/javascript; charset=utf-8"));
        admin.MapGet("/session", (HttpContext http, IAntiforgery csrf) => Results.Ok(new
        {
            name = http.User.Identity?.Name ?? http.User.FindFirst("sub")?.Value,
            token = csrf.GetAndStoreTokens(http).RequestToken,
            subjects = SubjectConstants.Available.Select(s => new { id = s.Value, name = s.DisplayName })
        }));
        admin.MapPost("/logout", async (HttpContext ctx) =>
        {
            // Authenticate before removing the local ticket. Never restore it on provider failure.
            var ticket = await ctx.AuthenticateAsync(Session);
            await ctx.SignOutAsync(Session);
            if (!string.IsNullOrEmpty(ticket.Properties?.GetTokenValue("id_token")))
            {
                try
                {
                    await ctx.SignOutAsync(Oidc, new AuthenticationProperties { RedirectUri = SignedOut });
                    return Results.Empty;
                }
                catch (Exception) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
                {
                    ctx.Response.Headers.Remove("Location");
                }
            }
            return Results.Text("已退出本地管理页，SignaCore 会话可能仍然有效。", statusCode: 200);
        });
        admin.MapGet("/students", async (StudentDbContext db, string q, int? page, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q) || q.Length > 100 || page is < 1 or > 100000) return Results.BadRequest();
            var keyword = q.Trim();
            var rows = await db.StudentProfiles.Where(s => s.Name.Contains(keyword)).OrderBy(s => s.Name).ThenBy(s => s.Id)
                .Skip(((page ?? 1) - 1) * 20).Take(21).Select(s => new { s.Id, s.Name, s.Grade }).ToListAsync(ct);
            return Results.Ok(new { items = rows.Take(20), hasMore = rows.Count > 20 });
        });
        admin.MapGet("/", async (StudentDbContext db, int? page, CancellationToken ct) =>
        {
            if (page is < 1 or > 100000) return Results.BadRequest();
            var rows = await new AgentKeyStore(db).ListAsync(page ?? 1, ct);
            var ids = rows.SelectMany(k => k.Students).Distinct().ToArray();
            var names = await db.StudentProfiles.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
            return Results.Ok(new { items = rows.Take(20), names, hasMore = rows.Count > 20 });
        });
        admin.MapPost("/", Issue).WithMetadata(new RequestSizeLimitAttribute(32768));
        admin.MapDelete("/{id:guid}", async (Guid id, StudentDbContext db, CancellationToken ct) =>
        {
            await new AgentKeyStore(db).RevokeAsync(id, ct);
            return Results.NoContent();
        });
    }

    private static string Resource(string file)
    {
        var type = typeof(KeyAdministration);
        using var stream = type.Assembly.GetManifestResourceStream(type, file)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static async Task<IResult> Issue(IssueRequest request, StudentDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 100 || request.Name.Any(char.IsControl)
            || request.Protocols is not { Length: > 0 and <= 2 } || request.Protocols.Any(p => p is not ("mcp" or "http"))
            || request.Students is not { Length: > 0 and <= 100 } || request.Students.Contains(Guid.Empty)
            || request.Subjects is not { Length: > 0 and <= 9 } || !request.Subjects.All(SubjectConstants.IsValid)
            || request.Permissions is not { Length: > 0 and <= 8 }
            || request.Permissions.Any(p => p is not ("students:read" or "reports:read" or "reports:private"
                or "reports:materials" or "reports:write" or "listening:read" or "tutoring:read" or "tutoring:images"))
            || request.Permissions.Contains("tutoring:images") && !request.Permissions.Contains("tutoring:read")
            || (request.Permissions.Contains("reports:private") || request.Permissions.Contains("reports:materials"))
                && !request.Permissions.Contains("reports:read")
            || request.ExpiresAt <= DateTimeOffset.UtcNow)
            return Results.BadRequest();
        try
        {
            var (id, token) = await new AgentKeyStore(db).IssueAsync(request.Name.Trim(), request.Protocols.Distinct().ToArray(),
                request.Students.Distinct().ToArray(), request.Subjects.Distinct().ToArray(),
                request.Permissions.Distinct().ToArray(), request.ExpiresAt, ct);
            return Results.Ok(new { id, key = token });
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return Results.BadRequest();
        }
    }
}
