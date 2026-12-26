using Azure.Identity;
using Azure.Storage.Blobs;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>The CSV files of the imports (05 §13.5, D57): where the API writes what <c>POST /imports</c> receives (BLK-F1-009 part 9f-2a).</summary>
public static class ImportsServiceCollectionExtensions
{
    /// <summary>The configuration key with the https URI of the container <c>imports</c> (Bicep: <c>Imports__ContainerUri</c>).</summary>
    public const string ContainerUriKey = "Imports:ContainerUri";

    /// <summary>
    /// Registers the store of the files of the imports in the container of <see cref="ContainerUriKey"/>, entered with the identity of the app
    /// (<c>AZURE_CLIENT_ID</c>, the account has no shared keys), one per scope, of its tenant. Without that key (Development, the tests) there is no store
    /// and <c>POST /imports</c> answers 503 <c>ServiceUnavailable</c>, before it reserves or reads anything.
    /// </summary>
    /// <param name="services">The service collection, after <c>AddJornadaPersistence</c> (the tenant of the scope).</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The key is not the https URI of a container.</exception>
    public static IServiceCollection AddJornadaImportFiles(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (BlobContainerUris.From(configuration, ContainerUriKey, "imports") is { } uri)
        {
            var identity = configuration[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            var container = new BlobContainerClient(uri, new ManagedIdentityCredential(identity));
            services.TryAddScoped<IImportBlobStore>(provider => new BlobImportStore(container, provider.GetRequiredService<ITenantContext>()));
        }

        return services;
    }
}
