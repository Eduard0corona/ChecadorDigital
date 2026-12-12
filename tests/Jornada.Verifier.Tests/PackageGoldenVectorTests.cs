using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-044 and TST-045 (the part of the format) for the evidence package (BLK-F1-030, part 30a-1): the golden vectors of <c>vectors/package-v1</c>
/// are exactly what <see cref="PackageVectors"/> builds, and the C# implementation of <c>jornada-proof/v1</c>, <c>jornada-manifest/v1</c> and the
/// files of a package gives each of their verdicts, which the reference verifier in Python (<c>python/jornada_ledger_ref.py</c>) recomputes on its own
/// in CI. To regenerate them after a deliberate change: <c>JORNADA_WRITE_VECTORS=1 dotnet test --project tests/Jornada.Verifier.Tests</c>.
/// </summary>
public sealed class PackageGoldenVectorTests
{
    private const string WriteVariable = "JORNADA_WRITE_VECTORS";
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "package-v1");

    [Fact]
    public void TST_044_the_committed_vectors_are_exactly_what_the_generator_builds()
    {
        var built = PackageVectors.Build();
        built.Keys.Order(StringComparer.Ordinal).ShouldBe(["files.json", "manifest.json", "proof.json"]);
        var write = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(WriteVariable));
        foreach (var (name, vectors) in built)
        {
            var text = vectors.ToJsonString(PackageVectors.Format) + "\n";
            if (write)
            {
                File.WriteAllText(Path.Combine(SourceVectors(), name), text, new UTF8Encoding(false));
                continue;
            }

            JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, name))), JsonNode.Parse(text))
                .ShouldBeTrue($"vectors/package-v1/{name} is not what PackageVectors builds: regenerate it with {WriteVariable}=1.");
        }
    }

    [Fact]
    public void TST_044_each_proof_of_the_vectors_is_the_one_its_leaves_give_and_proves_its_leaf_against_the_anchor_of_its_day()
    {
        var vectors = Load("proof.json");
        vectors["spec"]!.GetValue<string>().ShouldBe(ProofV1.Specification);
        var anchors = vectors["anchors"]!.AsObject();
        var proofs = vectors["proofs"]!.AsArray();
        proofs.Count.ShouldBe(8);
        foreach (var vector in proofs)
        {
            var name = vector!["name"]!.GetValue<string>();
            var anchor = Bytes(anchors[vector["date"]!.GetValue<string>()]!.GetValue<string>());
            var leaves = vector["leaves"]!.AsArray().Select(static leaf => new AnchorLeafV1(
                Guid.Parse(leaf!["employee"]!.GetValue<string>()),
                leaf["seq"]!.GetValue<long>(),
                Convert.FromHexString(leaf["entryHash"]!.GetValue<string>()))).ToList();
            var expected = vector["proof"]!.GetValue<string>();

            var proof = ProofV1.Create(
                AnchorDocumentV1.Parse(anchor),
                Guid.Parse(vector["employer"]!.GetValue<string>()),
                leaves,
                Guid.Parse(vector["employee"]!.GetValue<string>()));
            Encoding.UTF8.GetString(proof.Canonicalize()).ShouldBe(expected, name);
            ProofV1.Parse(Bytes(expected)).Canonicalize().ShouldBe(Bytes(expected), name);
            ProofV1.Verify(Bytes(expected), anchor).IsValid.ShouldBeTrue(name);
            ProofV1.Verify(proof, anchor).IsValid.ShouldBeTrue(name);
        }
    }

    [Fact]
    public void TST_044_each_proof_case_gives_its_first_break_and_never_throws()
    {
        var cases = Load("proof.json")["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(80);
        var breaks = new HashSet<ProofBreak?>();
        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var expected = vector["expected"]!["break"]?.GetValue<string>();
            var verdict = ProofV1.Verify(Bytes(vector["proof"]!.GetValue<string>()), Bytes(vector["anchor"]!.GetValue<string>()));
            verdict.Break?.ToString().ShouldBe(expected, name);
            verdict.IsValid.ShouldBe(expected is null, name);
            breaks.Add(verdict.Break);
        }

        // Every break, and the valid proof, has a case.
        breaks.Count.ShouldBe(Enum.GetValues<ProofBreak>().Length + 1);
    }

    [Fact]
    public void TST_044_each_valid_manifest_of_the_vectors_is_read_and_written_back_byte_for_byte()
    {
        var vectors = Load("manifest.json");
        vectors["spec"]!.GetValue<string>().ShouldBe(ManifestV1.Specification);
        var valid = vectors["valid"]!.AsArray();
        valid.Count.ShouldBe(5);
        foreach (var vector in valid)
        {
            var name = vector!["name"]!.GetValue<string>();
            var bytes = Bytes(vector["manifest"]!.GetValue<string>());
            Jcs.Canonicalize(vector["fields"]).ShouldBe(bytes, name);
            var reading = ManifestV1.Read(bytes);
            reading.IsValid.ShouldBeTrue(name);
            reading.Manifest!.Canonicalize().ShouldBe(bytes, name);
            ManifestV1.Parse(bytes).Canonicalize().ShouldBe(bytes, name);
        }
    }

    [Fact]
    public void TST_044_each_manifest_case_is_refused_by_its_first_phase_and_never_throws()
    {
        var cases = Load("manifest.json")["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(120);
        var errors = new HashSet<ManifestError>();
        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var expected = Enum.Parse<ManifestError>(vector["expected"]!["error"]!.GetValue<string>());
            var bytes = Bytes(vector["manifest"]!.GetValue<string>());
            var reading = ManifestV1.Read(bytes);
            reading.Error.ShouldBe(expected, name);
            reading.Manifest.ShouldBeNull(name);
            errors.Add(expected);
            if (expected != ManifestError.NotCanonical)
            {
                Should.Throw<ManifestFormatException>(() => ManifestV1.Parse(bytes), name).Error.ShouldBe(expected, name);
            }
        }

        errors.Count.ShouldBe(Enum.GetValues<ManifestError>().Length);
    }

    [Fact]
    public void TST_045_each_altered_package_names_its_first_missing_extra_or_altered_file()
    {
        var vectors = Load("files.json");
        var manifest = ManifestV1.Parse(Bytes(vectors["manifest"]!.GetValue<string>()));
        var package = Entries(vectors["package"]!);
        manifest.Files.Count.ShouldBe(package.Count);
        var cases = vectors["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(20);
        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var remove = vector["remove"]!.AsArray().Select(static path => path!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            var replace = Entries(vector["replace"]!).ToDictionary(static entry => entry.Path, static entry => entry.Content, StringComparer.Ordinal);
            var entries = package.Where(entry => !remove.Contains(entry.Path))
                .Select(entry => (entry.Path, Content: replace.GetValueOrDefault(entry.Path, entry.Content)))
                .Concat(Entries(vector["add"]!))
                .ToList();

            var verdict = ManifestV1.VerifyFiles(manifest, [.. entries.Select(static entry => entry.Path)], path => Open(entries, path));

            var expected = vector["expected"]!;
            verdict.Break?.ToString().ShouldBe(expected["break"]?.GetValue<string>(), name);
            verdict.Path.ShouldBe(expected["path"]?.GetValue<string>(), name);
            verdict.Count.ShouldBe(expected["count"]!.GetValue<int>(), name);
            verdict.IsValid.ShouldBe(verdict.Break is null, name);
        }
    }

    [Fact]
    public void TST_044_each_ledger_file_of_the_vectors_has_its_lines_or_is_refused_by_the_strict_reader()
    {
        var files = Load("files.json")["ledgerFiles"]!.AsArray();
        files.Count.ShouldBeGreaterThanOrEqualTo(10);
        foreach (var vector in files)
        {
            var name = vector!["name"]!.GetValue<string>();
            var file = Base64Url.DecodeFromChars(vector["file"]!.GetValue<string>());
            var lines = vector["lines"]?.GetValue<int>();
            if (lines is null)
            {
                Should.Throw<LedgerFormatException>(() => PackageV1.ParseLedgerLines(file), name);
                continue;
            }

            var read = PackageV1.ParseLedgerLines(file);
            read.Count.ShouldBe(lines.Value, name);
            PackageV1.LedgerLines(read).ShouldBe(file, name);
        }
    }

    private static List<(string Path, byte[] Content)> Entries(JsonNode list) =>
        [.. list.AsArray().Select(static entry => (entry![0]!.GetValue<string>(), Base64Url.DecodeFromChars(entry[1]!.GetValue<string>())))];

    private static MemoryStream? Open(List<(string Path, byte[] Content)> entries, string path)
    {
        foreach (var entry in entries)
        {
            if (entry.Path == path)
            {
                return new MemoryStream(entry.Content, writable: false);
            }
        }

        return null;
    }

    private static string SourceVectors()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                var target = Path.Combine(directory.FullName, "tests", "Jornada.Verifier.Tests", "vectors", "package-v1");
                Directory.CreateDirectory(target);
                return target;
            }
        }

        throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
    }

    private static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, file)))!.AsObject();

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
