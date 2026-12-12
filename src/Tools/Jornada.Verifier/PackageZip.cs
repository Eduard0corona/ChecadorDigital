using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Jornada.Verifier;

/// <summary>
/// The reading of a ZIP for <see cref="PackageSource.FromZip"/> (BLK-F1-031 part 31b-1; ADR-IMP-012 point 14): a strict reading of the structure of
/// APPNOTE.TXT (6.3.10) that the reference verifier in Python (<c>zip_source</c> of <c>jornada_ledger_ref.py</c>) repeats rule by rule, so both see the
/// same entries with the same bytes. The data is inflated with <see cref="DeflateStream"/>; nothing is extracted to disk.
/// </summary>
/// <remarks>
/// <para>
/// Why not <see cref="ZipArchive"/>: on .NET 10 it does not check the CRC-32 of an entry read to its end, does not refuse an encrypted entry (it gives its
/// encrypted bytes), does not compare the name of the local header with the central directory, reads Deflate64, and decodes a name without the UTF-8
/// flag as UTF-8; and it exposes neither the flags, nor the method, nor the extra fields that would let a caller apply the rules itself. Python's
/// <c>zipfile</c> decides each of those otherwise, and differently between versions. A verifier must read one package, the same for every
/// implementation, so both read the format themselves under these rules.
/// </para>
/// <para>
/// The archive (any breach is an <see cref="InvalidDataException"/> of <see cref="Read"/>: the file is not a ZIP that can be read, exit code 1):
/// <list type="number">
/// <item>The end of central directory record (22 bytes and its comment) ends exactly at the end of the file: it is the last offset, looking back up to
/// 65,535 bytes of comment, with its signature and a comment length that reaches the end. One disk: the numbers of the disk are 0 and the entries of
/// the disk are all the entries.</item>
/// <item>Zip64: when the 20 bytes before that record are a Zip64 locator (one disk), the Zip64 record it points to ends exactly at the locator, and each
/// value of the end record is its own or its marker (0xFFFF, 0xFFFFFFFF); the Zip64 values are used. A marker without a locator is a breach.</item>
/// <item>The central directory ends exactly where the (Zip64) end record begins, and holds exactly the records it announces, one after the other.
/// Each extra field is a list of (id, size, data) that fills it exactly; the Zip64 field (0x0001) appears at most once and holds, in order, the
/// uncompressed size, the compressed size, the offset of the local header and the disk of each value that is its marker. The disk of every entry is
/// 0.</item>
/// <item>The name: with general purpose bit 11, strict UTF-8 (bytes that are not UTF-8 are a breach); without it, code page 437 (APPNOTE appendix D,
/// as <c>zipfile</c> does). A name ending in <c>/</c> is a directory and is left out of the source.</item>
/// </list>
/// An entry (any breach is an <see cref="InvalidDataException"/> when it is opened or read: the finding <see cref="VerifyFindingCode.UnreadableEntry"/>
/// when the verifier reads it):
/// <list type="number">
/// <item>Neither encrypted nor patched: bits 0, 5 and 6 of its flags are clear, in the central directory and in the local header.</item>
/// <item>Stored (0) or Deflate (8), the same in the local header; a stored entry has the same compressed and uncompressed size.</item>
/// <item>No Info-ZIP Unicode Path field (0x7075): a tool that honors it would show the entry under another name.</item>
/// <item>The local header at its offset has its signature and exactly the bytes of the name of the central directory, and its data ends at or before
/// the start of the central directory.</item>
/// <item>Its stream gives at most the uncompressed size of the central directory; data that ends before that size is damaged (the error comes in the
/// read that finds the end). The read after the last byte gives the end only if the data has nothing more and the CRC-32 of the bytes is the one of
/// the central directory, so the error of a damaged end comes after every byte was given, whatever the size of the reads. A reader that stops
/// earlier (the verifier reads a file up to the size the manifest lists plus one byte, or up to its limit of memory plus one) never inflates more
/// than it asked for, and a decompression bomb costs at most what was asked.</item>
/// </list>
/// </para>
/// </remarks>
internal static class PackageZip
{
    private const uint LocalHeaderSignature = 0x04034b50;
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const int EndLength = 22;
    private const int Zip64LocatorLength = 20;
    private const int Zip64EndLength = 56;
    private const int CentralHeaderLength = 46;
    private const int LocalHeaderLength = 30;
    private const int MaxCommentLength = ushort.MaxValue;
    private const ushort Zip64Field = 0x0001;
    private const ushort UnicodePathField = 0x7075;
    private const ushort Utf8Flag = 1 << 11;
    private const ushort EncryptedOrPatchedFlags = (1 << 0) | (1 << 5) | (1 << 6);
    private const ushort Stored = 0;
    private const ushort Deflated = 8;
    private const ushort Marker16 = ushort.MaxValue;
    private const uint Marker32 = uint.MaxValue;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Every one of the 256 bytes has its character in code page 437, the same table as Python's codec cp437 (checked byte by byte).
    private static readonly Encoding Cp437 = CodePagesEncodingProvider.Instance.GetEncoding(437)
        ?? throw new InvalidOperationException("Code page 437 is not available.");

