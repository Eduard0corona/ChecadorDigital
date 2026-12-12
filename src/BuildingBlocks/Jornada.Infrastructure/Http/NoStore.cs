using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// Endpoint metadata of an answer that no cache may keep (<c>Cache-Control: no-store</c>, RFC 9111 §5.2.2.5): the time of the server (07 §3,
/// <c>GET /time</c>), which from a cache would give a client an instant of the past as the time of now. The contract declares the header on the 2xx of
/// the operation (NoStoreOperationTransformer of <c>Jornada.Api</c>).
/// </summary>
public sealed class NoStoreMetadata
{
    /// <summary>The value of the header.</summary>
    public const string CacheControl = "no-store";
}

/// <summary>Marks an endpoint whose answers no cache may keep.</summary>
public static class NoStoreEndpoints
{
    /// <summary>Every answer of the endpoint carries <c>Cache-Control: no-store</c>, set before its handler runs.</summary>
    public static RouteHandlerBuilder NoStore(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new NoStoreMetadata()).AddEndpointFilter(static (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = NoStoreMetadata.CacheControl;
            return next(context);
        });
    }
}
