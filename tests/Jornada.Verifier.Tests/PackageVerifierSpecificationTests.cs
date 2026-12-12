using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-045 for <see cref="PackageVerifierV1"/> and <see cref="VerifyReportV1"/> (BLK-F1-031 parts 31a-1 and 31a-2, ADR-IMP-012), beyond the golden vectors of
/// <c>vectors/verify-v1</c>: it never throws for what a package holds, it agrees with <see cref="ManifestV1.VerifyFiles"/> on every case of
/// <c>vectors/package-v1/files.json</c>, and the report refuses what is out of its form.
/// </summary>
public sealed class PackageVerifierSpecificationTests
{
    [Fact]
    public void TST_045_any_byte_of_any_entry_changed_or_cut_is_a_break_and_never_an_exception()
    {
        var (vectors, package) = Package();
        var jwks = Published(vectors);
        for (var entry = 0; entry < package.Count; entry++)
        {
            var content = package[entry].Content;
            List<byte[]> variants = [[], content[..^1], [.. content, 0x0A]];
            foreach (var position in new[] { 0, content.Length / 2, content.Length - 1 })
            {
                var flipped = (byte[])content.Clone();
                flipped[position] ^= 0x20;
                variants.Add(flipped);
            }

            foreach (var variant in variants)
            {
                var changed = package.Select((item, index) => index == entry ? (item.Path, variant) : item).ToList();

                var report = PackageVerifierV1.Verify(VerifyVectors.Source(changed, []), jwks);

                report.ExitCode.ShouldBe(VerifyReportV1.MismatchExitCode, package[entry].Path);
                report.FirstBreak.ShouldNotBeNull(package[entry].Path);
                Jcs.IsCanonical(report.Canonicalize()).ShouldBeTrue(package[entry].Path);
            }
        }
    }

