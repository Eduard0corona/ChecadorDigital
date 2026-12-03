using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// The cursor of a page ordered by name (or by number): the name and the id of its last row, and a fingerprint of the filters of the query, as base64url.
/// It says nothing the page did not already show. A cursor that does not decode, or that comes from a query with other filters, is a validation error
/// (07 §1.5: "cambiar filtros con un cursor viejo → 400"). The lists of the structure (BLK-F1-002) and of the tenants of the platform (part 2f) share it.
/// </summary>
/// <remarks>
/// SUPUESTO: the cursor is not signed with an HMAC of the server (07 §1.5). The API has no key of its own for it yet (Key Vault, or Data Protection with
/// persisted keys). A cursor made by hand reaches nothing the query does not already allow: the tenant filter, row-level security and the scope apply
/// to every page, and the name and id only say where the page starts.
/// </remarks>
/// <param name="Name">The name (or number) of the last row of the page.</param>
/// <param name="Id">The id of the last row of the page, which breaks ties between equal names.</param>
public sealed record NameCursor(string Name, Guid Id)
{
    /// <summary>The smallest page.</summary>
    public const int MinLimit = 1;

    /// <summary>The largest page (07 §1.5).</summary>
    public const int MaxLimit = 200;

    /// <summary>The page without a <c>limit</c> (07 §1.5).</summary>
    public const int DefaultLimit = 50;

    /// <summary>The longest name a list is ordered by (the legal name of an employer, nvarchar(254) in 06 §10.1).</summary>
    public const int MaxNameLength = 254;

    private const int MaxLength = 1024;

    // The id in 32 hexadecimal digits, a dot, the fingerprint in 11 characters of base64url (8 bytes), a dot, then the name.
    private const int IdLength = 32;
    private const int FingerprintLength = 11;

    /// <summary>The cursor as base64url, bound to the <paramref name="filters"/> of its query.</summary>
    public string Encode(string filters) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(Id.ToString("N", CultureInfo.InvariantCulture) + "." + Fingerprint(filters) + "." + Name));

    /// <summary>The cursor, or null when it does not decode or was given by a query with other <paramref name="filters"/>.</summary>
    public static NameCursor? Decode(string? cursor, string filters)
    {
        if (cursor is null || cursor.Length is 0 or > MaxLength || !Base64Url.IsValid(cursor))
        {
            return null;
        }

        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(Base64Url.DecodeFromChars(cursor));
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        const int nameStart = IdLength + 1 + FingerprintLength + 1;
        return text.Length >= nameStart
            && text[IdLength] == '.'
            && text[nameStart - 1] == '.'
            && Guid.TryParseExact(text[..IdLength], "N", out var id)
            && text.AsSpan(IdLength + 1, FingerprintLength).SequenceEqual(Fingerprint(filters))
            && text.Length - nameStart <= MaxNameLength
            ? new NameCursor(text[nameStart..], id)
            : null;
    }

    /// <summary>The first 8 bytes of the SHA-256 of the filters, in base64url: enough to tell one query from another, never to hide anything.</summary>
    private static string Fingerprint(string filters) => Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(filters)).AsSpan(0, 8));
}
