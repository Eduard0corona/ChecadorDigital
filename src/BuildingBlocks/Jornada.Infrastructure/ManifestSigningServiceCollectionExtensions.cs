using Azure.Identity;
using Jornada.Infrastructure.Exports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The signature of the manifests of the evidence packages and its public keys (05 §5.7, SEC-054; ADR-IMP-011; BLK-F1-030 part 30b). Lives in the DI
/// namespace so the hosts find it without extra usings.
/// </summary>
public static class ManifestSigningServiceCollectionExtensions
{
    /// <summary>
    /// The URI of the Key Vault of the keys <c>export-signing-v{n}</c> (<c>Exports__Signing__KeyVaultUri</c> in App Service, from Bicep): the same vault as
    /// the KEKs of the tenants, named on its own so that a host never signs with local keys because another setting is missing.
    /// </summary>
    public const string KeyVaultUriKey = $"{ManifestSigningOptions.SectionName}:KeyVaultUri";

    /// <summary>
    /// Registers <see cref="IManifestKeySet"/>, what a host that publishes the keys needs (the API, <c>/.well-known/jwks.json</c>). The keys live in the Key
    /// Vault of <see cref="KeyVaultUriKey"/>, reached with the managed identity of the host (<c>AZURE_CLIENT_ID</c>); without that setting only
    /// Development uses local keys, created in memory for each process, and any other environment fails here, at start-up, instead of publishing or
    /// signing with a key that is not in the vault. The names of the keys (<c>Exports:Signing:ActiveKey</c> and <c>Exports:Signing:PublishedKeys</c>) are
    /// validated when the host starts.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <param name="environment">The environment of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The vault is not configured outside Development, or its URI is not the https URI of a Key Vault.</exception>
    public static IServiceCollection AddJornadaManifestKeys(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var vault = SigningVault(configuration, environment);
        services.AddJornadaTime(); // the cache of the public keys (idempotent: TryAdd)
        services.AddOptions<ManifestSigningOptions>().BindConfiguration(ManifestSigningOptions.SectionName).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<ManifestSigningOptions>>(new ManifestSigningOptionsSetup(environment)));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ManifestSigningOptions>, ManifestSigningOptionsValidator>());
        services.TryAddSingleton<ManifestKeys>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ManifestSigningOptions>>().Value;
            if (vault is null)
            {
                return new LocalManifestKeys(options);
            }

            var identity = configuration[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            return new KeyVaultManifestKeys(vault, new ManagedIdentityCredential(identity), options, provider.GetRequiredService<IClock>());
        });
        services.TryAddSingleton<IManifestKeySet>(static provider => provider.GetRequiredService<ManifestKeys>());
        return services;
    }

    /// <summary>
    /// Registers <see cref="IManifestSigner"/> and <see cref="IManifestKeySet"/> over the same keys (<see cref="AddJornadaManifestKeys"/>): what the host
    /// that generates the evidence packages needs (the worker, the job of the queue <c>exports</c>, BLK-F1-030 part 30d). The signer signs with
    /// <c>Exports:Signing:ActiveKey</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <param name="environment">The environment of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The vault is not configured outside Development, or its URI is not the https URI of a Key Vault.</exception>
    public static IServiceCollection AddJornadaManifestSigning(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddJornadaManifestKeys(configuration, environment);
        services.TryAddSingleton<IManifestSigner>(static provider => provider.GetRequiredService<ManifestKeys>());
        return services;
    }

    /// <summary>The vault of the keys, or null for the local keys, which only Development has.</summary>
    /// <exception cref="InvalidOperationException">The vault is not configured outside Development, or its URI is not the https URI of a Key Vault.</exception>
    internal static Uri? SigningVault(IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration[KeyVaultUriKey] is { Length: > 0 } value)
        {
            // The same rule as Encryption:KeyVaultUri: the root of a vault, so a key name never becomes another path of it.
            var valid = Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && uri.AbsolutePath == "/"
                && uri.Query.Length == 0
                && uri.Fragment.Length == 0
                && uri.UserInfo.Length == 0;
            return valid
                ? uri
                : throw new InvalidOperationException($"{KeyVaultUriKey} must be the https URI of a Key Vault, without a path (https://<name>.vault.azure.net/).");
        }

        return environment.IsDevelopment()
            ? null
            : throw new InvalidOperationException(
                $"{KeyVaultUriKey} is not configured: outside Development the keys that sign the manifests of the evidence packages live in Key Vault "
                + "(05 §5.7), and there are no local keys to fall back on.");
    }
}
