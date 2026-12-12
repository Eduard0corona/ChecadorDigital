using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;

namespace Jornada.Modules.Platform.Anonymizers;

/// <summary>A range of <c>plat.AnonymizerNetwork</c>: its family, its first and last address as numbers, and the autonomous system that announces it.</summary>
/// <param name="Family">4 or 6 (<see cref="AnonymizerFamilies"/>).</param>
/// <param name="Start">The first address, as an unsigned number.</param>
/// <param name="End">The last address, as an unsigned number; never before <paramref name="Start"/>.</param>
/// <param name="Asn">The autonomous system.</param>
internal sealed record AnonymizerRange(byte Family, UInt128 Start, UInt128 End, long Asn)
{
    /// <summary>The first address in network order: 4 bytes for IPv4, 16 for IPv6 (<c>RangeStart</c>).</summary>
    public byte[] StartBytes => Bytes(Family, Start);

    /// <summary>The last address in network order (<c>RangeEnd</c>).</summary>
    public byte[] EndBytes => Bytes(Family, End);

    private static byte[] Bytes(byte family, UInt128 value)
    {
        if (family == AnonymizerFamilies.IPv4)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
            return bytes;
        }

        var wide = new byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(wide, value);
        return wide;
    }
}

/// <summary>What <see cref="Ip2AsnFile"/> read: how many lines the file had, and the merged ranges of the autonomous systems it was asked for.</summary>
/// <param name="Lines">The lines of the file.</param>
/// <param name="Ranges">The ranges, by family and first address, none overlapping another of its family.</param>
internal sealed record Ip2AsnRead(int Lines, IReadOnlyList<AnonymizerRange> Ranges);

/// <summary>
/// Reads <c>ip2asn-combined.tsv</c> of iptoasn.com (public domain, PDDL): one line per range of the routing table of the Internet, IPv4 and IPv6, with five
/// fields separated by tabs (first address, last address, autonomous system, country, description). Every line must have its first three fields and a
/// number as its autonomous system, so a change of the format rejects the file instead of loading part of it; only the lines of the autonomous systems asked
/// for are read further, and each of those must be a range of one family, in order. A line longer than <see cref="MaxLineLength"/> is not a line of the
/// file. The ranges are merged, so none overlaps another of its family and the lookup of <c>SqlAnonymizerNetworks</c> finds an address with one seek.
/// </summary>
internal static class Ip2AsnFile
{
    /// <summary>The longest line accepted, in characters (the description of the longest names is far shorter).</summary>
    public const int MaxLineLength = 1024;

    /// <summary>Reads the text of the file and keeps the ranges of <paramref name="asns"/>.</summary>
    /// <param name="reader">The text, already decompressed.</param>
    /// <param name="asns">The autonomous systems whose ranges are kept.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="InvalidDataException">The text is not a file of ip2asn: a line without its fields, too long, or a kept range that is not one.</exception>
    public static async Task<Ip2AsnRead> ReadAsync(TextReader reader, IReadOnlySet<long> asns, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(asns);
        var lines = 0;
        List<AnonymizerRange> kept = [];
        await foreach (var line in LinesAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            lines++;
            if (Parse(line, lines, asns) is { } range)
            {
                kept.Add(range);
            }
        }

        return new Ip2AsnRead(lines, Merge(kept));
    }

    /// <summary>
    /// Sorts the ranges by family and first address and merges the ones that overlap (keeping the autonomous system of the first) and the adjacent ones of
    /// the same autonomous system.
    /// </summary>
    /// <param name="ranges">The ranges, in any order.</param>
    public static IReadOnlyList<AnonymizerRange> Merge(IEnumerable<AnonymizerRange> ranges)
    {
        List<AnonymizerRange> merged = [];
        foreach (var range in ranges.OrderBy(static range => range.Family).ThenBy(static range => range.Start))
        {
            if (merged.Count > 0
                && merged[^1] is var last
                && last.Family == range.Family
                && (range.Start <= last.End || (last.Asn == range.Asn && last.End != UInt128.MaxValue && range.Start == last.End + 1)))
            {
                merged[^1] = last with { End = UInt128.Max(last.End, range.End) };
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    private static AnonymizerRange? Parse(string line, int number, IReadOnlySet<long> asns)
    {
        var fields = line.Split('\t', 4);
        if (fields.Length < 3)
        {
            throw Invalid(number, "it does not have its first address, its last address and its autonomous system separated by tabs");
        }

        if (!long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var asn) || asn > uint.MaxValue)
        {
            throw Invalid(number, "its autonomous system is not a number of 32 bits");
        }

        if (!asns.Contains(asn))
        {
            return null;
        }

        if (Address(fields[0]) is not { } start || Address(fields[1]) is not { } end || start.Family != end.Family || end.Value < start.Value)
        {
            throw Invalid(number, "it is not a range of addresses of one family, in order");
        }

        return new AnonymizerRange(start.Family, start.Value, end.Value, asn);
    }

    // An address as the file writes it: IPv4 in dotted decimal exactly (never 10.1 nor 010.0.0.1, which .NET would read as other addresses), IPv6 without a
    // zone and never an IPv4 address mapped in IPv6.
    private static (byte Family, UInt128 Value)? Address(string text)
    {
        if (!IPAddress.TryParse(text, out var address))
        {
            return null;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return string.Equals(address.ToString(), text, StringComparison.Ordinal)
                ? (AnonymizerFamilies.IPv4, BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()))
                : null;
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId == 0 && !address.IsIPv4MappedToIPv6 && !text.Contains('%', StringComparison.Ordinal)
            ? (AnonymizerFamilies.IPv6, BinaryPrimitives.ReadUInt128BigEndian(address.GetAddressBytes()))
            : null;
    }

    private static async IAsyncEnumerable<string> LinesAsync(TextReader reader, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new char[16 * 1024];
        var line = new StringBuilder(MaxLineLength);
        var number = 1;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
        {
            for (var index = 0; index < read; index++)
            {
                var character = buffer[index];
                if (character == '\n')
                {
                    yield return Line(line);
                    line.Clear();
                    number++;
                }
                else if (line.Length == MaxLineLength)
                {
                    throw Invalid(number, $"it is longer than {MaxLineLength} characters");
                }
                else
                {
                    line.Append(character);
                }
            }
        }

        if (line.Length > 0)
        {
            yield return Line(line);
        }
    }

    private static string Line(StringBuilder line) => line.Length > 0 && line[^1] == '\r' ? line.ToString(0, line.Length - 1) : line.ToString();

    private static InvalidDataException Invalid(int number, string reason) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Line {number} of ip2asn-combined.tsv is not a line of the file: {reason}."));
}
