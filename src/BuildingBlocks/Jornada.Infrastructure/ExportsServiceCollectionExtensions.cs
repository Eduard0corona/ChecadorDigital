using Azure.Identity;
using Azure.Storage.Blobs;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>The files of the exports (05 §11.4, §13.5): where the worker writes what an export generates (BLK-F1-029 part 29g-2).</summary>
public static class ExportsServiceCollectionExtensions
{
    /// <summary>The configuration key with the https URI of the container <c>exports</c> (Bicep: <c>Exports__ContainerUri</c>).</summary>
    public const string ContainerUriKey = "Exports:ContainerUri";

    /// <summary>
    /// Registers the store of the files of the exports in the container of <see cref="ContainerUriKey"/>, entered with the identity of the app
    /// (<c>AZURE_CLIENT_ID</c>, the account has no shared keys), one per scope, of its tenant. Without that key (Development, the tests) there is no store:
    /// the generation of the exports is not registered, and an export waits in the queue (part 29g-3).
    /// </summary>
    /// <param name="services">The service collection, after <c>AddJornadaPersistence</c> (the tenant of the scope).</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The key is not the https URI of a container.</exception>
    public static IServiceCollection AddJornadaExportFiles(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (BlobContainerUris.From(configuration, ContainerUriKey, "exports") is { } uri)
        {
            var identity = configuration[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            var container = new BlobContainerClient(uri, new ManagedIdentityCredential(identity));
            services.TryAddScoped<IExportBlobStore>(provider => new BlobExportStore(container, provider.GetRequiredService<ITenantContext>()));
        }

        return services;
    }
}