    [Fact]
    public void TST_045_the_verifier_agrees_with_VerifyFiles_on_every_files_case_of_package_v1()
    {
        var files = Load("package-v1", "files.json");
        var manifestText = files["manifest"]!.GetValue<string>();
        var manifest = ManifestV1.Parse(Encoding.UTF8.GetBytes(manifestText));
        var package = Pairs(files["package"]!);
        string[] fileCodes = [nameof(VerifyFindingCode.MissingFile), nameof(VerifyFindingCode.ExtraFile), nameof(VerifyFindingCode.SizeMismatch), nameof(VerifyFindingCode.Sha256Mismatch)];
        var cases = files["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThan(20);
        foreach (var vector in cases.Select(static vector => vector!.AsObject()))
        {
            var name = vector["name"]!.GetValue<string>();
            var removed = VerifyVectors.Strings(vector["remove"]!);
            var replaced = Pairs(vector["replace"]!).ToDictionary(static entry => entry.Path, static entry => entry.Content, StringComparer.Ordinal);
            List<(string Path, byte[] Content)> entries =
            [
                .. package.Where(entry => !removed.Contains(entry.Path))
                    .Select(entry => replaced.TryGetValue(entry.Path, out var content) ? (entry.Path, content) : entry),
                .. Pairs(vector["add"]!),
            ];
            if (!entries.Any(static entry => entry.Path == PackageV1.ManifestPath))
            {
                entries.Add((PackageV1.ManifestPath, Encoding.UTF8.GetBytes(manifestText)));
            }

            var verdict = ManifestV1.VerifyFiles(
                manifest,
                [.. entries.Select(static entry => entry.Path)],
                wanted => entries.Where(entry => entry.Path == wanted).Select(static entry => new MemoryStream(entry.Content)).FirstOrDefault());
            var report = PackageVerifierV1.Verify(VerifyVectors.Source(entries, []), null);

            // The first finding of the files, in the order of the paths, is the first break of VerifyFiles: a path twice is its ExtraFile.
            var first = report.Steps[0].Findings
                .Select(static finding => (finding.Path, Code: finding.Code == VerifyFindingCode.DuplicateEntry ? nameof(VerifyFindingCode.ExtraFile) : finding.Code.ToString()))
                .FirstOrDefault(finding => fileCodes.Contains(finding.Code));
            (first.Path, first.Code).ShouldBe((verdict.Path, verdict.Break?.ToString()), name);
        }
    }

    [Fact]
    public void TST_045_a_path_with_a_lone_surrogate_is_written_with_U_FFFD_and_a_pair_as_it_is()
    {
        var (vectors, package) = Package();
        List<(string Path, byte[] Content)> entries = [.. package, ("datos/\ud800x.csv", [1]), ("datos/\U0001F600.csv", [2]), ("\udc00", [3])];

        var report = PackageVerifierV1.Verify(VerifyVectors.Source(entries, []), Published(vectors));

        report.Steps[0].Findings.Select(static finding => (finding.Code, finding.Path))
            .ShouldBe([(VerifyFindingCode.ExtraFile, "datos/\U0001F600.csv"), (VerifyFindingCode.ExtraFile, "datos/�x.csv"), (VerifyFindingCode.ExtraFile, "�")]);
        Jcs.IsCanonical(report.Canonicalize()).ShouldBeTrue();
    }

    [Fact]
    public void TST_045_a_null_stream_is_an_entry_that_cannot_be_read_and_any_other_exception_of_the_source_propagates()
    {
        var (vectors, package) = Package();
        var paths = package.Select(static entry => entry.Path).ToList();
        var marcajes = paths.IndexOf("datos/marcajes.csv");

        var report = PackageVerifierV1.Verify(
            new PackageSource(paths, index => index == marcajes ? null : new MemoryStream(package[index].Content)), Published(vectors));

        report.FirstBreak.ShouldBe(new VerifyBreakV1(VerifyStep.Files, new VerifyFindingV1(VerifyFindingCode.UnreadableEntry, "datos/marcajes.csv")));
        foreach (var exception in new Exception[] { new InvalidDataException(), new NotSupportedException(), new UnauthorizedAccessException(), new EndOfStreamException() })
        {
            PackageVerifierV1.Verify(new PackageSource(paths, index => index == marcajes ? throw exception : new MemoryStream(package[index].Content)), null)
                .FirstBreak!.Finding.Code.ShouldBe(VerifyFindingCode.UnreadableEntry, exception.GetType().Name);
        }

        Should.Throw<InvalidOperationException>(() =>
            PackageVerifierV1.Verify(new PackageSource(paths, index => index == marcajes ? throw new InvalidOperationException() : new MemoryStream(package[index].Content)), null));
    }

    [Fact]
    public void TST_045_the_verifier_opens_each_entry_at_most_once_and_reads_a_listed_file_at_most_one_byte_past_its_size()
    {
        var (vectors, package) = Package();
        List<(string Path, byte[] Content)> entries = [.. package.Select(static entry => entry.Path == "LEEME.txt" ? (entry.Path, new byte[1 << 20]) : entry)];
        var opened = new int[entries.Count];
        var streams = new Dictionary<int, CountingStream>();

        var report = PackageVerifierV1.Verify(
            new PackageSource([.. entries.Select(static entry => entry.Path)], index =>
            {
                opened[index]++;
                var stream = new CountingStream(entries[index].Content);
                streams[index] = stream;
                return stream;
            }),
            Published(vectors));

        report.FirstBreak!.Finding.ShouldBe(new VerifyFindingV1(VerifyFindingCode.SizeMismatch, "LEEME.txt"));
        opened.ShouldAllBe(static count => count == 1);
        streams.Values.ShouldAllBe(static stream => stream.Disposed);
        var listed = package.Single(static entry => entry.Path == "LEEME.txt").Content.Length;
        streams[entries.FindIndex(static entry => entry.Path == "LEEME.txt")].BytesRead.ShouldBe(listed + 1);
    }

    [Fact]
    public void TST_045_a_stream_that_fails_after_the_listed_size_is_SizeMismatch_in_step_1_whatever_the_folder_and_unreadable_for_the_step_that_reads_it_whole()
    {
        // 31b-1, from the review of #360: a ZIP entry longer than listed and damaged at its end (its CRC-32 is checked in the read after its last byte).
        // Step 1 judges the listed size plus one byte, as Compare does for any file outside ledger/: SizeMismatch. Step 3, which reads the ledger file
        // whole, cannot: UnreadableEntry at the first seq of its chain. A failure inside the listed size is UnreadableEntry for both.
        var (vectors, package) = Package();
        var paths = package.Select(static entry => entry.Path).ToList();
        var ledger = paths.Where(static path => path.StartsWith("ledger/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).First();
        PackageSource Source(string path, byte[] content, int failAt) => new(paths, index => paths[index] == path
            ? new FailingStream(content, failAt)
            : new MemoryStream(package[index].Content, writable: false));
        byte[] Longer(string path)
        {
            var content = package[paths.IndexOf(path)].Content;
            return [.. content, .. content.AsSpan(0, content.AsSpan().IndexOf((byte)'\n') + 1)];
        }

        var longer = Longer(ledger);
        var after = PackageVerifierV1.Verify(Source(ledger, longer, longer.Length), Published(vectors));
        after.Steps[0].Findings.ShouldBe([new VerifyFindingV1(VerifyFindingCode.SizeMismatch, ledger)]);
        var walked = after.Steps[2].Findings.ShouldHaveSingleItem();
        (walked.Code, walked.Path, walked.Seq, walked.FromSeq).ShouldBe((VerifyFindingCode.UnreadableEntry, ledger, 1L, 1L));

        var listed = package[paths.IndexOf(ledger)].Content;
        var inside = PackageVerifierV1.Verify(Source(ledger, listed, listed.Length / 2), Published(vectors));
        inside.Steps[0].Findings.ShouldBe([new VerifyFindingV1(VerifyFindingCode.UnreadableEntry, ledger)]);
        inside.Steps[2].Findings.ShouldHaveSingleItem().Code.ShouldBe(VerifyFindingCode.UnreadableEntry);

        var data = Longer("datos/marcajes.csv");
        PackageVerifierV1.Verify(Source("datos/marcajes.csv", data, data.Length), Published(vectors)).Steps[0].Findings
            .ShouldBe([new VerifyFindingV1(VerifyFindingCode.SizeMismatch, "datos/marcajes.csv")]);
    }

    [Fact]
    public void TST_045_steps_1_to_5_pass_on_an_intact_package_and_step_6_is_not_implemented_so_it_is_incomplete_until_it_is()
    {
        var (vectors, package) = Package();

        var report = PackageVerifierV1.Verify(VerifyVectors.Source(package, []), Published(vectors));

        report.Steps.Select(static step => step.Step).ShouldBe(Enum.GetValues<VerifyStep>());
        report.Steps.Take(5).ShouldAllBe(static step => step.Status == VerifyStatus.Passed);
        report.Steps[5].Status.ShouldBe(VerifyStatus.NotEvaluated);
        report.Steps[5].Reason.ShouldBe(VerifyReason.NotImplemented);
        report.Verdict.ShouldBe(VerifyVerdict.Incomplete);
        report.ExitCode.ShouldBe(VerifyReportV1.IncompleteExitCode);
        report.FirstBreak.ShouldBeNull();
        report.ChainBreak.ShouldBeNull();
        report.Package.Kid.ShouldBe("export-signing-v1");
        report.Package.VerificationCode.ShouldBe("K9M4-XP3D-V7Q2");
    }

    [Fact]
    public void TST_045_the_options_and_the_source_out_of_their_form_are_faults_of_the_caller()
    {
        var (_, package) = Package();
        var source = VerifyVectors.Source(package, []);

        Should.Throw<ArgumentNullException>(() => PackageVerifierV1.Verify(null!, null));
        Should.Throw<ArgumentException>(() => PackageVerifierV1.Verify(new PackageSource([null!], static _ => null), null));
        Should.Throw<ArgumentException>(() => PackageVerifierV1.Verify(source, null, new PackageVerifierOptions { Tool = "jornada verify" }));
        Should.Throw<ArgumentException>(() => PackageVerifierV1.Verify(source, null, new PackageVerifierOptions { Tool = "" }));
        Should.Throw<ArgumentException>(() => PackageVerifierV1.Verify(source, null, new PackageVerifierOptions { Tool = new string('a', VerifyReportV1.MaxToolLength + 1) }));
        Should.Throw<ArgumentException>(() => PackageVerifierV1.Verify(source, null, new PackageVerifierOptions { Tool = "jornada-verify/1.0.0-ñ" }));
        Should.Throw<ArgumentException>(() => PackageVerifierV1.Verify(source, null, new PackageVerifierOptions { MaxEntryBytes = -1 }));
        PackageVerifierV1.Verify(source, null, new PackageVerifierOptions { Tool = new string('a', VerifyReportV1.MaxToolLength) }).ExitCode.ShouldBe(3);
        PackageVerifierV1.Verify(source, null, new PackageVerifierOptions { MaxEntryBytes = 0 }).FirstBreak!.Finding.Code.ShouldBe(VerifyFindingCode.TooLarge);
    }

    [Fact]
    public void TST_045_a_report_refuses_to_be_written_out_of_its_form()
    {
        var steps = Enum.GetValues<VerifyStep>().Select(static step => new VerifyStepReportV1(step, [], 0, VerifyReason.NotImplemented)).ToList();
        var package = new VerifyPackageV1(null, null, null, null);
        var finding = new VerifyFindingV1(VerifyFindingCode.MissingFile, "LEEME.txt");

        new VerifyReportV1("t", package, steps).Canonicalize().ShouldNotBeEmpty();

        // Intact only when the six steps passed: a step not implemented is not evaluated like any other.
        var passed = steps.Select(static step => step with { Reason = null }).ToList();
        new VerifyReportV1("t", package, passed).Verdict.ShouldBe(VerifyVerdict.Intact);
        new VerifyReportV1("t", package, passed).ExitCode.ShouldBe(VerifyReportV1.IntactExitCode);
        new VerifyReportV1("t", package, steps).ExitCode.ShouldBe(VerifyReportV1.IncompleteExitCode);
        new VerifyReportV1("t", package, [.. passed.Take(5), steps[5]]).Verdict.ShouldBe(VerifyVerdict.Incomplete);
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t t", package, steps).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package with { ManifestSha256 = new byte[31] }, steps).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package with { ManifestSha256 = ReadOnlyMemory<byte>.Empty }, steps).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package with { Kid = "export-signing-v0" }, steps).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, steps.Take(5).ToList()).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, [steps[1], steps[0], .. steps.Skip(2)]).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, [steps[0] with { Omitted = 1 }, .. steps.Skip(1)]).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, [steps[0] with { Findings = [.. Enumerable.Repeat(finding, PackageVerifierV1.MaxFindings + 1)] }, .. steps.Skip(1)]).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, [steps[0] with { Findings = [finding with { Path = "\ud800" }] }, .. steps.Skip(1)]).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, [steps[0] with { Findings = [finding with { Expected = 1, Actual = 2 }] }, .. steps.Skip(1)]).Canonicalize());
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, [steps[0] with { Findings = [finding with { Code = VerifyFindingCode.RowsMismatch }] }, .. steps.Skip(1)]).Canonicalize());

        // A step with findings fails whatever its reason, and its reason is not written.
        var failed = new VerifyReportV1("t", package, [steps[0] with { Findings = [finding] }, .. steps.Skip(1)]);
        failed.Verdict.ShouldBe(VerifyVerdict.Mismatch);
        failed.ExitCode.ShouldBe(1);
        JsonNode.Parse(failed.Canonicalize())!["steps"]![0]!["reason"].ShouldBeNull();
        new VerifyReportV1("t", package, [steps[0], steps[1] with { Reason = VerifyReason.NoKeys }, .. steps.Skip(2)]).ExitCode.ShouldBe(3);

        // The chain break is the first finding of step 3 that names a worker, else the first finding of step 3, else of step 4.
        var chains = new VerifyReportV1("t", package, [steps[0] with { Findings = [finding] }, steps[1], steps[2], steps[3] with { Findings = [finding] }, .. steps.Skip(4)]);
        chains.FirstBreak!.Step.ShouldBe(VerifyStep.Files);
        chains.ChainBreak!.Step.ShouldBe(VerifyStep.Proofs);

        // A break of a chain has its employee, its seq and its fromSeq, 1 <= fromSeq <= seq; no other finding has any of them.
        var employee = Guid.Parse("0193c1d0-0003-7000-8000-000000000003");
        var broken = new VerifyFindingV1(VerifyFindingCode.LeafMismatch, PackageV1.LedgerPath(employee), Employee: employee, Seq: 6, FromSeq: 3);
        var written = JsonNode.Parse(new VerifyReportV1("t", package, [steps[0], steps[1], steps[2] with { Findings = [broken] }, .. steps.Skip(3)]).Canonicalize())!;
        written["chainBreak"]!.ToJsonString().ShouldBe(
            "{\"code\":\"LeafMismatch\",\"employee\":\"0193c1d0-0003-7000-8000-000000000003\",\"fromSeq\":3,\"path\":\"ledger/0193c1d0-0003-7000-8000-000000000003.jsonl\",\"seq\":6,\"step\":3}");
        var unexpected = new VerifyFindingV1(VerifyFindingCode.UnexpectedFile, "ledger/0.txt");
        new VerifyReportV1("t", package, [steps[0], steps[1], steps[2] with { Findings = [unexpected, broken] }, .. steps.Skip(3)]).ChainBreak
            .ShouldBe(new VerifyBreakV1(VerifyStep.Chains, broken));
        new VerifyReportV1("t", package, [steps[0], steps[1], steps[2] with { Findings = [unexpected] }, steps[3] with { Findings = [finding] }, .. steps.Skip(4)]).ChainBreak
            .ShouldBe(new VerifyBreakV1(VerifyStep.Chains, unexpected));
        foreach (var wrong in new[]
        {
            broken with { Seq = null }, broken with { FromSeq = null }, broken with { Employee = null }, finding with { Seq = 1, FromSeq = 1 },
            broken with { FromSeq = 0 }, broken with { FromSeq = 7 }, broken with { Seq = Jcs.MaxSafeInteger + 1, FromSeq = 1 },
        })
        {
            Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, [steps[0], steps[1], steps[2] with { Findings = [wrong] }, .. steps.Skip(3)]).Canonicalize());
        }

