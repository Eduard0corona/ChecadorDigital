using System.Globalization;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OpenIddict.Validation.AspNetCore;

namespace Jornada.Api.Auth;

/// <summary>
/// The BFF of the web (05 §8.2, 07 §2): Jornada.Api is a confidential OIDC client of Jornada.Identity (Authorization Code + PKCE) and, after the sign-in,
/// keeps the session in the cookie <c>__Host-jornada</c> (<c>HttpOnly</c>, <c>Secure</c>, <c>SameSite=Strict</c>; 30 minutes of inactivity, 12 hours at
/// most). The SPA never sees a token: the tokens live encrypted in the cookie, for the revalidation of the session and the revocation at sign-out.
/// </summary>
internal static class BffAuthentication
{
    /// <summary>The scheme that chooses: Bearer when the request carries <c>Authorization: Bearer</c>, else the cookie of the BFF.</summary>
    public const string PolicyScheme = "jornada";

    /// <summary>The scheme of the session cookie.</summary>
    public const string CookieScheme = "bff-cookie";

    /// <summary>The scheme of the OIDC client.</summary>
    public const string OidcScheme = "bff-oidc";

    /// <summary>The name of the session cookie (07 §2).</summary>
    public const string CookieName = "__Host-jornada";

    /// <summary>The configuration key of the secret of the BFF client (Key Vault).</summary>
    public const string ClientSecretKey = "Identity:Bff:ClientSecret";

    /// <summary>Where Jornada.Identity sends the code (registered as the redirect URI of <c>jornada-bff</c>, on the origin of the API).</summary>
    public const string CallbackPath = "/api/v1/bff/signin-oidc";

    /// <summary>Where the browser lands after the sign-out of Jornada.Identity (registered as its post-logout redirect URI).</summary>
    public const string SignedOutPath = "/api/v1/bff/signout-callback";

    /// <summary>The item of the authentication properties that asks Jornada.Identity for one tenant (<c>tenant_hint</c>).</summary>
    public const string TenantHintItem = "jornada_tenant_hint";

    /// <summary>The item that asks for a fresh authentication (<c>max_age=0</c>, 05 §8.3).</summary>
    public const string FreshAuthenticationItem = "jornada_fresh";

    /// <summary>05 §8.2: 30 minutes of inactivity.</summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);

    /// <summary>05 §8.2: 12 hours at most, however active.</summary>
    public static readonly TimeSpan AbsoluteTimeout = TimeSpan.FromHours(12);

    /// <summary>
    /// Registers the policy scheme (the default of the API), the session cookie and, when the secret of the client is configured, the OIDC client. Outside
    /// Development the secret is required; in Development without it the web sign-in is not offered (the API answers Bearer and cookie sessions only).
    /// </summary>
    public static AuthenticationBuilder AddJornadaBff(
        this AuthenticationBuilder builder, IConfiguration configuration, IHostEnvironment environment, Uri authority)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var secret = configuration[ClientSecretKey];
        if (string.IsNullOrEmpty(secret) && !environment.IsDevelopment())
        {
            throw new InvalidOperationException($"Outside Development the BFF needs the secret of its client in {ClientSecretKey} (Key Vault).");
        }

        builder.Services.AddSingleton<BffTokens>();
        builder.AddPolicyScheme(PolicyScheme, "Bearer o cookie del BFF", static options => options.ForwardDefaultSelector = static context =>
            context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme
                : CookieScheme);

        builder.AddCookie(CookieScheme, options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = IdleTimeout;
            options.SlidingExpiration = true;

            // An API never redirects to a sign-in page: the SPA calls /bff/login itself when it gets the 401 (07 §8, mutator web).
            options.Events.OnRedirectToLogin = static context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = static context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
            options.Events.OnSigningIn = static context =>
            {
                // The start of the session, kept across every sliding renewal: the 12 hours count from here.
                var started = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
                context.Properties.Items[BffSession.StartedItem] = started.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
                return Task.CompletedTask;
            };
            options.Events.OnValidatePrincipal = BffSession.ValidateAsync;
        });

        if (string.IsNullOrEmpty(secret))
        {
            return builder;
        }

        builder.AddOpenIdConnect(OidcScheme, options =>
        {
            options.Authority = authority.AbsoluteUri;
            options.RequireHttpsMetadata = true;
            options.ClientId = JornadaOidc.BffClientId;
            options.ClientSecret = secret;
            options.ResponseType = OpenIdConnectResponseType.Code;

            // The code comes back by a top-level GET: the correlation and nonce cookies need no SameSite=None (as a form_post would).
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            options.Scope.Clear();
            options.Scope.Add(OpenIdConnectScope.OpenId);
            options.Scope.Add(OpenIdConnectScope.OfflineAccess);
            options.Scope.Add(JornadaOidc.ApiScope);
            options.SaveTokens = true;
            options.MapInboundClaims = false;
            options.GetClaimsFromUserInfoEndpoint = false;
            options.CallbackPath = CallbackPath;
            options.SignInScheme = CookieScheme;
            options.TokenValidationParameters.NameClaimType = "sub";
            options.Events.OnRedirectToIdentityProvider = static context =>
            {
                if (context.Properties.Items.TryGetValue(TenantHintItem, out var tenant) && tenant is { Length: > 0 })
                {
                    context.ProtocolMessage.SetParameter(JornadaOidc.TenantHintParameter, tenant);
                }

                if (context.Properties.Items.ContainsKey(FreshAuthenticationItem))
                {
                    context.ProtocolMessage.MaxAge = "0";
                }

                return Task.CompletedTask;
            };
        });
        return builder;
    }
}
