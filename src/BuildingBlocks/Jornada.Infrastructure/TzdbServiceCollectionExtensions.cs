using System.Net;
using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Jornada.Infrastructure.TimeZones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The tzdb that can be updated without a deployment (05 §12, ADR-015, RNF-010): the store of the published versions, which every host reads when it starts
/// (<see cref="TzdbStartup"/>), and the weekly <see cref="TzdbUpdateJob"/> of the worker that publishes them.
/// </summary>
public static class TzdbServiceCollectionExtensions
{
    /// <summary>The configuration key with the https URI of the container <c>tzdb</c> (Bicep: <c>Tzdb__ContainerUri</c>).</summary>
    public const string ContainerUriKey = "Tzdb:ContainerUri";

    /// <summary>
    /// Registers the store of the tzdb in the container of <see cref="ContainerUriKey"/>, entered with the identity of the app (<c>AZURE_CLIENT_ID</c>, the
    /// account has no shared keys). Without that key (Development, the tests) there is no store and the hosts use the embedded tzdb.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    /// <exception cref="InvalidOperationException">The key is not the https URI of a container.</exception>
    public static IServiceCollection AddJornadaTzdb(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddJornadaTime();
        if (ContainerUri(configuration) is { } container)
        {
            var identity = configuration[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
                ? ManagedIdentityId.FromUserAssignedClientId(clientId)
                : ManagedIdentityId.SystemAssigned;
            services.TryAddSingleton<ITzdbStore>(new BlobTzdbStore(new BlobContainerClient(container, new ManagedIdentityCredential(identity))));
        }

        return services;
    }

    /// <summary>
    /// Registers the weekly <see cref="TzdbUpdateJob"/> of the worker (05 §9.2), with its client of nodatime.org: no redirects, a timeout and a size limit.
    /// Only with a store (<see cref="AddJornadaTzdb"/> with <see cref="ContainerUriKey"/>): without one there is nowhere to publish, and nothing is registered.
    /// </summary>
    /// <param name="services">The service collection, after <see cref="AddJornadaTzdb"/> and <c>AddJornadaJobServer</c>.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaTzdbUpdates(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(ITzdbStore)))
        {
            return services;
        }

        services
            .AddHttpClient<TzdbUpdateJob>(static client =>
            {
                client.BaseAddress = TzdbUpdateJob.Origin;
                client.Timeout = TimeSpan.FromMinutes(1);
                client.MaxResponseContentBufferSize = TzdbFiles.MaxSize;
            })
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.None,
            });
        services.AddHostedService<TzdbUpdateSchedule>();
        return services;
    }

    internal static Uri? ContainerUri(IConfiguration configuration)
    {
        if (configuration[ContainerUriKey] is not { Length: > 0 } text)
        {
            return null;
        }

        var valid = Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Segments is ["/", { Length: > 0 }]
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0
            && uri.UserInfo.Length == 0;
        return valid
            ? uri
            : throw new InvalidOperationException($"{ContainerUriKey} must be the https URI of a Blob container (https://<account>.blob.core.windows.net/tzdb).");
    }
}
