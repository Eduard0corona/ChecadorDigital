using Microsoft.Extensions.Configuration;

namespace Jornada.Infrastructure.Storage;

/// <summary>The https URI of a container of Blob Storage in the configuration (Bicep: <c>Tzdb__ContainerUri</c>, <c>Basemaps__ContainerUri</c>).</summary>
internal static class BlobContainerUris
{
    /// <summary>The URI of <paramref name="key"/>, or null without one (Development, the tests).</summary>
    /// <param name="configuration">The configuration of the host.</param>
    /// <param name="key">The key (<c>Tzdb:ContainerUri</c>).</param>
    /// <param name="container">The name of the container, for the message of a wrong value.</param>
    /// <exception cref="InvalidOperationException">The value is not the https URI of a container: no query (a SAS), no fragment, no user and one segment.</exception>
    public static Uri? From(IConfiguration configuration, string key, string container)
    {
        if (configuration[key] is not { Length: > 0 } text)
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
            : throw new InvalidOperationException($"{key} must be the https URI of a Blob container (https://<account>.blob.core.windows.net/{container}).");
    }
}
