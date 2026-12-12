using Microsoft.AspNetCore.Builder;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// Endpoint metadata: the operation needs a recent authentication (05 §8.3; 07 §2.2 lists them: exports, sensitive data, geofences, verification rules,
/// roles, retention…). Here, with the rest of the HTTP adapter, so that the endpoints of a module declare it; the middleware of <c>Jornada.Api</c> reads it
/// and answers 401 <c>ReauthenticationRequired</c> when the authentication of the person is older than the window.
/// </summary>
public sealed class RecentAuthenticationMetadata
{
    /// <summary>The only instance: the metadata carries no value.</summary>
    public static readonly RecentAuthenticationMetadata Instance = new();

    private RecentAuthenticationMetadata()
    {
    }
}

/// <summary>Conventions to declare that an endpoint needs a recent authentication (05 §8.3).</summary>
public static class RecentAuthenticationConventions
{
    /// <summary>The operation runs only for a person who authenticated within the window of 05 §8.3 (10 minutes).</summary>
    public static TBuilder RequireRecentAuthentication<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(RecentAuthenticationMetadata.Instance);
    }
}
