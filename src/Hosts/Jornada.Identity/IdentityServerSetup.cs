using Jornada.Identity.Oidc;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Identity;

/// <summary>
/// Composition of the identity provider (05 §8.1–§8.2, ADR-008): ASP.NET Core Identity over the <c>identity</c> schema and the OpenIddict server with
/// Authorization Code + PKCE and rolling refresh tokens only (no implicit, no password flow: 10 §BLK-F0-006).
/// </summary>
internal static class IdentityServerSetup
{
    /// <summary>
    /// The configuration key of the issuer: the public origin of the host, for its tokens and for the links it mails. Required outside Development; in
    /// Development, without it, the origin of each request.
    /// </summary>
    public const string IssuerKey = "Identity:Issuer";

    /// <summary>How often the session of the identity provider checks the security stamp of its account.</summary>
    public static readonly TimeSpan SecurityStampValidationInterval = TimeSpan.FromMinutes(5);

    /// <summary>How long the link to choose a new password works.</summary>
    public static readonly TimeSpan PasswordResetLinkLifetime = TimeSpan.FromHours(1);

    /// <summary>05 §8.2 and SEC-026: access tokens live 15 minutes.</summary>
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Registers Identity, its cookies, the OpenIddict server and its stores, and the pruning of the token stores.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <param name="environment">The environment: the development certificates are only accepted in Development.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaIdentityServer(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var issuer = Issuer(configuration, environment);
        services.AddSingleton(new PublicOrigin(issuer));
        services.AddJornadaTime();
        services.AddJornadaIdentityStore(configuration);
        services.AddIdentityCore<JornadaUser>(options =>
            {
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;

                // SEC-023: at least 8 characters and no composition rules; the check against breached passwords arrives with the sign-in pages (part 2).
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;
            })
            .AddSignInManager()
            .AddEntityFrameworkStores<JornadaIdentityDbContext>()
            .AddUserStore<JornadaUserStore>()
            .AddErrorDescriber<SpanishIdentityErrorDescriber>()
            .AddDefaultTokenProviders();

        // Passkeys (SEC-024): the relying party is the host of the issuer and an answer counts only from the public origin (PublicOrigin: the issuer; the
        // origin of the request only in Development), not from whatever Origin or Host the request carries. User verification (biometrics or PIN) is
        // required, written here rather than left to the default; attestation is not requested (SUPUESTO: no list of allowed authenticators).
        var passkeyOrigin = new PublicOrigin(issuer);
        services.Configure<IdentityPasskeyOptions>(options =>
        {
            options.ServerDomain = issuer?.Host;
            options.UserVerificationRequirement = "required";
            options.ValidateOrigin = context => ValueTask.FromResult(
                !context.CrossOrigin
                && string.Equals(context.Origin, passkeyOrigin.Of(context.HttpContext.Request).GetLeftPart(UriPartial.Authority), StringComparison.Ordinal));
        });

        // The link to choose a new password lives one hour (and works once: the new password changes the security stamp).
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = PasswordResetLinkLifetime);

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(cookie =>
        {
            // The session of the identity provider. SameSite=Lax, not Strict: the authorization request arrives as a top-level navigation from the origin
            // of the client, and a Strict cookie would not be sent with it (a sign-in loop). The BFF cookie of the API is the Strict one (05 §8.2).
            // __Host-: Secure, no Domain and Path=/ (set explicitly: by default the path is the PathBase of the request, which a browser rejects for the prefix).
            cookie.Cookie.Name = "__Host-jornada-id";
            cookie.Cookie.Path = "/";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.ExpireTimeSpan = TimeSpan.FromMinutes(30);
            cookie.SlidingExpiration = true;
            cookie.LoginPath = SessionPaths.Login;
        });

        // The security stamp is checked every 5 minutes (a changed password or second factor closes the other sessions). With the default of 30 minutes it
        // would never run: the 30-minute sliding cookie is renewed, and its issue time reset, before that. The check re-creates the session principal;
        // auth_time and amr describe the sign-in, not the check, and are carried over (05 §8.3).
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = SecurityStampValidationInterval;
            options.OnRefreshingPrincipal = SessionSignIn.CarryOverAsync;
        });

        services.AddScoped<TenantMemberships>();
        services.AddScoped<AuthenticatorCodes>();
        services.AddScoped<AccountMfaReader>();
        services.AddScoped<IMfaPolicy, RoleBasedMfaPolicy>();
        services.AddScoped<SessionSignIn>();

        services.AddOpenIddict()
            .AddCore(core => core.UseEntityFrameworkCore().UseDbContext<JornadaIdentityDbContext>().ReplaceDefaultEntities<Guid>())
            .AddServer(server =>
            {
                server.SetAuthorizationEndpointUris(OidcPaths.Authorize)
                    .SetTokenEndpointUris(OidcPaths.Token)
                    .SetRevocationEndpointUris(OidcPaths.Revoke)
                    .SetEndSessionEndpointUris(OidcPaths.EndSession);

                server.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow();

                // PKCE on every authorization code, with S256 only (OAuth 2.0 Security BCP: "plain" protects nothing against an observed request).
                server.RequireProofKeyForCodeExchange();
                server.Configure(options => options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain));

                server.SetAccessTokenLifetime(AccessTokenLifetime);

                // SEC-026: a refresh token is good for one use. OpenIddict accepts a redeemed one for 30 seconds by default (concurrent requests); with no
                // leeway, any reuse revokes the authorization and every token of the family. SUPUESTO: the clients serialize their refreshes.
                server.SetRefreshTokenReuseLeeway(TimeSpan.Zero);

                server.RegisterScopes(Scopes.OpenId, Scopes.OfflineAccess, JornadaOidc.ApiScope);
                server.RegisterClaims(Claims.Subject, JornadaOidc.TenantIdClaim, Claims.AuthenticationTime, Claims.AuthenticationMethodReference);

                // 05 §8.1: the access tokens are signed JWTs without encryption (an internal consumer validates them locally).
                server.DisableAccessTokenEncryption();

                if (issuer is not null)
                {
                    server.SetIssuer(issuer);
                }

                OidcCredentials.Add(server, configuration, environment);
                server.AddEventHandler(RefreshTokenReuseAlert.Descriptor);

                server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            });

        services.AddHostedService<OidcTokenPruning>();
        return services;
    }

    // Outside Development the origin of a request is whatever Host the client sent: the issuer of the tokens and the origin of the mailed links come from
    // the configuration, or the host does not start.
    private static Uri? Issuer(IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration[IssuerKey] is not { Length: > 0 } value)
        {
            return environment.IsDevelopment()
                ? null
                : throw new InvalidOperationException($"Outside Development the identity host needs its public origin in {IssuerKey}: the issuer of its tokens and the origin of the links it mails.");
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var issuer) && issuer.Scheme == Uri.UriSchemeHttps
            ? issuer
            : throw new InvalidOperationException($"{IssuerKey} must be an absolute HTTPS URI.");
    }
}
