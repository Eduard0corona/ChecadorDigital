using System.Diagnostics;

namespace Jornada.Api.Http;

/// <summary>
/// The request identifier shown to the client for support (05 §16): the W3C trace id of the request, the same value that
/// <c>traceId</c> carries in every Problem Details and that the telemetry of the request is filed under.
/// SUPUESTO: it is the 32-hex trace id, not the whole <c>traceparent</c> that the example of 07 §1.3 shows. A single short value
/// is what a worker can read out to support, and it is the key Application Insights uses to find the request.
/// PREGUNTA ABIERTA: if the owner prefers the full <c>traceparent</c> in <c>traceId</c>, change <see cref="Compute"/> only.
/// </summary>
public static class RequestIds
{
    /// <summary>Name of the response header that returns the request id to the client.</summary>
    public const string HeaderName = "X-Request-Id";

    private const string ItemKey = "Jornada.RequestId";

    /// <summary>Returns the request id, computing it on first use and keeping it for the rest of the request.</summary>
    public static string Of(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Items.TryGetValue(ItemKey, out var existing) && existing is string id)
        {
            return id;
        }

        id = Compute(context);
        context.Items[ItemKey] = id;
        return id;
    }

    /// <summary>Writes <see cref="HeaderName"/> on the response (replacing any value already there).</summary>
    public static void Stamp(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Headers[HeaderName] = Of(context);
    }

    private static string Compute(HttpContext context)
    {
        // A client-sent X-Request-Id is deliberately ignored, and so is any value that is not a trace id. The id is the trace id of the
        // request activity: ASP.NET Core generates it, unless the caller propagates a valid W3C traceparent, in which case that trace
        // id is adopted (the caller already knows it, and it keeps the request correlated across services).
        // Without a W3C activity (no listener) the Kestrel connection-scoped identifier is the best available fallback.
        return Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity
            ? activity.TraceId.ToHexString()
            : context.TraceIdentifier;
    }
}
