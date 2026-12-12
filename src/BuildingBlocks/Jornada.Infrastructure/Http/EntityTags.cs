using System.Buffers.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// Endpoint metadata of the optimistic concurrency of 07 §1.6: the response carries the <c>ETag</c> of the resource (its <c>RowVersion</c>, 06 §1.4) and,
/// with <see cref="RequiresIfMatch"/>, the request must send it back in <c>If-Match</c> (a <c>PUT</c> or a transition of a resource of configuration).
/// Without the header the middleware of <c>Jornada.Api</c> answers 428 <c>PreconditionRequired</c>; with a version that is no longer the current one the
/// handler answers 412 <c>ConcurrencyConflict</c>.
/// </summary>
/// <param name="RequiresIfMatch">Whether the request must carry <c>If-Match</c>.</param>
public sealed record EntityTagMetadata(bool RequiresIfMatch);

/// <summary>The <c>ETag</c> of a mutable entity and its <c>If-Match</c> (07 §1.6): <c>"&lt;RowVersion in base64url&gt;"</c>, a strong tag.</summary>
public static class EntityTags
{
    /// <summary>The request header.</summary>
    public const string IfMatchHeader = "If-Match";

    /// <summary>The length of a <c>rowversion</c> of SQL Server.</summary>
    private const int VersionLength = 8;

    /// <summary>The <c>ETag</c> of a version.</summary>
    public static string Format(byte[] version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return "\"" + Base64Url.EncodeToString(version) + "\"";
    }

    /// <summary>
    /// The version an <c>If-Match</c> names, or null when it names none of ours: a weak tag (<c>W/</c>, never equal under the strong comparison that
    /// <c>If-Match</c> uses), a list, <c>*</c> (any version, which would defeat the check) or anything that is not one of the tags this API hands out.
    /// A null is then refused as a version that is not the current one (412).
    /// </summary>
    public static byte[]? Parse(string? ifMatch)
    {
        var value = ifMatch?.Trim();
        if (value is not { Length: > 2 } || value[0] != '"' || value[^1] != '"')
        {
            return null;
        }

        var encoded = value[1..^1];
        if (encoded.Length > 16 || !Base64Url.IsValid(encoded, out var length) || length != VersionLength)
        {
            return null;
        }

        return Base64Url.DecodeFromChars(encoded);
    }

    /// <summary>Writes the <c>ETag</c> of a version on the response.</summary>
    public static void Set(HttpResponse response, byte[] version)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = Format(version);
    }

    /// <summary>The response carries the <c>ETag</c> of the resource (a <c>GET</c> of one resource, or the creation that returns it).</summary>
    public static TBuilder ReturnsEntityTag<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new EntityTagMetadata(RequiresIfMatch: false));
    }

    /// <summary>A change of a resource of configuration: the request must carry <c>If-Match</c>, and the response carries the new <c>ETag</c>.</summary>
    public static TBuilder RequireIfMatch<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new EntityTagMetadata(RequiresIfMatch: true));
    }
}
