using Azure.Identity;
using Azure.Storage.Blobs;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>The daily anchors in the WORM account (05 §5.6, ADR-003, SEC-007; BLK-F1-015 part 15c).</summary>
public static class AnchorsServiceCollectionExtensions
{
    /// <summary>The configuration key with the https URI of the container <c>anchors</c> of the WORM account (Bicep: <c>Anchors__ContainerUri</c>).</summary>
    public const string ContainerUriKey = "Anchors:ContainerUri";

    /// <summary>
    /// Registers the store of the daily anchors in the container of <see cref="ContainerUriKey"/>, entered with the identity of the app (<c>AZURE_CLIENT_ID</c>,
    /// the account has no shared keys), one per scope, of its tenant, and the reader of the published root of the platform (<see cref="IPlatformAnchorReader"/>,
    /// BLK-F1-031 part 31g-2), which has no tenant. Without that key (Development, the tests) there is neither.
    /// </summary>
    /// <param name="services">The service collection, after <c>AddJornadaPersistence</c> (the tenant of the scope).</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The key is not the https URI of the container <c>anchors</c>: the paths kept in SQL start with its name.</exception>
    public static IServiceCollection AddJornadaAnchorStore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (BlobContainerUris.From(configuration, ContainerUriKey, AnchorBlobPaths.Container) is { } uri)
        {
            if (uri.Segments[1] != AnchorBlobPaths.Container)
            {
                throw new InvalidOperationException(
                    $"{ContainerUriKey} must be the https URI of the container {AnchorBlobPaths.Container} (https://<account>.blob.core.windows.net/{AnchorBlobPaths.Container}).");
            }

            var identity = configuration[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            var container = new BlobContainerClient(uri, new ManagedIdentityCredential(identity));
            services.TryAddScoped<IAnchorBlobStore>(provider => new BlobAnchorStore(container, provider.GetRequiredService<ITenantContext>()));
            services.TryAddSingleton(new AnchorContainer(container));
            services.TryAddSingleton<IPlatformAnchorReader>(static provider => new BlobPlatformAnchorStore(provider.GetRequiredService<AnchorContainer>().Client));
        }

        return services;
    }

    /// <summary>
    /// Registers the store of the root of the platform that writes (<see cref="IPlatformAnchorStore"/>, BLK-F1-031 part 31g-2) over the container that
    /// <see cref="AddJornadaAnchorStore"/> registered: only the worker, whose identity writes the container, calls it. Without that container (Development,
    /// the tests) it registers nothing.
    /// </summary>
    /// <param name="services">The service collection, after <see cref="AddJornadaAnchorStore"/>.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaPlatformAnchorStore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(static descriptor => descriptor.ServiceType == typeof(AnchorContainer)))
        {
            services.TryAddSingleton<IPlatformAnchorStore>(static provider => new BlobPlatformAnchorStore(provider.GetRequiredService<AnchorContainer>().Client));
        }

        return services;
    }
}