    /// <summary>The entries of a ZIP: the name of each one that is not a directory, in the order of the central directory, and its opener.</summary>
    /// <exception cref="ArgumentException">The stream cannot be read or cannot seek.</exception>
    /// <exception cref="InvalidDataException">The bytes are not a ZIP under the rules of the remarks.</exception>
    /// <exception cref="IOException">The stream failed.</exception>
    internal static PackageSource Read(Stream archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (!archive.CanRead || !archive.CanSeek)
        {
            throw new ArgumentException("A ZIP is read from a stream that can read and seek.", nameof(archive));
        }

        var (directoryOffset, records) = ReadDirectory(archive);
        var files = records.Where(static record => !record.Name.EndsWith('/')).ToList();
        return new PackageSource([.. files.Select(static record => record.Name)], index => Open(archive, directoryOffset, files[index]));
    }

    private static (long DirectoryOffset, List<Entry> Records) ReadDirectory(Stream archive)
    {
        var length = archive.Length;
        if (length < EndLength)
        {
            throw NotZip("it is shorter than an end of central directory record");
        }

        var tailLength = (int)Math.Min(length, EndLength + MaxCommentLength);
        var tail = ReadAt(archive, length - tailLength, tailLength);
        var at = -1;
        for (var index = tailLength - EndLength; index >= 0; index--)
        {
            if (U32(tail, index) == EndSignature && U16(tail, index + 20) == tailLength - index - EndLength)
            {
                at = index;
                break;
            }
        }

        if (at < 0)
        {
            throw NotZip("no end of central directory record ends at the end of the file");
        }

        var endOffset = length - tailLength + at;
        var count16 = U16(tail, at + 10);
        var size32 = U32(tail, at + 12);
        var offset32 = U32(tail, at + 16);
        if (U16(tail, at + 4) != 0 || U16(tail, at + 6) != 0 || U16(tail, at + 8) != count16)
        {
            throw NotZip("it spans more than one disk");
        }

        long count = count16, size = size32, offset = offset32, directoryEnd = endOffset;
        if (endOffset >= Zip64LocatorLength && ReadAt(archive, endOffset - Zip64LocatorLength, Zip64LocatorLength) is var locator
            && U32(locator, 0) == Zip64LocatorSignature)
        {
            var recordOffset = U64(locator, 8);
            if (U32(locator, 4) != 0 || U32(locator, 16) != 1)
            {
                throw NotZip("its Zip64 locator names another disk");
            }

            if (endOffset < Zip64LocatorLength + Zip64EndLength || recordOffset > (ulong)(endOffset - Zip64LocatorLength - Zip64EndLength))
            {
                throw NotZip("its Zip64 locator points outside the file");
            }

            // The record is its 12 first bytes and the size it gives, which ends at the locator: no overflow, recordOffset <= endOffset - 76.
            var record = ReadAt(archive, (long)recordOffset, Zip64EndLength);
            if (U32(record, 0) != Zip64EndSignature || U64(record, 4) != (ulong)(endOffset - Zip64LocatorLength) - recordOffset - 12)
            {
                throw NotZip("its Zip64 end of central directory record does not end at the locator");
            }

            var total = U64(record, 32);
            var size64 = U64(record, 40);
            var offset64 = U64(record, 48);
            if (U32(record, 16) != 0 || U32(record, 20) != 0 || U64(record, 24) != total)
            {
                throw NotZip("it spans more than one disk");
            }

            if ((count16 != Marker16 && count16 != total) || (size32 != Marker32 && size32 != size64) || (offset32 != Marker32 && offset32 != offset64))
            {
                throw NotZip("its end of central directory record and its Zip64 record disagree");
            }

            if (total > int.MaxValue || size64 > (ulong)length || offset64 > (ulong)length)
            {
                throw NotZip("its Zip64 record has values outside the file");
            }

            (count, size, offset, directoryEnd) = ((long)total, (long)size64, (long)offset64, (long)recordOffset);
        }
        else if (count16 == Marker16 || size32 == Marker32 || offset32 == Marker32)
        {
            throw NotZip("its end of central directory record has Zip64 markers and there is no Zip64 record");
        }

        if (offset + size != directoryEnd || size > int.MaxValue)
        {
            throw NotZip("its central directory does not end where the end record begins");
        }

        var directory = ReadAt(archive, offset, (int)size);
        var records = new List<Entry>();
        var position = 0;
        for (long index = 0; index < count; index++)
        {
            var (record, next) = ReadRecord(directory, position);
            records.Add(record);
            position = next;
        }

        if (position != directory.Length)
        {
            throw NotZip("its central directory has bytes after the records it announces");
        }

        return (offset, records);
    }

