using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Verifier;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>The ZIP of an evidence package as it was written: the SHA-256 of its bytes, its size and its entries.</summary>
/// <param name="Sha256">The SHA-256 of every byte of the ZIP (06 ENT-ExportFile <c>Sha256</c>).</param>
/// <param name="SizeBytes">Its size.</param>
/// <param name="Entries">Its entries.</param>
internal sealed record WrittenZip(byte[] Sha256, long SizeBytes, int Entries);

/// <summary>
/// Writes the ZIP of an evidence package (05 §5.7, 04 REP-028; BLK-F1-030 part 30d-1) forward only, to a stream that may not seek (the upload to Blob),
/// and deterministically: the same entries, with the same bytes, in the same order and at the same instant give the same bytes of ZIP whatever the
/// operating system. <see cref="ZipArchive"/> does not: it records the host it runs on ("version made by") and, on Unix, the permissions of a file.
/// </summary>
/// <remarks>
/// <para>
/// Each entry is a local header (version 2.0, flag bit 3 because its CRC-32 and sizes are only known at its end, method 8 Deflate, the instant of the
/// package as MS-DOS date and time, no extra field), its bytes compressed by Deflate at zlib level <see cref="ZlibLevel"/>, and a data descriptor
/// with its signature, CRC-32 and sizes. The central directory, written only by <see cref="FinishAsync"/>, repeats each entry as made by MS-DOS (no Unix
/// permissions, external attributes 0, no comment), and the end record closes it. Zip64 (APPNOTE 4.3.14 and 4.3.15) appears only where the classic
/// fields do not reach: the end records when the package has 65,535 entries or more or its directory starts or ends past 4 GiB, and the extra field
/// 0x0001 of an entry whose local header starts past 4 GiB. An entry of 4 GiB or more is refused: its sizes would need Zip64 in its local header, which
/// is written before they are known.
/// </para>
/// <para>
/// The compressor of an entry is flushed only when the entry is committed: a flush asked by the writer of a file (a <see cref="StreamWriter"/> at its
/// end) does nothing, so the bytes do not depend on when it flushes. The paths are those of <see cref="PackageV1.IsPath"/>, distinct even under ASCII case
/// folding, as the manifest asks of its files.
/// </para>
/// <para>
/// A package whose writing failed never looks complete: without the end record that only <see cref="FinishAsync"/> writes, no reader opens it. A write
/// that failed, or an entry disposed without <see cref="IExportBlobUpload.CommitAsync"/>, breaks the writer for good: nothing more is written to the
/// stream, and <see cref="FinishAsync"/> refuses. After a write of an entry failed, what is still written to that entry goes nowhere without an error (the
/// <see cref="StreamWriter"/> of a file flushes while it is disposed), so the failure that broke the package (a cancellation, the storage) is the one that
/// propagates; its commit, another entry and the end record are still refused (BLK-F1-030 part 30d-2).
/// </para>
/// </remarks>
internal sealed class PackageZipWriter : IAsyncDisposable
{
    /// <summary>The zlib level of every entry: 6, the default of zlib, the same on every platform that bundles the same zlib.</summary>
    internal const int ZlibLevel = 6;

    private const uint Max32 = uint.MaxValue;

    private const ushort Max16 = ushort.MaxValue;

    private const ushort VersionDeflate = 20;

    private const ushort VersionZip64 = 45;

    private const ushort DataDescriptorFlag = 0x0008;

    private const ushort Deflated = 8;

    private const int LocalHeaderLength = 30;

    private const int CentralHeaderLength = 46;

    private const int DataDescriptorLength = 16;

    private const int Zip64ExtraLength = 12;

    private const int Zip64EndLength = 56;

    private const int Zip64LocatorLength = 20;

    private const int EndLength = 22;

    /// <summary>How much of the central directory is gathered before it is written.</summary>
    private const int DirectoryChunk = 64 * 1024;

    private readonly ExportFileStream output;

    private readonly ushort time;

    private readonly ushort date;

    private readonly List<CentralRecord> records = [];

    private readonly HashSet<string> folded = new(StringComparer.Ordinal);

    private EntryStream? current;

    private bool broken;

    private bool finished;

    /// <summary>Starts a package.</summary>
    /// <param name="output">Where its bytes go, forward only; it stays open.</param>
    /// <param name="modified">The date and time of every entry (MS-DOS, to the even second below), from 1980 to 2107.</param>
    public PackageZipWriter(Stream output, LocalDateTime modified)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (modified.Year is < 1980 or > 2107)
        {
            throw new ArgumentOutOfRangeException(nameof(modified), "An MS-DOS date is between 1980 and 2107.");
        }

