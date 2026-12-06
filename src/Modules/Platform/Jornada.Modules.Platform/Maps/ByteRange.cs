using System.Globalization;
using System.Text.RegularExpressions;

namespace Jornada.Modules.Platform.Maps;

/// <summary>
/// The one range of bytes of a <c>Range</c> header (RFC 9110 §14.1.2) that the map asks the archive PMTiles for (ADR-022): <c>bytes=first-last</c>,
/// <c>bytes=first-</c> (to the end) or <c>bytes=-length</c> (the last bytes). A header with another unit, with several ranges or with blanks is not one:
/// the API serves no whole archive and no multipart answer.
/// </summary>
/// <param name="First">The first byte; null for the last <paramref name="Last"/> bytes.</param>
/// <param name="Last">The last byte (included); with no <paramref name="First"/>, how many bytes from the end; null for every byte to the end.</param>
internal sealed partial record ByteRange(long? First, long? Last)
{
    /// <summary>
    /// The range of a <c>Range</c> header, or null when it is not one range of bytes: missing, another unit, several ranges, digits that are not ASCII, a
    /// first byte after the last one, or a suffix of no bytes.
    /// </summary>
    public static ByteRange? Parse(string? header)
    {
        if (header is null || Spec().Match(header) is not { Success: true } match)
        {
            return null;
        }

        long? first = match.Groups["first"].Success ? long.Parse(match.Groups["first"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : null;
        long? last = match.Groups["last"].Success ? long.Parse(match.Groups["last"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : null;
        return (first, last) switch
        {
            (null, null) => null,
            (null, 0) => null,
            ({ } from, { } to) when from > to => null,
            _ => new ByteRange(first, last),
        };
    }

    /// <summary>How many bytes it asks for when it names its first and its last byte; null when that depends on the size of the blob.</summary>
    public long? ClosedLength => First is { } first && Last is { } last ? last - first + 1 : null;

    /// <summary>
    /// The offset and the length of the range in a blob of <paramref name="total"/> bytes (RFC 9110 §14.1.2): a last byte after the end stops at the end,
    /// a suffix longer than the blob is the whole blob. Null when the range is not satisfiable (it starts at the end or after it, or the blob is empty).
    /// </summary>
    public (long Offset, long Length)? Within(long total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        if (First is not { } first)
        {
            var suffix = Math.Min(Last!.Value, total);
            return suffix == 0 ? null : (total - suffix, suffix);
        }

        if (first >= total)
        {
            return null;
        }

        var end = Last is { } last ? Math.Min(last, total - 1) : total - 1;
        return (first, end - first + 1);
    }

    // At most 15 digits per number (under 10^15 bytes), so the parse never overflows a long.
    [GeneratedRegex(@"\Abytes=(?<first>[0-9]{1,15})?-(?<last>[0-9]{1,15})?\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Spec();
}
