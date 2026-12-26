using Azure.Identity;
using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the envelope encryption of the sensitive columns and of the blobs (ADR-004, 06 §6). Lives in the DI namespace so the hosts find it without extra usings.</summary>
public static class EncryptionServiceCollectionExtensions
{
    /// <summary>The URI of the Key Vault that keeps the KEK of every tenant (<c>Encryption__KeyVaultUri</c> in App Service, from Bicep).</summary>
    public const string KeyVaultUriKey = "Encryption:KeyVaultUri";

    /// <summary>
    /// Only in Development: the root key of the local KEKs, 32 bytes in base64, kept in the user secrets of the developer so that the data of a local database
    /// survives a restart. Without it the root key is random and dies with the process.
    /// </summary>
    public const string LocalRootKeyKey = "Encryption:LocalRootKey";

    /// <summary>The client id of the user-assigned managed identity of the app (App Service, BLK-F0-008); without it, the system-assigned one.</summary>
    public const string ManagedIdentityClientIdKey = "AZURE_CLIENT_ID";

    /// <summary>
    /// Registers <see cref="IFieldEncryptor"/> and <see cref="IObjectEncryptor"/> (the CEK of each blob) with their key ring. The KEK of each tenant lives in the Key Vault of <see cref="KeyVaultUriKey"/>, reached with the
    /// managed identity of the host; without that setting, only Development uses local KEKs (<see cref="LocalRootKeyKey"/>), and any other environment fails
    /// here, at start-up, instead of encrypting with a key that is not in the vault. The data keys are kept by the Compliance module
    /// (<see cref="ITenantDataKeyStore"/>, <c>compl.TenantDataKey</c>), which the host registers with the modules.
    /// </summary>
    /// <param name="services">The service collection (after <c>AddJornadaPersistence</c>).</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <param name="environment">The environment of the host.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaEncryption(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddJornadaTime(); // the year of the data key of new values (idempotent: TryAdd)
        services.TryAddSingleton<ITenantContext, AmbientTenantContext>();
        services.TryAddSingleton(KeyEncryptionKeys(configuration, environment));
        services.TryAddSingleton<IKeyRing, KeyRing>();
        services.TryAddSingleton<IFieldEncryptor, FieldEncryptor>();
        services.TryAddSingleton<IObjectEncryptor, ObjectEncryptor>(); // the blobs (BLK-F1-023 part 23b); nothing resolves it until part 23c
        return services;
    }

    internal static IKeyEncryptionKeys KeyEncryptionKeys(IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration[KeyVaultUriKey] is { Length: > 0 } vault)
        {
            var valid = Uri.TryCreate(vault, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && uri.AbsolutePath == "/"
                && uri.Query.Length == 0
                && uri.Fragment.Length == 0
                && uri.UserInfo.Length == 0;
            if (!valid)
            {
                throw new InvalidOperationException($"{KeyVaultUriKey} must be the https URI of a Key Vault, without a path (https://<name>.vault.azure.net/).");
            }

            var identity = configuration[ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            return new KeyVaultKeyEncryptionKeys(uri!, new ManagedIdentityCredential(identity));
        }

        if (environment.IsDevelopment())
        {
            return new LocalKeyEncryptionKeys(LocalRootKey(configuration));
        }

        throw new InvalidOperationException(
            $"{KeyVaultUriKey} is not configured: outside Development the KEK of every tenant lives in Key Vault (ADR-004), and there are no local keys to fall back on.");
    }

    private static byte[]? LocalRootKey(IConfiguration configuration)
    {
        if (configuration[LocalRootKeyKey] is not { Length: > 0 } value)
        {
            return null;
        }

        var key = new byte[LocalKeyEncryptionKeys.RootKeySize];
        return Convert.TryFromBase64String(value, key, out var written) && written == key.Length
            ? key
            : throw new InvalidOperationException($"{LocalRootKeyKey} must be {LocalKeyEncryptionKeys.RootKeySize} bytes in base64.");
    }
}
