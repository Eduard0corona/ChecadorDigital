using System.Buffers;
using System.Buffers.Text;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// Base64url without padding (RFC 4648 §5) in the one form an encoder writes (05 §5.3, ADR-021 §1): the alphabet <c>A–Z a–z 0–9 - _</c> only, no <c>=</c>,
/// no whitespace, no length that leaves a lone symbol, and no stray bits in the last symbol, so one byte string has one text. The decoder of the BCL is more
/// lenient (it skips whitespace and takes a trailing <c>=</c>), so the text is checked here and then encoded back.
/// </summary>
internal static class StrictBase64Url
{
    /// <summary>The bytes of <paramref name="text"/>; null unless it is their strict base64url and they are at most <paramref name="maxBytes"/>.</summary>
    public static byte[]? Decode(string? text, int maxBytes)
    {
        if (string.IsNullOrEmpty(text) || text.Length % 4 == 1 || text.Length > Base64Url.GetEncodedLength(maxBytes))
        {
            return null;
        }

        foreach (var symbol in text)
        {
            if (!(char.IsAsciiLetterOrDigit(symbol) || symbol is '-' or '_'))
            {
                return null;
            }
        }

        var bytes = new byte[Base64Url.GetMaxDecodedLength(text.Length)];
        if (Base64Url.DecodeFromChars(text, bytes, out var consumed, out var written) != OperationStatus.Done || consumed != text.Length)
        {
            return null;
        }

        var decoded = bytes[..written];
        return string.Equals(Base64Url.EncodeToString(decoded), text, StringComparison.Ordinal) ? decoded : null;
    }
}
