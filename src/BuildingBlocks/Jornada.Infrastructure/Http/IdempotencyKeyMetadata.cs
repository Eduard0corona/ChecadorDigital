using Microsoft.AspNetCore.Builder;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// Endpoint metadata: the POST takes an <c>Idempotency-Key</c> (07 §1.4). Here, with the rest of the HTTP adapter, so that the endpoints of a module declare
/// it; the middleware of <c>Jornada.Api</c> reads it. <see cref="Required"/> for the POSTs that create resources (201/202: without the header,
/// 428 <c>IdempotencyKeyRequired</c>); recommended, not required, for the transition actions (<c>/approve</c>, <c>/accept</c>…).
/// </summary>
/// <param name="Required">Whether a request without the header is refused.</param>
public sealed record IdempotencyKeyMetadata(bool Required);

/// <summary>Conventions to declare the <c>Idempotency-Key</c> of an endpoint (07 §1.4).</summary>
public static class IdempotencyEndpointConventions
{
    /// <summary>A POST that creates a resource: the header is mandatory.</summary>
    public static TBuilder RequireIdempotencyKey<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new IdempotencyKeyMetadata(Required: true));
    }

    /// <summary>A transition action: the header is honored when present.</summary>
    public static TBuilder AcceptIdempotencyKey<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new IdempotencyKeyMetadata(Required: false));
    }
}
