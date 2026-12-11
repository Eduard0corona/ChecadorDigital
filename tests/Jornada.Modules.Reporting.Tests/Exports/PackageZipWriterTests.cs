using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The ZIP of the evidence package (BLK-F1-030 part 30d-1): written forward only, read by any reader, the same bytes for the same entries and instant
/// (TST-080), without what depends on the operating system, with Zip64 only where the classic fields do not reach, and never a ZIP once it failed.
/// </summary>
public sealed class PackageZipWriterTests
{
    private static readonly LocalDateTime Modified = new(2027, 3, 9, 18, 0, 5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_crc_is_the_one_of_zlib()
    {
        ZipCrc32.Of("123456789"u8).ShouldBe(0xCBF43926u, "the check value of CRC-32/ISO-HDLC");
        ZipCrc32.Of([]).ShouldBe(0u);
        var parts = default(ZipCrc32);
        parts.Append("1234"u8);
        parts.Append("56789"u8);
        parts.Value.ShouldBe(0xCBF43926u);
    }

    [Fact]
    public async Task A_package_written_forward_only_reads_back_with_its_entries_in_order_their_bytes_and_its_instant()
    {
        var csv = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 5_000).Select(static row => $"{row},fila {row}\r\n")));
        var output = new ForwardOnlyStream();
        WrittenZip written;
        await using (var zip = new PackageZipWriter(output, Modified))
        {
            await zip.WriteAsync("LEEME.txt", "Léeme"u8.ToArray(), Token);
            var upload = zip.Open("datos/jornadas.csv");
            await using (upload)
            {
                // Written in pieces and flushed between them, as the writer of a CSV does: the entry is the same.
                for (var offset = 0; offset < csv.Length; offset += 1000)
                {
                    await upload.Content.WriteAsync(csv.AsMemory(offset, Math.Min(1000, csv.Length - offset)), Token);
                    await upload.Content.FlushAsync(Token);
                }

                await upload.CommitAsync(Token);
            }

            await zip.WriteAsync("vacio.txt", ReadOnlyMemory<byte>.Empty, Token);
            written = await zip.FinishAsync(Token);
        }

        var bytes = output.Bytes;
        (written.SizeBytes, written.Entries).ShouldBe((bytes.LongLength, 3));
        written.Sha256.ShouldBe(SHA256.HashData(bytes));
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        archive.Entries.Select(static entry => entry.FullName).ShouldBe(["LEEME.txt", "datos/jornadas.csv", "vacio.txt"]);
        Content(archive, "LEEME.txt").ShouldBe("Léeme"u8.ToArray());
        Content(archive, "datos/jornadas.csv").ShouldBe(csv);
        Content(archive, "vacio.txt").ShouldBeEmpty();
        foreach (var entry in archive.Entries)
        {
            entry.LastWriteTime.DateTime.ShouldBe(new DateTime(2027, 3, 9, 18, 0, 4), "MS-DOS keeps the even second below");
            entry.ExternalAttributes.ShouldBe(0, "no permissions of a Unix host");
            entry.Crc32.ShouldBe(ZipCrc32.Of(Content(archive, entry.FullName)));
        }

        archive.GetEntry("datos/jornadas.csv").ShouldNotBeNull().CompressedLength.ShouldBeLessThan(csv.Length, "deflated");
        CentralHeaders(bytes).ShouldAllBe(header => header.MadeBy == 20 && header.Needed == 20 && header.Flags == 0x0008 && header.Method == 8);
        EndRecord(bytes).Zip64.ShouldBeFalse();
    }

    [Fact]
    [Trait("TST", "TST-080")]
    public async Task The_same_entries_and_instant_give_the_same_bytes_and_another_instant_only_other_dates()
    {
        var first = await PackageAsync(Modified);
        (await PackageAsync(Modified)).ShouldBe(first);
        var later = await PackageAsync(Modified.PlusHours(1));
        later.ShouldNotBe(first);
        later.Length.ShouldBe(first.Length, "only the date and time of the entries change");
    }

    [Fact]
    public async Task A_package_with_more_than_65534_entries_has_its_zip64_end_records_and_reads_back_whole()
    {
        const int Count = ushort.MaxValue + 2;
        var output = new ForwardOnlyStream();
        await using (var zip = new PackageZipWriter(output, Modified))
        {
            for (var index = 0; index < Count; index++)
            {
                await zip.WriteAsync($"pruebas/{index:D6}.json", Encoding.ASCII.GetBytes($"{{\"i\":{index}}}"), Token);
            }

            (await zip.FinishAsync(Token)).Entries.ShouldBe(Count);
        }

        var bytes = output.Bytes;
        var end = EndRecord(bytes);
        (end.Zip64, end.Entries).ShouldBe((true, (ushort)0xFFFF));
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        archive.Entries.Count.ShouldBe(Count);
        Encoding.ASCII.GetString(Content(archive, $"pruebas/{Count - 1:D6}.json")).ShouldBe($"{{\"i\":{Count - 1}}}");
    }

    [Fact]
    public async Task A_path_out_of_the_package_or_twice_in_any_case_or_two_entries_open_at_once_are_refused()
    {
        await using var zip = new PackageZipWriter(new ForwardOnlyStream(), Modified);
        Should.Throw<ArgumentException>(() => zip.Open("../fuera.txt"));
        Should.Throw<ArgumentException>(() => zip.Open("datos\\jornadas.csv"));
        Should.Throw<ArgumentException>(() => zip.Open("/manifest.json"));
        await zip.WriteAsync("LEEME.txt", "a"u8.ToArray(), Token);
        Should.Throw<ArgumentException>(() => zip.Open("leeme.txt"));
        var open = zip.Open("datos/a.csv");
        Should.Throw<InvalidOperationException>(() => zip.Open("datos/b.csv"));
        await open.CommitAsync(Token);
        await open.DisposeAsync();
        Should.Throw<ArgumentOutOfRangeException>(() => new PackageZipWriter(new ForwardOnlyStream(), new LocalDateTime(1979, 12, 31, 0, 0)));
    }

    [Fact]
    public async Task An_entry_abandoned_or_a_write_that_failed_leaves_a_package_that_no_reader_opens_and_that_takes_nothing_more()
    {
        // An entry disposed without its commit: the package is broken for good, and what was written has no end record.
        var abandoned = new ForwardOnlyStream();
        await using (var zip = new PackageZipWriter(abandoned, Modified))
        {
            await zip.WriteAsync("LEEME.txt", "a"u8.ToArray(), Token);
            var upload = zip.Open("datos/jornadas.csv");
            await using (upload)
            {
                await upload.Content.WriteAsync(new byte[10_000], Token);
            }

            await Should.ThrowAsync<InvalidOperationException>(() => zip.FinishAsync(Token));
            Should.Throw<InvalidOperationException>(() => zip.Open("datos/marcajes.csv"));
        }

        Should.Throw<InvalidDataException>(() => new ZipArchive(new MemoryStream(abandoned.Bytes), ZipArchiveMode.Read));

        // The storage fails half-way: the writer is broken too.
        var failing = new FailingStream(failAfter: 100);
        await using (var zip = new PackageZipWriter(failing, Modified))
        {
            await Should.ThrowAsync<IOException>(() => zip.WriteAsync("datos/jornadas.csv", RandomNumberGenerator.GetBytes(100_000), Token));
            await Should.ThrowAsync<InvalidOperationException>(() => zip.WriteAsync("LEEME.txt", "a"u8.ToArray(), Token));
            await Should.ThrowAsync<InvalidOperationException>(() => zip.FinishAsync(Token));
        }

        // A package disposed before it is finished never gets its end record either.
        var unfinished = new ForwardOnlyStream();
        await using (var zip = new PackageZipWriter(unfinished, Modified))
        {
            await zip.WriteAsync("LEEME.txt", "a"u8.ToArray(), Token);
        }

        Should.Throw<InvalidDataException>(() => new ZipArchive(new MemoryStream(unfinished.Bytes), ZipArchiveMode.Read));
    }

    [Fact]
    public async Task A_write_that_failed_is_the_failure_that_propagates_even_through_a_writer_that_flushes_as_it_is_disposed()
    {
        // A StreamWriter with a BOM, as the writer of a CSV: its first flush writes the BOM, whose write fails at the local header of the entry (the
        // storage, or a cancellation), with the line still in the StreamWriter. Disposing it flushes that line into the broken entry, which takes it
        // without writing it, so the failure of the storage is the one that propagates, not a refusal of the entry.
        var failing = new FailingStream(failAfter: 10);
        await using (var zip = new PackageZipWriter(failing, Modified))
        {
            var upload = zip.Open("datos/jornadas.csv");
            await using (upload)
            {
                await Should.ThrowAsync<IOException>(async () =>
                {
                    var text = new StreamWriter(upload.Content, new UTF8Encoding(true), bufferSize: 4096, leaveOpen: true);
                    await using (text)
                    {
                        await text.WriteAsync("2027-03-01,480\r\n".AsMemory(), Token);
                        await text.FlushAsync(Token);
                    }
                });

                // The entry and the package stay refused.
                await Should.ThrowAsync<InvalidOperationException>(() => upload.CommitAsync(Token));
            }

            await Should.ThrowAsync<InvalidOperationException>(() => zip.FinishAsync(Token));
        }

        failing.Bytes.ShouldBeEmpty("nothing reached the storage after its failure");
    }

    [Fact]
    public async Task A_package_with_its_manifest_and_its_signature_is_no_zip_until_it_is_finished()
    {
        // Disposed after manifest.jws, before FinishAsync (the writer of the package, when its result cannot be returned): every entry and its signature
        // are written, but not the end record, so no reader opens it and no manifest.jws is read from it.
        var unfinished = new ForwardOnlyStream();
        await using (var zip = new PackageZipWriter(unfinished, Modified))
        {
            await SignedEntriesAsync(zip);
        }

        var bytes = unfinished.Bytes;
        Encoding.ASCII.GetString(bytes).ShouldContain("manifest.jws", Case.Sensitive, "its entry is written");
        Should.Throw<InvalidDataException>(() => new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read));

        // The storage fails while the central directory is written: what it kept is the same entries without an end record, and the writer is broken.
        var failing = new FailingStream(failAfter: bytes.Length + 10);
        await using (var zip = new PackageZipWriter(failing, Modified))
        {
            await SignedEntriesAsync(zip);
            await Should.ThrowAsync<IOException>(() => zip.FinishAsync(Token));
            await Should.ThrowAsync<InvalidOperationException>(() => zip.FinishAsync(Token));
        }

        Convert.ToHexString(failing.Bytes).ShouldBe(Convert.ToHexString(bytes));
        Should.Throw<InvalidDataException>(() => new ZipArchive(new MemoryStream(failing.Bytes), ZipArchiveMode.Read));

        static async Task SignedEntriesAsync(PackageZipWriter zip)
        {
            await zip.WriteAsync("datos/jornadas.csv", "2027-03-01,480\r\n"u8.ToArray(), Token);
            await zip.WriteAsync("manifest.json", "{}"u8.ToArray(), Token);
            await zip.WriteAsync("manifest.jws", "{}"u8.ToArray(), Token);
        }
    }

    private static async Task<byte[]> PackageAsync(LocalDateTime modified)
    {
        var output = new ForwardOnlyStream();
        await using (var zip = new PackageZipWriter(output, modified))
        {
            await zip.WriteAsync("LEEME.txt", "Léeme"u8.ToArray(), Token);
            await zip.WriteAsync("datos/jornadas.csv", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("2027-03-01,480\r\n", 2_000))), Token);
            await zip.WriteAsync("manifest.json", "{}"u8.ToArray(), Token);
            await zip.FinishAsync(Token);
        }

        return output.Bytes;
    }

    private static byte[] Content(ZipArchive archive, string path)
    {
        using var stream = archive.GetEntry(path).ShouldNotBeNull().Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    // The version made by, the version needed, the flags and the method of each header of the central directory.
    private static List<(ushort MadeBy, ushort Needed, ushort Flags, ushort Method)> CentralHeaders(byte[] bytes)
    {
        var end = EndRecord(bytes);
        var headers = new List<(ushort, ushort, ushort, ushort)>();
        var at = (int)end.DirectoryOffset;
        while (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) == 0x02014b50)
        {
            var header = bytes.AsSpan(at);
            headers.Add((
                BinaryPrimitives.ReadUInt16LittleEndian(header[4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(header[6..]),
                BinaryPrimitives.ReadUInt16LittleEndian(header[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(header[10..])));
            at += 46 + BinaryPrimitives.ReadUInt16LittleEndian(header[28..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[30..])
                + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
        }

        return headers;
    }

    // The end record (the last 22 bytes: no comment), and whether a Zip64 locator is right before it.
    private static (ushort Entries, uint DirectoryOffset, bool Zip64) EndRecord(byte[] bytes)
    {
        var end = bytes.AsSpan(bytes.Length - 22);
        BinaryPrimitives.ReadUInt32LittleEndian(end).ShouldBe(0x06054b50u);
        var zip64 = bytes.Length >= 42 && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(bytes.Length - 42)) == 0x07064b50;
        return (BinaryPrimitives.ReadUInt16LittleEndian(end[10..]), BinaryPrimitives.ReadUInt32LittleEndian(end[16..]), zip64);
    }

    // A storage that fails once more than failAfter bytes were written; it keeps the bytes it took.
    private sealed class FailingStream(int failAfter) : Stream
    {
        private readonly MemoryStream kept = new();

        private long written;

        public byte[] Bytes => kept.ToArray();

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Take(count);
            kept.Write(buffer, offset, count);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Take(buffer.Length);
            kept.Write(buffer.Span);
            return ValueTask.CompletedTask;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                kept.Dispose();
            }

            base.Dispose(disposing);
        }

        private void Take(int count)
        {
            written += count;
            if (written > failAfter)
            {
                throw new IOException("The storage failed.");
            }
        }
    }
}