        this.output = new ExportFileStream(output);
        time = (ushort)((modified.Hour << 11) | (modified.Minute << 5) | (modified.Second / 2));
        date = (ushort)(((modified.Year - 1980) << 9) | (modified.Month << 5) | modified.Day);
    }

    /// <summary>The entries committed so far.</summary>
    public int Count => records.Count;

    /// <summary>
    /// Opens the next entry. Its <see cref="IExportBlobUpload.Content"/> takes the bytes of the file; <see cref="IExportBlobUpload.CommitAsync"/> ends it;
    /// disposing it without committing it breaks the package.
    /// </summary>
    /// <param name="path">Its path in the package.</param>
    /// <exception cref="ArgumentException">The path is not a path of the package, or the package already has it in this or another case.</exception>
    /// <exception cref="InvalidOperationException">Another entry is open, or the package is finished or broken.</exception>
    public IExportBlobUpload Open(string path)
    {
        Usable();
        if (current is not null)
        {
            throw new InvalidOperationException("An entry of the package is still open; it is committed before the next one starts.");
        }

        if (!PackageV1.IsPath(path))
        {
            throw new ArgumentException("The path of an entry is a path of the package (PackageV1.IsPath).", nameof(path));
        }

        if (!folded.Add(PackageV1.FoldCase(path)))
        {
            throw new ArgumentException("The package already has an entry with this path, in this or another case.", nameof(path));
        }

        current = new EntryStream(this, Encoding.ASCII.GetBytes(path), output.Length);
        return new EntryUpload(current);
    }

    /// <summary>Writes a whole entry.</summary>
    /// <param name="path">Its path in the package.</param>
    /// <param name="bytes">Its bytes.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    public async Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        var entry = Open(path);
        await using (entry.ConfigureAwait(false))
        {
            await entry.Content.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await entry.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Writes the central directory and the end record, and flushes the stream: only now is the package a ZIP.</summary>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>The SHA-256 of every byte written, the size and the entries.</returns>
    /// <exception cref="InvalidOperationException">An entry is still open, or the package is finished or broken.</exception>
    public async Task<WrittenZip> FinishAsync(CancellationToken cancellationToken)
    {
        Usable();
        if (current is not null)
        {
            throw new InvalidOperationException("An entry of the package is still open; the package is finished once every entry is committed.");
        }

        broken = true;
        var start = output.Length;
        using (var chunk = new MemoryStream(DirectoryChunk * 2))
        {
            foreach (var record in records)
            {
                WriteCentralHeader(chunk, record);
                if (chunk.Length >= DirectoryChunk)
                {
                    await output.WriteAsync(chunk.GetBuffer().AsMemory(0, (int)chunk.Length), cancellationToken).ConfigureAwait(false);
                    chunk.SetLength(0);
                }
            }

            await output.WriteAsync(chunk.GetBuffer().AsMemory(0, (int)chunk.Length), cancellationToken).ConfigureAwait(false);
        }

        var size = output.Length - start;
        var end = new byte[Zip64EndLength + Zip64LocatorLength + EndLength];
        var length = 0;
        if (records.Count >= Max16 || start >= Max32 || size >= Max32)
        {
            var zip64 = output.Length;
            var record = end.AsSpan(0, Zip64EndLength);
            BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06064b50);
            BinaryPrimitives.WriteUInt64LittleEndian(record[4..], Zip64EndLength - 12);
            BinaryPrimitives.WriteUInt16LittleEndian(record[12..], VersionZip64);
            BinaryPrimitives.WriteUInt16LittleEndian(record[14..], VersionZip64);
            BinaryPrimitives.WriteUInt32LittleEndian(record[16..], 0);
            BinaryPrimitives.WriteUInt32LittleEndian(record[20..], 0);
            BinaryPrimitives.WriteUInt64LittleEndian(record[24..], (ulong)records.Count);
            BinaryPrimitives.WriteUInt64LittleEndian(record[32..], (ulong)records.Count);
            BinaryPrimitives.WriteUInt64LittleEndian(record[40..], (ulong)size);
            BinaryPrimitives.WriteUInt64LittleEndian(record[48..], (ulong)start);
            var locator = end.AsSpan(Zip64EndLength, Zip64LocatorLength);
            BinaryPrimitives.WriteUInt32LittleEndian(locator, 0x07064b50);
            BinaryPrimitives.WriteUInt32LittleEndian(locator[4..], 0);
            BinaryPrimitives.WriteUInt64LittleEndian(locator[8..], (ulong)zip64);
            BinaryPrimitives.WriteUInt32LittleEndian(locator[16..], 1);
            length = Zip64EndLength + Zip64LocatorLength;
        }

        var last = end.AsSpan(length, EndLength);
        BinaryPrimitives.WriteUInt32LittleEndian(last, 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(last[4..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(last[6..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(last[8..], (ushort)Math.Min(records.Count, Max16));
        BinaryPrimitives.WriteUInt16LittleEndian(last[10..], (ushort)Math.Min(records.Count, Max16));
        BinaryPrimitives.WriteUInt32LittleEndian(last[12..], (uint)Math.Min(size, Max32));
        BinaryPrimitives.WriteUInt32LittleEndian(last[16..], (uint)Math.Min(start, Max32));
        BinaryPrimitives.WriteUInt16LittleEndian(last[20..], 0);
        length += EndLength;
        await output.WriteAsync(end.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        var written = new WrittenZip(output.Sha256(), output.Length, records.Count);
        finished = true;
        broken = false;
        return written;
    }

    /// <summary>Abandons an entry still open and, unless the package was finished, leaves it broken: nothing more is written.</summary>
    public async ValueTask DisposeAsync()
    {
        if (current is { } entry)
        {
            await entry.AbandonAsync().ConfigureAwait(false);
        }

        broken |= !finished;
        await output.DisposeAsync().ConfigureAwait(false);
    }

    private void Usable()
    {
        if (finished)
        {
            throw new InvalidOperationException("The package is finished: nothing more can be written to it.");
        }

        if (broken)
        {
            throw new InvalidOperationException("A write of the package failed or an entry was abandoned: the package is broken and nothing more is written to it.");
        }
    }

    private void WriteCentralHeader(MemoryStream chunk, CentralRecord record)
    {
        var zip64 = record.Offset >= Max32;
        Span<byte> header = stackalloc byte[CentralHeaderLength + Zip64ExtraLength];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x02014b50);
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], zip64 ? VersionZip64 : VersionDeflate);
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], zip64 ? VersionZip64 : VersionDeflate);
        BinaryPrimitives.WriteUInt16LittleEndian(header[8..], DataDescriptorFlag);
        BinaryPrimitives.WriteUInt16LittleEndian(header[10..], Deflated);
        BinaryPrimitives.WriteUInt16LittleEndian(header[12..], time);
        BinaryPrimitives.WriteUInt16LittleEndian(header[14..], date);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], record.Crc);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)record.Compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..], (uint)record.Uncompressed);
        BinaryPrimitives.WriteUInt16LittleEndian(header[28..], (ushort)record.Name.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header[30..], zip64 ? (ushort)Zip64ExtraLength : (ushort)0);
        BinaryPrimitives.WriteUInt16LittleEndian(header[32..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header[34..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header[36..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[38..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[42..], zip64 ? Max32 : (uint)record.Offset);
        chunk.Write(header[..CentralHeaderLength]);
        chunk.Write(record.Name);
        if (zip64)
        {
            var extra = header[CentralHeaderLength..];
            BinaryPrimitives.WriteUInt16LittleEndian(extra, 0x0001);
            BinaryPrimitives.WriteUInt16LittleEndian(extra[2..], Zip64ExtraLength - 4);
            BinaryPrimitives.WriteUInt64LittleEndian(extra[4..], (ulong)record.Offset);
            chunk.Write(extra);
        }
    }

    /// <summary>What the central directory says of a committed entry.</summary>
    private sealed record CentralRecord(byte[] Name, uint Crc, long Compressed, long Uncompressed, long Offset);

    /// <summary>The upload of an entry, as the generator of the files of <c>datos/</c> takes one (<see cref="ExportFileOpener"/>).</summary>
    private sealed class EntryUpload(EntryStream entry) : IExportBlobUpload
    {
        public Stream Content => entry;

        public Task CommitAsync(CancellationToken cancellationToken) => entry.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => entry.AbandonAsync();
    }

    /// <summary>Where the compressor of an entry writes: the package, until the entry is abandoned; it counts the compressed bytes.</summary>
    private sealed class EntrySink(ExportFileStream output) : Stream
    {
        private bool detached;

        public long Count { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => Count;

        public override long Position
        {
            get => Count;
            set => throw new NotSupportedException("An entry of the package is written forward only.");
        }

        public void Detach() => detached = true;

        public override void Write(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!detached)
            {
                Count += buffer.Length;
                output.Write(buffer);
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (detached)
            {
                return ValueTask.CompletedTask;
            }

            Count += buffer.Length;
            return output.WriteAsync(buffer, cancellationToken);
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("An entry of the package is written, not read.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An entry of the package is written forward only.");

        public override void SetLength(long value) => throw new NotSupportedException("An entry of the package is written forward only.");
    }

    /// <summary>The bytes of an entry: their CRC-32 and size on the way to its compressor, its local header before the first of them.</summary>
    private sealed class EntryStream : Stream
    {
        private readonly PackageZipWriter writer;

        private readonly byte[] name;

        private readonly long offset;

        private readonly EntrySink sink;

        private readonly DeflateStream deflate;

        private ZipCrc32 crc;

        private long length;

        private bool started;

        private bool closed;

        public EntryStream(PackageZipWriter writer, byte[] name, long offset)
        {
            this.writer = writer;
            this.name = name;
            this.offset = offset;
            sink = new EntrySink(writer.output);
            deflate = new DeflateStream(
                sink, new ZLibCompressionOptions { CompressionLevel = ZlibLevel, CompressionStrategy = ZLibCompressionStrategy.Default }, leaveOpen: true);
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => !closed;

        public override long Length => length;

        public override long Position
        {
            get => length;
            set => throw new NotSupportedException("An entry of the package is written forward only.");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Failed())
            {
                return;
            }

            Writable(buffer.Length);
            writer.broken = true;
            if (!started)
            {
                writer.output.Write(LocalHeader());
                started = true;
            }

            crc.Append(buffer);
            length += buffer.Length;
            deflate.Write(buffer);
            writer.broken = false;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Failed())
            {
                return;
            }

            Writable(buffer.Length);
            writer.broken = true;
            await StartAsync(cancellationToken).ConfigureAwait(false);
            crc.Append(buffer.Span);
            length += buffer.Length;
            await deflate.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            writer.broken = false;
        }

        // The compressor is flushed only when the entry is committed (see the remarks of the writer).
        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("An entry of the package is written, not read.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An entry of the package is written forward only.");

        public override void SetLength(long value) => throw new NotSupportedException("An entry of the package is written forward only.");

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            Writable(0);
            writer.broken = true;
            await StartAsync(cancellationToken).ConfigureAwait(false);
            await deflate.DisposeAsync().ConfigureAwait(false);
            closed = true;
            if (sink.Count >= Max32)
            {
                throw new InvalidOperationException("An entry of the package reached 4 GiB compressed, which the package does not hold.");
            }

            var descriptor = new byte[DataDescriptorLength];
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor, 0x08074b50);
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(4), crc.Value);
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(8), (uint)sink.Count);
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(12), (uint)length);
            await writer.output.WriteAsync(descriptor, cancellationToken).ConfigureAwait(false);
            writer.records.Add(new CentralRecord(name, crc.Value, sink.Count, length, offset));
            writer.current = null;
            writer.broken = false;
        }

        // Disposing an entry that was committed does nothing; one still open breaks the package, and its compressor writes nowhere.
        public async ValueTask AbandonAsync()
        {
            if (closed)
            {
                return;
            }

            closed = true;
            writer.broken = true;
            writer.current = null;
            sink.Detach();
            await deflate.DisposeAsync().ConfigureAwait(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed)
            {
                closed = true;
                writer.broken = true;
                writer.current = null;
                sink.Detach();
                deflate.Dispose();
            }

            base.Dispose(disposing);
        }

        // A write of this entry failed while it is the open one (the package broke under it): a writer over it that flushes as it is disposed writes
        // nothing more and does not hide that failure behind its own (see the remarks of the writer).
        private bool Failed() => !closed && writer.broken && ReferenceEquals(writer.current, this);

        private void Writable(int count)
        {
            if (closed || !ReferenceEquals(writer.current, this))
            {
                throw new InvalidOperationException("The entry of the package is committed or abandoned: nothing more can be written to it.");
            }

            writer.Usable();
            if (length + count >= Max32)
            {
                throw new InvalidOperationException("An entry of the package reached 4 GiB, which the package does not hold.");
            }
        }

        private async ValueTask StartAsync(CancellationToken cancellationToken)
        {
            if (!started)
            {
                await writer.output.WriteAsync(LocalHeader(), cancellationToken).ConfigureAwait(false);
                started = true;
            }
        }

        private byte[] LocalHeader()
        {
            var header = new byte[LocalHeaderLength + name.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(header, 0x04034b50);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), VersionDeflate);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), DataDescriptorFlag);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), Deflated);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), writer.time);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), writer.date);

            // CRC-32 and sizes (14 to 25) stay 0: the data descriptor carries them (flag bit 3). No extra field (28).
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)name.Length);
            name.CopyTo(header.AsSpan(LocalHeaderLength));
            return header;
        }
    }
}
