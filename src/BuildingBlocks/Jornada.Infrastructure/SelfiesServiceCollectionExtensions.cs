using Azure.Identity;
using Azure.Storage.Blobs;
using Jornada.Application;
using Jornada.Infrastructure.Selfies;
using Jornada.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>The encrypted selfies in the container <c>selfies</c> (05 §7.5, §13.5; BLK-F1-023 part 23b).</summary>
public static class SelfiesServiceCollectionExtensions
{
    /// <summary>The configuration key with the https URI of the container <c>selfies</c> (Bicep, when part 23c sets it: <c>Selfies__ContainerUri</c>).</summary>
    public const string ContainerUriKey = "Selfies:ContainerUri";

    /// <summary>
    /// Registers the store of the selfies in the container of <see cref="ContainerUriKey"/>, entered with the identity of the app (<c>AZURE_CLIENT_ID</c>, the
    /// account has no shared keys), one per scope, of its tenant. Without that key (Development, the tests, and every host until part 23c) there is no store.
    /// No host calls it yet: nothing reads or writes a selfie before part 23c.
    /// </summary>
    /// <param name="services">The service collection, after <c>AddJornadaPersistence</c> (the tenant of the scope).</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The key is not the https URI of the container <c>selfies</c>: the paths kept in SQL start with its name.</exception>
    public static IServiceCollection AddJornadaSelfieStore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (BlobContainerUris.From(configuration, ContainerUriKey, SelfieBlobs.Container) is { } uri)
        {
            if (uri.Segments[1] != SelfieBlobs.Container)
            {
                throw new InvalidOperationException(
                    $"{ContainerUriKey} must be the https URI of the container {SelfieBlobs.Container} (https://<account>.blob.core.windows.net/{SelfieBlobs.Container}).");
            }

            var identity = configuration[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            var container = new BlobContainerClient(uri, new ManagedIdentityCredential(identity));
            services.TryAddScoped<ISelfieBlobStore>(provider => new BlobSelfieStore(container, provider.GetRequiredService<ITenantContext>()));
        }

        return services;
    }
}