    private static (Entry Record, int Next) ReadRecord(byte[] directory, int position)
    {
        if (directory.Length - position < CentralHeaderLength || U32(directory, position) != CentralHeaderSignature)
        {
            throw NotZip("a record of its central directory is cut or has no signature");
        }

        var flags = U16(directory, position + 8);
        var method = U16(directory, position + 10);
        var crc = U32(directory, position + 16);
        long compressed = U32(directory, position + 20);
        long uncompressed = U32(directory, position + 24);
        var nameLength = U16(directory, position + 28);
        var extraLength = U16(directory, position + 30);
        var commentLength = U16(directory, position + 32);
        long disk = U16(directory, position + 34);
        long localHeader = U32(directory, position + 42);
        var start = position + CentralHeaderLength;
        if (directory.Length - start < nameLength + extraLength + commentLength)
        {
            throw NotZip("a record of its central directory is cut");
        }

        var name = directory.AsSpan(start, nameLength).ToArray();
        var extra = directory.AsSpan(start + nameLength, extraLength);
        var zip64 = false;
        var unicodePath = false;
        for (var at = 0; at < extra.Length;)
        {
            if (extra.Length - at < 4 || extra.Length - at - 4 < U16(extra, at + 2))
            {
                throw NotZip("an extra field of its central directory is cut");
            }

            var id = U16(extra, at);
            var data = extra.Slice(at + 4, U16(extra, at + 2));
            at += 4 + data.Length;
            if (id == UnicodePathField)
            {
                unicodePath = true;
            }
            else if (id == Zip64Field)
            {
                if (zip64)
                {
                    throw NotZip("a record of its central directory has two Zip64 fields");
                }

                zip64 = true;
                var read = 0;
                uncompressed = uncompressed == Marker32 ? Zip64Value(data, ref read, 8) : uncompressed;
                compressed = compressed == Marker32 ? Zip64Value(data, ref read, 8) : compressed;
                localHeader = localHeader == Marker32 ? Zip64Value(data, ref read, 8) : localHeader;
                disk = disk == Marker16 ? Zip64Value(data, ref read, 4) : disk;
            }
        }

        if (!zip64 && (uncompressed == Marker32 || compressed == Marker32 || localHeader == Marker32 || disk == Marker16))
        {
            throw NotZip("a record of its central directory has Zip64 markers and no Zip64 field");
        }

        if (disk != 0)
        {
            throw NotZip("an entry is on another disk");
        }

        string text;
        try
        {
            text = (flags & Utf8Flag) != 0 ? StrictUtf8.GetString(name) : Cp437.GetString(name);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("The file is not a ZIP that can be read: a name marked as UTF-8 is not UTF-8.", exception);
        }

        var record = new Entry(text, name, flags, method, crc, compressed, uncompressed, localHeader, unicodePath);
        return (record, start + nameLength + extraLength + commentLength);
    }

    // A value of the Zip64 field: the next 8 (or 4) bytes, which must be there and fit in a long.
    private static long Zip64Value(ReadOnlySpan<byte> data, ref int read, int width)
    {
        if (data.Length - read < width)
        {
            throw NotZip("a Zip64 field lacks a value its record marks");
        }

        var value = width == 8 ? U64(data, read) : U32(data, read);
        read += width;
        return value > long.MaxValue ? throw NotZip("a Zip64 value is out of range") : (long)value;
    }

