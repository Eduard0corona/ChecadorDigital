using System.Buffers.Binary;
using System.IO.Compression;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>An entry for <see cref="ZipBuilder"/>: its name and data, and the fields that break a rule when they are set.</summary>
internal sealed record ZipEntry(byte[] Name, byte[] Data)
{
    internal ushort Method { get; init; } = ZipBuilder.Deflated;

    internal ushort Flags { get; init; }

    internal uint? Crc { get; init; }

    internal long? CompressedSize { get; init; }

    internal long? Size { get; init; }

    /// <summary>The raw data as stored, instead of <see cref="Data"/> compressed with its method.</summary>
    internal byte[]? Compressed { get; init; }

    internal byte[]? LocalName { get; init; }

    internal ushort? LocalFlags { get; init; }

    internal ushort? LocalMethod { get; init; }

    /// <summary>The extra field of the central directory.</summary>
    internal byte[] Extra { get; init; } = [];

    internal ushort Disk { get; init; }
}

/// <summary>
/// A ZIP written byte by byte for the rules of <see cref="PackageSource.FromZip"/>, the layout of <c>_zip_build</c> of the reference verifier in Python:
/// each local header and its data, the central directory, and the end record (with the Zip64 record and locator, and every size and offset in a Zip64
/// field, when asked for). Its CRC-32 is its own, not the library's.
/// </summary>
internal static class ZipBuilder
{
    internal const ushort Stored = 0;
    internal const ushort Deflated = 8;
    internal const ushort Utf8Flag = 1 << 11;
    internal const uint Marker32 = uint.MaxValue;
    internal const ushort Marker16 = ushort.MaxValue;

    private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(static index =>
    {
        var value = (uint)index;
        for (var bit = 0; bit < 8; bit++)
        {
            value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
        }

        return value;
    })];

    internal static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var value in bytes)
        {
            crc = Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    internal static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        using var buffer = new MemoryStream();
        using (var deflate = new DeflateStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(data);
        }

        return buffer.ToArray();
    }

    internal static byte[] Build(IReadOnlyList<ZipEntry> entries, byte[]? comment = null, bool zip64 = false, int? entriesOnDisk = null)
    {
        comment ??= [];
        using var output = new MemoryStream();
        using var records = new MemoryStream();
        foreach (var entry in entries)
        {
            var compressed = entry.Compressed ?? (entry.Method == Deflated ? Deflate(entry.Data) : entry.Data);
            var crc = entry.Crc ?? Crc32(entry.Data);
            var compressedSize = entry.CompressedSize ?? compressed.Length;
            var size = entry.Size ?? entry.Data.Length;
            var offset = output.Length;
            var localName = entry.LocalName ?? entry.Name;
            var extra = entry.Extra;
            var (sizeField, compressedField, offsetField) = zip64 ? (Marker32, Marker32, Marker32) : ((uint)size, (uint)compressedSize, (uint)offset);
            if (zip64)
            {
                extra = [.. U16(0x0001), .. U16(24), .. U64((ulong)size), .. U64((ulong)compressedSize), .. U64((ulong)offset), .. extra];
            }

            output.Write([
                .. U32(0x04034b50), .. U16(20), .. U16(entry.LocalFlags ?? entry.Flags), .. U16(entry.LocalMethod ?? entry.Method), .. U16(0), .. U16(0x21),
                .. U32(crc), .. U32(compressedField), .. U32(sizeField), .. U16((ushort)localName.Length), .. U16(0), .. localName, .. compressed,
            ]);
            records.Write([
                .. U32(0x02014b50), .. U16(zip64 ? (ushort)45 : (ushort)20), .. U16(zip64 ? (ushort)45 : (ushort)20), .. U16(entry.Flags), .. U16(entry.Method),
                .. U16(0), .. U16(0x21), .. U32(crc), .. U32(compressedField), .. U32(sizeField), .. U16((ushort)entry.Name.Length),
                .. U16((ushort)extra.Length), .. U16(0), .. U16(entry.Disk), .. U16(0), .. U32(0), .. U32(offsetField), .. entry.Name, .. extra,
            ]);
        }

        var directoryOffset = (ulong)output.Length;
        var count = (ulong)(entriesOnDisk ?? entries.Count);
        var directory = records.ToArray();
        output.Write(directory);
        if (zip64)
        {
            var recordOffset = (ulong)output.Length;
            output.Write([
                .. U32(0x06064b50), .. U64(44), .. U16(45), .. U16(45), .. U32(0), .. U32(0), .. U64(count), .. U64(count), .. U64((ulong)directory.Length),
                .. U64(directoryOffset),
            ]);
            output.Write([.. U32(0x07064b50), .. U32(0), .. U64(recordOffset), .. U32(1)]);
            output.Write([.. U32(0x06054b50), .. U16(0), .. U16(0), .. U16(Marker16), .. U16(Marker16), .. U32(Marker32), .. U32(Marker32), .. U16((ushort)comment.Length)]);
        }
        else
        {
            output.Write([
                .. U32(0x06054b50), .. U16(0), .. U16(0), .. U16((ushort)count), .. U16((ushort)count), .. U32((uint)directory.Length), .. U32((uint)directoryOffset),
                .. U16((ushort)comment.Length),
            ]);
        }

        output.Write(comment);
        return output.ToArray();
    }

    internal static byte[] U16(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }

    internal static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    internal static byte[] U64(ulong value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return bytes;
    }
}
