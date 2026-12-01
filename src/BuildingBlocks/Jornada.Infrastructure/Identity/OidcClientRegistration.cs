using Jornada.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Infrastructure.Identity;

/// <summary>
/// The clients of <c>Jornada.Identity</c> in one deployment (configuration section <see cref="SectionName"/>): their redirect URIs change with the
/// environment, and the secret of the BFF comes from Key Vault (never from a committed file). A client without a section is not registered.
/// </summary>
public sealed class OidcClientsOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Identity:Clients";

    /// <summary>The confidential client of the BFF (<see cref="JornadaOidc.BffClientId"/>).</summary>
    public BffClientOptions? Bff { get; set; }

    /// <summary>The public client of the mobile app (<see cref="JornadaOidc.MobileClientId"/>).</summary>
    public MobileClientOptions? Mobile { get; set; }
}

/// <summary>The BFF of <c>Jornada.Api</c>: <c>/api/v1/bff/signin-oidc</c> and <c>/api/v1/bff/signout-callback</c> of each origin of the web app.</summary>
public sealed class BffClientOptions
{
    /// <summary>The client secret (Key Vault). Stored hashed by OpenIddict.</summary>
    public string? Secret { get; set; }

    /// <summary>Where the authorization codes are sent.</summary>
    public IList<Uri> RedirectUris { get; } = [];

    /// <summary>Where the browser returns after signing out.</summary>
    public IList<Uri> PostLogoutRedirectUris { get; } = [];
}

/// <summary>The mobile app: its verified App Link / Universal Link callbacks (05 §8.2).</summary>
public sealed class MobileClientOptions
{
    /// <summary>Where the authorization codes are sent.</summary>
    public IList<Uri> RedirectUris { get; } = [];

    /// <summary>Where the browser returns after signing out.</summary>
    public IList<Uri> PostLogoutRedirectUris { get; } = [];
}

/// <summary>
/// Creates or updates the clients of <see cref="OidcClientsOptions"/> in the stores of OpenIddict (the migrator runs it on every deployment, after the
/// <c>identity</c> schema). Both clients use Authorization Code with PKCE and refresh tokens only (no implicit, no password, 10 §BLK-F0-006); consent is
/// implicit because both are first-party.
/// </summary>
public static class OidcClientRegistration
{
    /// <summary>Registers the configured clients in the database of <paramref name="connectionString"/>.</summary>
    /// <param name="connectionString">The connection string (the migrator's).</param>
    /// <param name="options">The clients of the deployment.</param>
    /// <param name="cancellationToken">Cancels the registration.</param>
    /// <returns>The number of clients created or updated.</returns>
    /// <exception cref="InvalidOperationException">The BFF has no secret or a client has no redirect URI.</exception>
    public static async Task<int> ApplyAsync(string connectionString, OidcClientsOptions options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(options);

        var descriptors = Describe(options);
        if (descriptors.Count == 0)
        {
            return 0;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new SqlConnectionStringSource(() => connectionString));
        services.AddJornadaIdentityStore();
        services.AddOpenIddict().AddCore(core => core.UseEntityFrameworkCore().UseDbContext<JornadaIdentityDbContext>().ReplaceDefaultEntities<Guid>());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        foreach (var descriptor in descriptors)
        {
            var existing = await applications.FindByClientIdAsync(descriptor.ClientId!, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                await applications.CreateAsync(descriptor, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await applications.UpdateAsync(existing, descriptor, cancellationToken).ConfigureAwait(false);
            }
        }

        return descriptors.Count;
    }

    /// <summary>The descriptors of the configured clients (validated).</summary>
    internal static List<OpenIddictApplicationDescriptor> Describe(OidcClientsOptions options)
    {
        var descriptors = new List<OpenIddictApplicationDescriptor>();
        if (options.Bff is { } bff)
        {
            if (string.IsNullOrWhiteSpace(bff.Secret))
            {
                throw new InvalidOperationException($"The client '{JornadaOidc.BffClientId}' is confidential: '{OidcClientsOptions.SectionName}:Bff:Secret' is required.");
            }

            var descriptor = Describe(JornadaOidc.BffClientId, ApplicationTypes.Web, bff.RedirectUris, bff.PostLogoutRedirectUris);
            descriptor.ClientType = ClientTypes.Confidential;
            descriptor.ClientSecret = bff.Secret;
            descriptor.Permissions.Add(Permissions.Endpoints.Revocation);
            descriptors.Add(descriptor);
        }

        if (options.Mobile is { } mobile)
        {
            var descriptor = Describe(JornadaOidc.MobileClientId, ApplicationTypes.Native, mobile.RedirectUris, mobile.PostLogoutRedirectUris);
            descriptor.ClientType = ClientTypes.Public;
            descriptor.Permissions.Add(Permissions.Endpoints.Revocation);
            descriptors.Add(descriptor);
        }

        return descriptors;
    }

    private static OpenIddictApplicationDescriptor Describe(string clientId, string applicationType, IList<Uri> redirectUris, IList<Uri> postLogoutRedirectUris)
    {
        if (redirectUris.Count == 0)
        {
            throw new InvalidOperationException($"The client '{clientId}' has no redirect URI.");
        }

        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ApplicationType = applicationType,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = clientId,
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.Endpoints.EndSession,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + JornadaOidc.ApiScope,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var uri in redirectUris)
        {
            descriptor.RedirectUris.Add(uri);
        }

        foreach (var uri in postLogoutRedirectUris)
        {
            descriptor.PostLogoutRedirectUris.Add(uri);
        }

        return descriptor;
    }
}
