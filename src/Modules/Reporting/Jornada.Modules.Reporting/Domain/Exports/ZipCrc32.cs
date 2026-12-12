namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// The CRC-32 a ZIP entry declares (PKWARE APPNOTE 4.4.7): the reflected IEEE 802.3 polynomial <c>0xEDB88320</c>, starting at all ones and inverted at the
/// end, as zlib's <c>crc32</c>. The framework computes it only inside its own ZIP writer and <c>System.IO.Hashing</c> is a package, so the evidence
/// package (BLK-F1-030 part 30d-1) carries its own: one table of 256 values, one byte at a time.
/// </summary>
internal struct ZipCrc32
{
    private static readonly uint[] Table = CreateTable();

    // The register inverted, so that the default value of the struct is the register at all ones: the CRC-32 of no bytes, 0.
    private uint value;

    /// <summary>The CRC-32 of the bytes appended so far (0 for none).</summary>
    public readonly uint Value => value;

    /// <summary>The CRC-32 of <paramref name="bytes"/>.</summary>
    public static uint Of(ReadOnlySpan<byte> bytes)
    {
        var crc = default(ZipCrc32);
        crc.Append(bytes);
        return crc.Value;
    }

    /// <summary>Adds <paramref name="bytes"/> to the CRC-32.</summary>
    public void Append(ReadOnlySpan<byte> bytes)
    {
        var crc = ~value;
        foreach (var item in bytes)
        {
            crc = Table[(byte)(crc ^ item)] ^ (crc >> 8);
        }

        value = ~crc;
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            var entry = index;
            for (var bit = 0; bit < 8; bit++)
            {
                entry = (entry & 1) != 0 ? 0xEDB88320u ^ (entry >> 1) : entry >> 1;
            }

            table[index] = entry;
        }

        return table;
    }
}
