using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>
/// The readable folio of a punch (06 ENT-Punch <c>Folio</c>, RF-MAR-012): <c>J-XXXXX-XXXXX</c>, the first 50 bits of SHA-256 of its id in Crockford's base32,
/// most significant first. Not unique (a collision of 50 bits is improbable and the date tells two apart, 06), and it reveals nothing of the punch.
/// <c>SUPUESTO:</c> the hash covers the 16 bytes of the id in the order of RFC 9562 (big-endian, as its text reads), not the order of
/// <see cref="Guid.ToByteArray()"/>; 06 does not say which, and this is the one another language reproduces from the text of the id.
/// </summary>
internal static class Folio
{
    /// <summary>The length of a folio (06: vc(13)).</summary>
    public const int Length = 13;

    /// <summary>Its prefix: a punch of Jornada.</summary>
    public const string Prefix = "J-";

    private const int Characters = 10;

    private const int GroupLength = 5;

    // Crockford's base32: digits and capitals without I, L, O and U, which read like 1, 0 or a word (the alphabet of the receipt and of the short code of a tenant).
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>The folio of the punch <paramref name="punchId"/>.</summary>
    public static string Of(Guid punchId)
    {
        Span<byte> id = stackalloc byte[16];
        if (!punchId.TryWriteBytes(id, bigEndian: true, out _))
        {
            throw new InvalidOperationException("A Guid always fits in 16 bytes.");
        }

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(id, hash);

        // The first 7 bytes hold the 50 bits (56 bits, the last 6 dropped).
        ulong bits = 0;
        for (var index = 0; index < 7; index++)
        {
            bits = (bits << 8) | hash[index];
        }

        bits >>= 56 - (Characters * 5);
        Span<char> characters = stackalloc char[Characters];
        for (var index = Characters - 1; index >= 0; index--)
        {
            characters[index] = Crockford[(int)(bits & 0b1_1111)];
            bits >>= 5;
        }

        return string.Concat(Prefix, characters[..GroupLength], "-", characters[GroupLength..]);
    }

    /// <summary>
    /// A folio as a person writes it, in its canonical form: with or without its prefix and hyphens, in any case, with spaces, and with the letters
    /// Crockford reads as digits (<c>O</c> as 0; <c>I</c> and <c>L</c> as 1). False for anything else, and for a text with the prefix <c>J-</c> and
    /// fewer than 10 characters after it.
    /// </summary>
    public static bool TryNormalize(string? text, [NotNullWhen(true)] out string? folio)
    {
        folio = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 32)
        {
            return false;
        }

        // A text that starts with the prefix must have the 10 characters after it: "J-9P273-X01W" is a folio cut short, not "J9P273X01W".
        var trimmed = text.AsSpan().Trim();
        var prefixed = trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        var rest = prefixed ? trimmed[Prefix.Length..] : trimmed;
        Span<char> compact = stackalloc char[rest.Length];
        var length = 0;
        foreach (var raw in rest)
        {
            if (raw is '-' or ' ')
            {
                continue;
            }

            compact[length++] = char.ToUpperInvariant(raw);
        }

        var body = compact[..length];
        if (!prefixed && body.Length == Characters + 1 && body[0] == 'J')
        {
            body = body[1..];
        }

        if (body.Length != Characters)
        {
            return false;
        }

        Span<char> canonical = stackalloc char[Characters];
        for (var index = 0; index < Characters; index++)
        {
            var character = body[index] switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                var other => other,
            };
            if (!Crockford.Contains(character, StringComparison.Ordinal))
            {
                return false;
            }

            canonical[index] = character;
        }

        folio = string.Concat(Prefix, canonical[..GroupLength], "-", canonical[GroupLength..]);
        return true;
    }
}
