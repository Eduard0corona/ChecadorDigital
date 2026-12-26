using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;

namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>
/// Strict base64url (RFC 4648 section 5) without padding: the only binary encoding the contract allows (05 section 5.3).
/// </summary>
/// <remarks>
/// The BCL decoder is more lenient than the contract (on .NET 10 it ignores whitespace and tolerates one trailing '='), so the
/// alphabet is checked here, and the canonical form is enforced by re-encoding: a different string that decodes to the same
/// bytes (non-zero unused trailing bits) is rejected too. That closes signature malleability at the text layer even on a
/// decoder that ignores those bits.
/// </remarks>
public static class Base64UrlStrict
{
    /// <summary>Decodes <paramref name="text"/>; false for null, padding, whitespace, the standard alphabet or non-canonical text.</summary>
    public static bool TryDecode(string? text, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;
        if (text is null)
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!IsUrlSafeAlphabet(c))
            {
                return false;
            }
        }

        // A single trailing symbol carries only 6 bits: never a whole byte.
        if (text.Length % 4 == 1)
        {
            return false;
        }

        byte[] decoded;
        try
        {
            decoded = Base64Url.DecodeFromChars(text);
        }
        catch (FormatException)
        {
            return false;
        }

        if (!string.Equals(Base64Url.EncodeToString(decoded), text, StringComparison.Ordinal))
        {
            return false;
        }

        bytes = decoded;
        return true;
    }

    /// <summary>Encodes without padding.</summary>
    public static string Encode(ReadOnlySpan<byte> data) => Base64Url.EncodeToString(data);

    private static bool IsUrlSafeAlphabet(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_';
}