        // The start of the anchors: a day and a SHA-256 of 32 bytes.
        var start = new VerifyAnchorStartV1(new DateOnly(2027, 1, 14), new byte[32]);
        JsonNode.Parse(new VerifyReportV1("t", package, steps) { AnchorStart = start }.Canonicalize())!["anchorStart"]!.ToJsonString()
            .ShouldBe("{\"date\":\"2027-01-14\",\"prevAnchorSha256\":\"" + new string('0', 64) + "\"}");
        JsonNode.Parse(new VerifyReportV1("t", package, steps).Canonicalize())!.AsObject().ContainsKey("anchorStart").ShouldBeTrue();
        Should.Throw<ArgumentException>(() => new VerifyReportV1("t", package, steps) { AnchorStart = start with { PrevAnchorSha256 = new byte[31] } }.Canonicalize());
    }

    private static (JsonObject Vectors, List<(string Path, byte[] Content)> Package) Package()
    {
        var vectors = Load("verify-v1", "verify.json");
        return (vectors, Pairs(vectors["package"]!));
    }

    private static JwksV1 Published(JsonObject vectors) => JwksV1.Parse(Encoding.UTF8.GetBytes(vectors["jwks"]!["published"]!.GetValue<string>()));

    private static List<(string Path, byte[] Content)> Pairs(JsonNode list) =>
        [.. list.AsArray().Select(static entry => (entry![0]!.GetValue<string>(), Base64Url.DecodeFromChars(entry[1]!.GetValue<string>())))];

    private static JsonObject Load(string directory, string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", directory, file)))!.AsObject();

    // The bytes of an entry up to failAt, then an InvalidDataException in the read that would give the next one (or the end): a ZIP entry damaged there.
    // Only the array overload: MemoryStream sends the span one of a derived type through it.
    private sealed class FailingStream(byte[] content, int failAt) : MemoryStream(content, 0, failAt, writable: false)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            return read == 0 && count > 0 ? throw new InvalidDataException("The entry is damaged here.") : read;
        }
    }

    private sealed class CountingStream(byte[] content) : MemoryStream(content, writable: false)
    {
        internal long BytesRead { get; private set; }

        internal bool Disposed { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            BytesRead += read;
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            var read = base.Read(buffer);
            BytesRead += read;
            return read;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
