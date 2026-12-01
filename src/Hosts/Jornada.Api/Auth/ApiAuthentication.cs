using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;

namespace Jornada.Api.Auth;

/// <summary>
/// Authentication of the API (05 §8.1–§8.2): the access tokens of Jornada.Identity (Bearer, mobile app), validated locally by OpenIddict.Validation with the
/// keys of the provider, or the cookie of the BFF (web, <see cref="BffAuthentication"/>); and the tenant of each request taken from the token or session
/// only (TST-053).
/// </summary>
internal static class ApiAuthentication
{
    /// <summary>The configuration key of the issuer of Jornada.Identity (its public origin, e.g. <c>https://id.jornada.mx/</c>).</summary>
    public const string AuthorityKey = "Identity:Authority";

    /// <summary>In Development, without configuration: the identity host of <c>launchSettings.json</c>.</summary>
    public static readonly Uri DevelopmentAuthority = new("https://localhost:7280/", UriKind.Absolute);

    public static IServiceCollection AddJornadaApiAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var authority = Authority(configuration, environment);
        services.AddHttpClient(IdentityProviderDocumentRetriever.ClientName);
        services.AddSingleton<IdentityProviderDocumentRetriever>();
        services.AddOpenIddict().AddValidation(validation =>
        {
            validation.SetIssuer(authority);

            // Only tokens issued for this API (the "api" scope adds its audience); the identity token or a token for another resource is refused.
            validation.AddAudiences(JornadaOidc.ApiAudience);
            validation.UseAspNetCore();
        });

        // Before OpenIddict's own post-configuration, which would otherwise create a configuration manager that needs its System.Net.Http integration.
        services.AddOptions<OpenIddictValidationOptions>().Configure<IdentityProviderDocumentRetriever>((options, documents) =>
            options.ConfigurationManager = new ConfigurationManager<OpenIddictConfiguration>(
                new Uri(authority, ".well-known/openid-configuration").AbsoluteUri,
                new IdentityProviderConfigurationRetriever(),
                documents));

        // Bearer for the mobile app, the cookie of the BFF for the web (05 §8.2): a policy scheme chooses per request.
        services.AddAuthentication(BffAuthentication.PolicyScheme).AddJornadaBff(configuration, environment, authority);
        services.AddAuthorization();
        return services;
    }

    /// <summary>
    /// Authentication, then the tenant of the request (TST-053: from the token only; a header, the route or the body never choose it), then authorization.
    /// </summary>
    public static IApplicationBuilder UseJornadaApiAuthentication(this IApplicationBuilder app)
    {
        app.UseJornadaCsrfProtection();
        app.UseAuthentication();
        app.Use(static async (context, next) =>
        {
            if (context.User.Identity?.IsAuthenticated == true && TenantId.TryParse(context.User.FindFirst(JornadaOidc.TenantIdClaim)?.Value, out var tenant))
            {
                using (TenantScope.Begin(tenant))
                {
                    await next(context).ConfigureAwait(false);
                }

                return;
            }

            await next(context).ConfigureAwait(false);
        });
        app.UseAuthorization();
        return app;
    }

    private static Uri Authority(IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration[AuthorityKey] is not { Length: > 0 } value)
        {
            return environment.IsDevelopment()
                ? DevelopmentAuthority
                : throw new InvalidOperationException($"Outside Development the API needs the issuer of Jornada.Identity in {AuthorityKey}.");
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var authority) && authority.Scheme == Uri.UriSchemeHttps
            ? authority
            : throw new InvalidOperationException($"{AuthorityKey} must be an absolute HTTPS URI.");
    }
}