    private static CheckedEntry Open(Stream archive, long directoryOffset, Entry entry)
    {
        if ((entry.Flags & EncryptedOrPatchedFlags) != 0)
        {
            throw new InvalidDataException("The entry is encrypted or holds patched data.");
        }

        if (entry.Method is not (Stored or Deflated))
        {
            throw new InvalidDataException("The entry is compressed with a method other than stored or Deflate.");
        }

        if (entry.Method == Stored && entry.CompressedSize != entry.Size)
        {
            throw new InvalidDataException("A stored entry has another compressed size than its size.");
        }

        if (entry.UnicodePath)
        {
            throw new InvalidDataException("The entry has an Info-ZIP Unicode Path field: a tool that honors it shows another name.");
        }

        if (entry.LocalHeader > directoryOffset - LocalHeaderLength)
        {
            throw new InvalidDataException("The local header of the entry is not before the central directory.");
        }

        var header = ReadAt(archive, entry.LocalHeader, LocalHeaderLength);
        var nameLength = U16(header, 26);
        var dataOffset = entry.LocalHeader + LocalHeaderLength + nameLength + U16(header, 28);
        if (U32(header, 0) != LocalHeaderSignature || (U16(header, 6) & EncryptedOrPatchedFlags) != 0 || U16(header, 8) != entry.Method)
        {
            throw new InvalidDataException("The local header of the entry is not the one of its central directory record.");
        }

        if (dataOffset > directoryOffset || entry.CompressedSize > directoryOffset - dataOffset)
        {
            throw new InvalidDataException("The data of the entry does not end before the central directory.");
        }

        if (!ReadAt(archive, entry.LocalHeader + LocalHeaderLength, nameLength).AsSpan().SequenceEqual(entry.RawName))
        {
            throw new InvalidDataException("The local header of the entry has another name than its central directory record.");
        }

        Stream data = new Window(archive, dataOffset, entry.CompressedSize);
        if (entry.Method == Deflated)
        {
            data = new DeflateStream(data, CompressionMode.Decompress);
        }

        return new CheckedEntry(data, entry.Size, entry.Crc32);
    }

    private static byte[] ReadAt(Stream archive, long offset, int count)
    {
        var bytes = new byte[count];
        archive.Position = offset;
        archive.ReadExactly(bytes);
        return bytes;
    }

    private static InvalidDataException NotZip(string why) => new($"The file is not a ZIP that can be read: {why}.");

    private static ushort U16(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]);

    private static uint U32(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);

    private static ulong U64(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt64LittleEndian(bytes[at..]);

    // A record of the central directory, its sizes and offset already resolved with its Zip64 field.
    private sealed record Entry(
        string Name, byte[] RawName, ushort Flags, ushort Method, uint Crc32, long CompressedSize, long Size, long LocalHeader, bool UnicodePath);

    // The compressed bytes of an entry: a window of the archive, read at its own position so that two open entries do not disturb each other.
    private sealed class Window(Stream archive, long offset, long length) : Stream
    {
        private long position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var want = (int)Math.Min(buffer.Length, length - position);
            if (want <= 0)
            {
                return 0;
            }

            archive.Position = offset + position;
            var read = archive.Read(buffer[..want]);
            if (read == 0)
            {
                throw new EndOfStreamException("The archive ends inside the data of an entry.");
            }

            position += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // The bytes of an entry, at most its size; in the read after the last byte, nothing more and its CRC-32 (rule 5 of an entry).
    private sealed class CheckedEntry(Stream data, long size, uint crc32) : Stream
    {
        private long given;
        private uint running = Crc32.Initial;
        private bool finished;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (finished || buffer.IsEmpty)
            {
                return 0;
            }

            if (given == size)
            {
                // The read after the last byte: the end only if the data has nothing more and its CRC-32 is the one of the central directory. The
                // error comes when every byte was given, whatever the size of the reads, so two implementations count the same bytes before it.
                Span<byte> more = stackalloc byte[1];
                if (data.Read(more) != 0)
                {
                    throw new InvalidDataException("The data of the entry is longer than its size.");
                }

                if (Crc32.Final(running) != crc32)
                {
                    throw new InvalidDataException("The CRC-32 of the entry is not the one of its central directory record.");
                }

                finished = true;
                return 0;
            }

            var want = (int)Math.Min(buffer.Length, size - given);
            var read = data.Read(buffer[..want]);
            if (read == 0)
            {
                throw new InvalidDataException("The data of the entry ends before its size.");
            }

            running = Crc32.Append(running, buffer[..read]);
            given += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                data.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>CRC-32 of ISO 3309 / ITU-T V.42 (the one of ZIP, zlib and gzip; reflected polynomial 0xEDB88320), which the base library of .NET does not
/// have (<c>System.IO.Hashing</c> is a package).</summary>
internal static class Crc32
{
    /// <summary>The running value before any byte.</summary>
    internal const uint Initial = uint.MaxValue;

    private static readonly uint[] Table = BuildTable();

    /// <summary>The running value after the bytes.</summary>
    internal static uint Append(uint running, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            running = Table[(running ^ value) & 0xFF] ^ (running >> 8);
        }

        return running;
    }

    /// <summary>The CRC-32 of a running value.</summary>
    internal static uint Final(uint running) => ~running;

    /// <summary>The CRC-32 of the bytes.</summary>
    internal static uint Of(ReadOnlySpan<byte> bytes) => Final(Append(Initial, bytes));

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            }

            table[index] = value;
        }

        return table;
    }
}
