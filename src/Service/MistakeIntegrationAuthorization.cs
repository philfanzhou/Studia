using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ruoyu.Study.Student.Service;

public static class MistakeIntegrationAuthorization
{
    public const string Scheme = "MistakeService";

    /// <summary>Emenda holds, reads and releases a student's shared originals for an extraction job.</summary>
    public const string OriginalsHoldPolicy = Scheme + ":originals.hold";

    public static IServiceCollection AddMistakeIntegrationAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(MistakeIntegrationTrust.Read(configuration));
        services.AddAuthentication(Scheme)
            .AddScheme<AuthenticationSchemeOptions, MistakeServiceAuthenticationHandler>(Scheme, _ => { });
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = null;
            options.AddPolicy(OriginalsHoldPolicy, policy => policy.AddAuthenticationSchemes(Scheme)
                .RequireAuthenticatedUser().RequireAssertion(context => context.User.FindAll("scope")
                    .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Contains("originals.hold", StringComparer.Ordinal)));
        });
        return services;
    }
}
