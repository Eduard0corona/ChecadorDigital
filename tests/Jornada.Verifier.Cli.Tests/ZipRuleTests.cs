using System.Text;
using Shouldly;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>
/// The rules of the reading of a ZIP (<see cref="PackageSource.FromZip"/>; ADR-IMP-012 point 14; BLK-F1-031 part 31b-1) on ZIPs written byte by byte:
/// names (code page 437 without the UTF-8 flag, strict UTF-8 with it), the CRC-32, encrypted and patched entries, the methods, the local header, the
/// Info-ZIP Unicode Path field, data longer or shorter than its size, repeated and directory entries, <c>..</c>, Zip64, files that are not a ZIP, and a
/// decompression bomb. The cases and their names are the ones of <c>_zip_rule_cases</c> of the reference verifier in Python, which checks them on its
/// own (<c>check-vectors vectors/verify-v1</c>); <see cref="PythonParityTests"/> also reads its bytes here.
/// </summary>
public sealed class ZipRuleTests
{
    private static readonly byte[] Text = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("contenido de prueba\n", 20)));

    public static TheoryData<string> Names => [.. Cases().Select(static item => item.Name)];

    /// <summary>The cases: their name, the bytes of the ZIP and what is expected (null: not a ZIP that can be read; else each path with its bytes, or
    /// null for an entry that cannot be read).</summary>
    internal static List<(string Name, byte[] Zip, List<(string Path, byte[]? Content)>? Expected)> Cases()
    {
        var entry = new ZipEntry("a.txt"u8.ToArray(), Text);
        var deflated = ZipBuilder.Deflate(Text);
        var damaged = (byte[])deflated.Clone();
        damaged[0] = 0xFF;
        var one = ZipBuilder.Build([entry]);
        var end = (byte[])[.. ZipBuilder.U32(0x06054b50), .. new byte[18]];
        var markers = (byte[])[
            .. one.AsSpan(0, one.Length - 22), .. ZipBuilder.U32(0x06054b50), .. ZipBuilder.U16(0), .. ZipBuilder.U16(0), .. ZipBuilder.U16(1), .. ZipBuilder.U16(1),
            .. ZipBuilder.U32(ZipBuilder.Marker32), .. one.AsSpan(one.Length - 6),
        ];
        var unreadable = Expect(("a.txt", null));
        return
        [
            ("stored and deflated", ZipBuilder.Build([entry with { Method = ZipBuilder.Stored }, new ZipEntry("b/c.txt"u8.ToArray(), Text)]),
                Expect(("a.txt", Text), ("b/c.txt", Text))),
            ("empty archive", end, []),
            ("empty entry", ZipBuilder.Build([new ZipEntry("vacio"u8.ToArray(), []), new ZipEntry("vacio2"u8.ToArray(), []) { Method = ZipBuilder.Stored }]),
                Expect(("vacio", []), ("vacio2", []))),
            ("name without the UTF-8 flag is code page 437", ZipBuilder.Build([entry with { Name = [0x80, 0xA4, 0xE1, .. ".txt"u8] }]), Expect(("Çñß.txt", Text))),
            ("name with the UTF-8 flag", ZipBuilder.Build([entry with { Name = Encoding.UTF8.GetBytes("ñ.txt"), Flags = ZipBuilder.Utf8Flag }]), Expect(("ñ.txt", Text))),
            ("name with the UTF-8 flag that is not UTF-8", ZipBuilder.Build([entry with { Name = [0xA4, .. ".txt"u8], Flags = ZipBuilder.Utf8Flag }]), null),
            ("name with the UTF-8 flag that encodes a surrogate", ZipBuilder.Build([entry with { Name = [0xED, 0xA0, 0x80, .. ".txt"u8], Flags = ZipBuilder.Utf8Flag }]), null),
            ("name with the UTF-8 flag in an overlong form", ZipBuilder.Build([entry with { Name = [0xC0, 0xAF, .. ".txt"u8], Flags = ZipBuilder.Utf8Flag }]), null),
            ("entries of directories are left out", ZipBuilder.Build([new ZipEntry("d/"u8.ToArray(), []), entry with { Name = "d/a.txt"u8.ToArray() }]), Expect(("d/a.txt", Text))),
            ("a repeated entry is listed twice", ZipBuilder.Build([entry, entry]), Expect(("a.txt", Text), ("a.txt", Text))),
            ("names with .., a backslash, NUL and an absolute path are names",
                ZipBuilder.Build([entry with { Name = "../a.txt"u8.ToArray() }, entry with { Name = "b\\c.txt"u8.ToArray() }, entry with { Name = "d\0e"u8.ToArray() }, entry with { Name = "/f"u8.ToArray() }]),
                Expect(("../a.txt", Text), ("b\\c.txt", Text), ("d\0e", Text), ("/f", Text))),
            ("comment of the archive", ZipBuilder.Build([entry], comment: "comentario"u8.ToArray()), Expect(("a.txt", Text))),
            ("Zip64 records and fields", ZipBuilder.Build([entry, entry with { Name = "b.txt"u8.ToArray(), Method = ZipBuilder.Stored }], zip64: true),
                Expect(("a.txt", Text), ("b.txt", Text))),
            ("CRC-32 that does not match", ZipBuilder.Build([entry with { Crc = ZipBuilder.Crc32(Text) ^ 1 }]), unreadable),
            ("CRC-32 that does not match, stored", ZipBuilder.Build([entry with { Method = ZipBuilder.Stored, Crc = ZipBuilder.Crc32(Text) ^ 1 }]), unreadable),
            ("encrypted", ZipBuilder.Build([entry with { Flags = 1 }]), unreadable),
            ("encrypted in the local header only", ZipBuilder.Build([entry with { LocalFlags = 1 }]), unreadable),
            ("patched data (bit 5)", ZipBuilder.Build([entry with { Flags = 1 << 5 }]), unreadable),
            ("strong encryption (bit 6)", ZipBuilder.Build([entry with { Flags = 1 << 6 }]), unreadable),
            ("Deflate64", ZipBuilder.Build([entry with { Method = 9, Compressed = deflated }]), unreadable),
            ("BZIP2", ZipBuilder.Build([entry with { Method = 12, Compressed = deflated }]), unreadable),
            ("method of the local header", ZipBuilder.Build([entry with { LocalMethod = ZipBuilder.Stored }]), unreadable),
            ("stored with another compressed size", ZipBuilder.Build([entry with { Method = ZipBuilder.Stored, CompressedSize = Text.Length - 1 }]), unreadable),
            ("name of the local header", ZipBuilder.Build([entry with { LocalName = "b.txt"u8.ToArray() }]), unreadable),
            ("Info-ZIP Unicode Path field", ZipBuilder.Build([entry with { Extra = [.. ZipBuilder.U16(0x7075), .. ZipBuilder.U16(1), 1] }]), unreadable),
            ("other extra fields", ZipBuilder.Build([entry with { Extra = [.. ZipBuilder.U16(0x5455), .. ZipBuilder.U16(5), 1, 0, 0, 0, 0] }]), Expect(("a.txt", Text))),
            ("data longer than its size", ZipBuilder.Build([entry with { Size = Text.Length - 1 }]), unreadable),
            ("data shorter than its size", ZipBuilder.Build([entry with { Size = Text.Length + 1 }]), unreadable),
            ("Deflate cut", ZipBuilder.Build([entry with { Compressed = deflated[..(deflated.Length / 2)] }]), unreadable),
            ("Deflate damaged", ZipBuilder.Build([entry with { Compressed = damaged }]), unreadable),
            ("Deflate with bytes after its end", ZipBuilder.Build([entry with { Compressed = [.. deflated, .. "resto"u8] }]), Expect(("a.txt", Text))),
            ("not a ZIP", "PK\u0003\u0004 no es un ZIP"u8.ToArray(), null),
            ("empty file", [], null),
            ("bytes after the end record", [.. one, (byte)'x'], null),
            ("bytes before the archive", [(byte)'x', .. one], null),
            ("an entry more than the central directory holds", ZipBuilder.Build([entry], entriesOnDisk: 2), null),
            ("an entry less than the central directory holds", ZipBuilder.Build([entry, entry], entriesOnDisk: 1), null),
            ("an entry on another disk", ZipBuilder.Build([entry with { Disk = 1 }]), null),
            ("an extra field cut", ZipBuilder.Build([entry with { Extra = [.. ZipBuilder.U16(0x5455), .. ZipBuilder.U16(9), 1] }]), null),
            ("two Zip64 fields", ZipBuilder.Build([entry with { Extra = [.. ZipBuilder.U16(1), .. ZipBuilder.U16(24), .. ZipBuilder.U64((ulong)Text.Length), .. ZipBuilder.U64((ulong)deflated.Length), .. ZipBuilder.U64(0)] }], zip64: true), null),
            ("Zip64 markers without a Zip64 record", markers, null),
        ];
    }

    /// <summary>What the source gives for a ZIP: null when it is not a ZIP that can be read, else each path with its bytes or null if it cannot be read.</summary>
    internal static List<(string Path, byte[]? Content)>? Read(byte[] zip)
    {
        using var archive = new MemoryStream(zip, writable: false);
        PackageSource source;
        try
        {
            source = PackageSource.FromZip(archive);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        var found = new List<(string Path, byte[]? Content)>();
        for (var index = 0; index < source.Paths.Count; index++)
        {
            try
            {
                using var stream = source.Open(index)!;
                using var copy = new MemoryStream();
                var buffer = new byte[7];
                for (int read; (read = stream.Read(buffer)) > 0;)
                {
                    copy.Write(buffer, 0, read);
                }

                found.Add((source.Paths[index], copy.ToArray()));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException)
            {
                found.Add((source.Paths[index], null));
            }
        }

        return found;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void ZIP_rule(string name)
    {
        var (_, zip, expected) = Cases().Single(item => item.Name == name);
        Shown(Read(zip)).ShouldBe(Shown(expected), name);
    }

    [Fact]
    public void A_file_that_is_not_a_ZIP_is_exit_code_1_without_a_report_and_an_entry_that_cannot_be_read_is_a_finding_of_the_report()
    {
        using var folder = new TempFolder();
        foreach (var (name, zip, expected) in Cases())
        {
            var path = folder.Write("caso.zip", zip);
            var (code, output, error) = Cli.Run(path, "--json");
            if (expected is null)
            {
                (code, output.Length).ShouldBe((1, 0), name);
                error.ShouldContain("no es un ZIP que se pueda leer", Case.Sensitive, name);
            }
            else
            {
                // No manifest.json in these ZIPs: a report of MissingManifest, whose entries are never opened (PythonParityTests compares its bytes).
                (code, error).ShouldBe((1, string.Empty), name);
                Cli.Text(output).ShouldContain("""{"code":"MissingManifest","path":"manifest.json"}""", Case.Sensitive, name);
            }
        }
    }

    [Fact]
    public void An_entry_that_cannot_be_read_inside_the_package_stays_a_finding_and_the_report_names_it()
    {
        // The intact package of the vectors, with the CRC-32 of datos/marcajes.csv broken and manifest.jws encrypted: both UnreadableEntry, exit code 1.
        var vector = Vectors.Case("intact, with the published keys");
        var entries = Vectors.Entries(vector).Select(static item => new ZipEntry(Encoding.UTF8.GetBytes(item.Path), item.Content) switch
        {
            { } entry when item.Path == "datos/marcajes.csv" => entry with { Crc = ZipBuilder.Crc32(item.Content) ^ 1 },
            { } entry when item.Path == "manifest.jws" => entry with { Flags = 1 },
            { } entry => entry,
        }).ToList();
        using var folder = new TempFolder();
        var path = folder.Write("paquete.zip", ZipBuilder.Build(entries));
        var jwks = folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks("published")));

        var (code, output, error) = Cli.Run(path, "--jwks", jwks, "--json");

        (code, error).ShouldBe((1, string.Empty));
        var report = Cli.Text(output);
        report.ShouldContain("""{"code":"UnreadableEntry","path":"datos/marcajes.csv"}""");
        report.ShouldContain("""{"code":"UnreadableEntry","path":"manifest.jws"}""");
    }

    [Fact]
    public void The_error_of_a_damaged_end_comes_in_the_read_after_the_last_byte_whatever_the_size_of_the_reads()
    {
        foreach (var method in new[] { ZipBuilder.Stored, ZipBuilder.Deflated })
        {
            foreach (var chunk in new[] { 1, 7, Text.Length, 65536 })
            {
                using var archive = new MemoryStream(ZipBuilder.Build([new ZipEntry("a.txt"u8.ToArray(), Text) { Method = method, Crc = ZipBuilder.Crc32(Text) ^ 1 }]));
                using var stream = PackageSource.FromZip(archive).Open(0)!;
                var buffer = new byte[chunk];
                var given = 0;
                var error = Should.Throw<InvalidDataException>(() =>
                {
                    for (int read; (read = stream.Read(buffer)) > 0;)
                    {
                        given += read;
                    }
                });

                (given, error.Message).ShouldBe((Text.Length, "The CRC-32 of the entry is not the one of its central directory record."), $"method {method}, reads of {chunk}");
            }
        }
    }

    [Fact]
    public void A_decompression_bomb_is_inflated_only_as_far_as_it_is_read()
    {
        // 128 MiB of zeros declared as such (about 128 KiB of Deflate): reading 11 bytes reads a few KiB of the archive (DeflateStream reads its input
        // 8 KiB at a time).
        const int size = 128 * 1024 * 1024;
        var bomb = ZipBuilder.Deflate(new byte[size]);
        bomb.Length.ShouldBeGreaterThan(96 * 1024);
        using var archive = new CountingStream(ZipBuilder.Build([new ZipEntry("bomba"u8.ToArray(), []) { Compressed = bomb, Size = size, Crc = 0 }]));
        var source = PackageSource.FromZip(archive);
        archive.ReadBytes = 0;

        using (var stream = source.Open(0)!)
        {
            var buffer = new byte[11];
            stream.ReadAtLeast(buffer, 11).ShouldBe(11);
            buffer.ShouldAllBe(static value => value == 0);
        }

        archive.ReadBytes.ShouldBeLessThan(32 * 1024);
    }

    [Fact]
    public void A_bomb_listed_in_the_manifest_is_read_up_to_one_byte_past_its_listed_size()
    {
        // The intact package with marcajes.csv replaced by 128 MiB of zeros: SizeMismatch after reading its listed size plus one byte, not 128 MiB.
        const int size = 128 * 1024 * 1024;
        var bomb = ZipBuilder.Deflate(new byte[size]);
        var vector = Vectors.Case("intact, with the published keys");
        var entries = Vectors.Entries(vector).Select(item => item.Path == "datos/marcajes.csv"
            ? new ZipEntry(Encoding.UTF8.GetBytes(item.Path), []) { Compressed = bomb, Size = size, Crc = 0 }
            : new ZipEntry(Encoding.UTF8.GetBytes(item.Path), item.Content)).ToList();
        using var archive = new CountingStream(ZipBuilder.Build(entries));
        var source = PackageSource.FromZip(archive);
        archive.ReadBytes = 0;

        var report = PackageVerifierV1.Verify(source, null);

        report.Steps[0].Findings.ShouldBe([new VerifyFindingV1(VerifyFindingCode.SizeMismatch, "datos/marcajes.csv")]);
        archive.ReadBytes.ShouldBeLessThan(archive.Length - (bomb.Length / 2), "the other entries are read whole, the bomb only its first KiB");
    }

    [Fact]
    public void Every_case_of_the_vectors_read_from_a_ZIP_written_by_dotnet_gives_the_report_of_the_vectors()
    {
        // ZipArchive (an exporter in .NET) writes them; the CLI reads them with its own reader. An unreadable entry is a case of a source in memory.
        using var folder = new TempFolder();
        var checkedCases = 0;
        foreach (var vector in Vectors.Cases.Select(static item => item!.AsObject()).Where(static item => item["unreadable"]!.AsArray().Count == 0))
        {
            if (vector["maxEntryBytes"] is not null)
            {
                continue; // The CLI reads up to the default limit; the library's own tests check the cases of another limit.
            }

            var name = vector["name"]!.GetValue<string>();
            var path = folder.Write("paquete.zip", Vectors.Zip(Vectors.Entries(vector)));
            List<string> arguments = [path, "--json"];
            if (vector["jwks"]?.GetValue<string>() is { } keys)
            {
                arguments.AddRange(["--jwks", folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks(keys)))]);
            }

            var (code, output, error) = Cli.Run([.. arguments]);
            Cli.Text(output).ShouldBe(Vectors.Report(vector, VerifyCommand.Tool) + "\n", name);
            (code, error).ShouldBe((vector["expected"]!["exitCode"]!.GetValue<int>(), string.Empty), name);
            checkedCases++;
        }

        checkedCases.ShouldBeGreaterThan(80);
    }

    private static List<(string Path, byte[]? Content)> Expect(params (string Path, byte[]? Content)[] entries) => [.. entries];

    private static string Shown(List<(string Path, byte[]? Content)>? entries) => entries is null
        ? "not a ZIP"
        : string.Join("; ", entries.Select(static entry => $"{entry.Path.Replace("\0", "\\0", StringComparison.Ordinal)} = {(entry.Content is null ? "unreadable" : Convert.ToHexString(entry.Content))}"));

    /// <summary>A ZIP in memory that counts the bytes read from it. Only the array overload: MemoryStream sends the span one of a derived type through
    /// it, so each byte is counted once.</summary>
    private sealed class CountingStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        internal long ReadBytes { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            ReadBytes += read;
            return read;
        }
    }
}
