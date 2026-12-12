using System.Buffers.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-041 and TST-045 (the verifier; RF-AUT-003, RF-AUT-004) for <c>jornada-verify</c> (BLK-F1-031 parts 31a-1 and 31a-2, ADR-IMP-012): the golden vectors of
/// <c>vectors/verify-v1</c> are exactly what <see cref="VerifyVectors"/> builds, and <see cref="PackageVerifierV1"/> writes each of their reports byte for
/// byte, from a source in memory and from a ZIP. The reference verifier in Python (<c>python/jornada_ledger_ref.py</c>) writes the same bytes on its own
/// in CI. To regenerate them after a deliberate change: <c>JORNADA_WRITE_VECTORS=1 dotnet test --project tests/Jornada.Verifier.Tests</c>.
/// </summary>
public sealed class VerifyGoldenVectorTests
{
    private const string WriteVariable = "JORNADA_WRITE_VECTORS";
    private const string File = "verify.json";
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "verify-v1");

    [Fact]
    public void TST_045_the_committed_verify_vectors_are_exactly_what_the_generator_builds()
    {
        var text = VerifyVectors.Build().ToJsonString(PackageVectors.Format) + "\n";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(WriteVariable)))
        {
            System.IO.File.WriteAllText(Path.Combine(SourceVectors(), File), text, new UTF8Encoding(false));
            return;
        }

        JsonNode.DeepEquals(JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(Vectors, File))), JsonNode.Parse(text))
            .ShouldBeTrue($"vectors/verify-v1/{File} is not what VerifyVectors builds: regenerate it with {WriteVariable}=1.");
    }

    [Fact]
    public void TST_045_the_package_of_the_vectors_is_signed_with_the_published_key_v1_and_lists_exactly_its_files()
    {
        var vectors = Load();
        vectors["spec"]!.GetValue<string>().ShouldBe(VerifyReportV1.Specification);
        VerifyReportV1.IsTool(vectors["tool"]!.GetValue<string>()).ShouldBeTrue();
        var package = Pairs(vectors["package"]!);
        package[^2].Path.ShouldBe(PackageV1.ManifestPath);
        package[^1].Path.ShouldBe(PackageV1.SignaturePath);
        var manifest = ManifestV1.Parse(package[^2].Content);
        var files = package.SkipLast(2).ToList();
        ManifestV1.VerifyFiles(manifest, [.. files.Select(static entry => entry.Path)], path => new MemoryStream(files.Single(entry => entry.Path == path).Content))
            .IsValid.ShouldBeTrue();
        vectors["jwks"]!["published"]!.GetValue<string>().ShouldBe(LoadFrom("signature-v1", "signature.json")["jwks"]!.GetValue<string>());
        var signature = ManifestSignatureV1.Verify(package[^1].Content, package[^2].Content, JwksV1.Parse(Encoding.UTF8.GetBytes(vectors["jwks"]!["published"]!.GetValue<string>())));
        signature.IsValid.ShouldBeTrue();
        signature.Kid.ShouldBe("export-signing-v1");
    }

    [Fact]
    public void TST_041_TST_045_the_package_of_the_vectors_passes_steps_1_to_5_and_its_anchors_start_where_its_first_document_says()
    {
        var vectors = Load();
        var vector = vectors["cases"]![0]!.AsObject();
        vector["name"]!.GetValue<string>().ShouldBe("intact, with the published keys");
        var report = PackageVerifierV1.Verify(VerifyVectors.Source(VerifyVectors.Entries(vectors, vector), []), VerifyVectors.Keys(vectors, vector));

        report.Steps.Take(5).ShouldAllBe(static step => step.Status == VerifyStatus.Passed);
        report.Steps[5].Reason.ShouldBe(VerifyReason.NotImplemented);
        report.Verdict.ShouldBe(VerifyVerdict.Incomplete);
        report.FirstBreak.ShouldBeNull();
        report.ChainBreak.ShouldBeNull();
        report.AnchorStart.ShouldNotBeNull();
        report.AnchorStart.Date.ShouldBe(VerifyPackage.Day0);
        report.AnchorStart.PrevAnchorSha256.ToArray().ShouldBe(VerifyPackage.StartAnchorSha256);
    }

    [Fact]
    public void TST_045_each_case_gives_its_report_byte_for_byte_and_its_exit_code()
    {
        var vectors = Load();
        var cases = vectors["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(50);
        foreach (var vector in cases.Select(static vector => vector!.AsObject()))
        {
            var name = vector["name"]!.GetValue<string>();
            var expected = vector["expected"]!;
            var unreadable = VerifyVectors.Strings(vector["unreadable"]!);

            var report = PackageVerifierV1.Verify(VerifyVectors.Source(VerifyVectors.Entries(vectors, vector), unreadable), VerifyVectors.Keys(vectors, vector), VerifyVectors.Options(vectors, vector));

            var bytes = report.Canonicalize();
            Encoding.UTF8.GetString(bytes).ShouldBe(expected["report"]!.GetValue<string>(), name);
            Jcs.IsCanonical(bytes).ShouldBeTrue(name);
            report.ExitCode.ShouldBe(expected["exitCode"]!.GetValue<int>(), name);

            // Verified again, the bytes are the same: nothing of the clock, of the machine or of the order of a dictionary is in them.
            PackageVerifierV1.Verify(VerifyVectors.Source(VerifyVectors.Entries(vectors, vector), unreadable), VerifyVectors.Keys(vectors, vector), VerifyVectors.Options(vectors, vector))
                .Canonicalize().ShouldBe(bytes, name);
        }
    }

    [Fact]
    public void TST_045_every_finding_reason_and_verdict_reachable_today_has_a_case()
    {
        var reports = Load()["cases"]!.AsArray().Select(static vector => JsonNode.Parse(vector!["expected"]!["report"]!.GetValue<string>())!).ToList();
        var steps = reports.SelectMany(static report => report["steps"]!.AsArray()).ToList();

        var codes = steps.SelectMany(static step => step!["findings"]!.AsArray()).Select(static finding => finding!["code"]!.GetValue<string>()).ToHashSet();
        codes.Order(StringComparer.Ordinal).ShouldBe(Enum.GetNames<VerifyFindingCode>().Order(StringComparer.Ordinal));
        var reasons = steps.Select(static step => step!["reason"]?.GetValue<string>()).OfType<string>().ToHashSet();
        reasons.Order(StringComparer.Ordinal).ShouldBe(Enum.GetNames<VerifyReason>().Order(StringComparer.Ordinal));
        // No case is Intact while step 6 is not implemented: an intact package is Incomplete (3). The part that implements it (31c-2) regenerates the
        // vectors, and then every verdict has a case.
        reports.Select(static report => report["verdict"]!.GetValue<string>()).ToHashSet().Order(StringComparer.Ordinal)
            .ShouldBe([nameof(VerifyVerdict.Incomplete), nameof(VerifyVerdict.Mismatch)]);
        steps.Where(static step => step!["omitted"]!.GetValue<long>() > 0).ShouldNotBeEmpty();
        steps.Where(static step => step!["findings"]!.AsArray().Count > 1).ShouldNotBeEmpty();
    }

    [Fact]
    public void TST_045_a_zip_with_the_entries_of_each_case_gives_the_same_report()
    {
        var vectors = Load();
        foreach (var vector in vectors["cases"]!.AsArray().Select(static vector => vector!.AsObject()))
        {
            var name = vector["name"]!.GetValue<string>();
            if (vector["unreadable"]!.AsArray().Count > 0)
            {
                continue; // An entry that cannot be read is of the source in memory; a damaged ZIP is of the CLI (31b).
            }

            using var zip = new MemoryStream();
            using (var writer = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (path, content) in VerifyVectors.Entries(vectors, vector))
                {
                    using var stream = writer.CreateEntry(path, CompressionLevel.Optimal).Open();
                    stream.Write(content);
                }
            }

            zip.Position = 0;
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
            var entries = archive.Entries.Where(static entry => !entry.FullName.EndsWith('/')).ToList();
            var source = new PackageSource([.. entries.Select(static entry => entry.FullName)], index => entries[index].Open());

            var report = PackageVerifierV1.Verify(source, VerifyVectors.Keys(vectors, vector), VerifyVectors.Options(vectors, vector));

            Encoding.UTF8.GetString(report.Canonicalize()).ShouldBe(vector["expected"]!["report"]!.GetValue<string>(), name);
        }
    }

    [Fact]
    public void TST_045_the_report_of_the_library_differs_only_in_its_tool()
    {
        var vectors = Load();
        var vector = vectors["cases"]![0]!.AsObject();
        var report = PackageVerifierV1.Verify(VerifyVectors.Source(VerifyVectors.Entries(vectors, vector), []), VerifyVectors.Keys(vectors, vector));

        report.Tool.ShouldBe(PackageVerifierOptions.DefaultTool);
        report.Tool.ShouldStartWith("Jornada.Verifier/");
        var written = JsonNode.Parse(report.Canonicalize())!.AsObject();
        written["tool"] = VerifyVectors.Tool;
        Encoding.UTF8.GetString(Jcs.Canonicalize(written)).ShouldBe(vector["expected"]!["report"]!.GetValue<string>());
    }

    private static List<(string Path, byte[] Content)> Pairs(JsonNode list) =>
        [.. list.AsArray().Select(static entry => (entry![0]!.GetValue<string>(), Base64Url.DecodeFromChars(entry[1]!.GetValue<string>())))];

    private static string SourceVectors()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (System.IO.File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                var target = Path.Combine(directory.FullName, "tests", "Jornada.Verifier.Tests", "vectors", "verify-v1");
                Directory.CreateDirectory(target);
                return target;
            }
        }

        throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
    }

    private static JsonObject Load() => LoadFrom("verify-v1", File);

    private static JsonObject LoadFrom(string directory, string file) =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", directory, file)))!.AsObject();
}
