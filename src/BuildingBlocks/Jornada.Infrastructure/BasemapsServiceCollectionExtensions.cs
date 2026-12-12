using Azure.Identity;
using Azure.Storage.Blobs;
using Jornada.Infrastructure.Basemaps;
using Jornada.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The base maps that operation publishes (05 §13.5): the store the worker reads the municipalities of INEGI from (BLK-F1-010 part 10c-3) and the API
/// serves the map of the web from (ADR-022, part 10f-1).
/// </summary>
public static class BasemapsServiceCollectionExtensions
{
    /// <summary>The configuration key with the https URI of the container <c>basemaps</c> (Bicep: <c>Basemaps__ContainerUri</c>).</summary>
    public const string ContainerUriKey = "Basemaps:ContainerUri";

    /// <summary>
    /// Registers the store of the base maps in the container of <see cref="ContainerUriKey"/>, entered with the identity of the app (<c>AZURE_CLIENT_ID</c>, the
    /// account has no shared keys). Without that key (Development, the tests) there is no store: the jobs that read it are not registered, and
    /// the map of the API answers 404.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The key is not the https URI of a container.</exception>
    public static IServiceCollection AddJornadaBasemaps(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (BlobContainerUris.From(configuration, ContainerUriKey, "basemaps") is { } container)
        {
            var identity = configuration[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            services.TryAddSingleton<IBasemapStore>(new BlobBasemapStore(new BlobContainerClient(container, new ManagedIdentityCredential(identity))));
        }

        return services;
    }
}
