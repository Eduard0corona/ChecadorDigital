using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-041 and TST-045 over the golden packages of the real writer (BLK-F1-031 part 31b-2): <c>vectors/verify-v1/packages.json</c> is exactly what
/// <see cref="PackageCaseVectors"/> builds from the committed ZIPs of <c>vectors/verify-v1/packages</c>, and <see cref="PackageVerifierV1"/> writes the
/// report of each case byte for byte, from the entries in memory and, for the intact packages, from the ZIP of the writer read as the CLI reads it. The
/// reference verifier in Python checks the same file (<c>check-vectors vectors/verify-v1</c>) in CI. Nothing here needs a database: the integration test
/// <c>EvidencePackageTests.Golden.cs</c> writes the ZIPs (<c>JORNADA_WRITE_VECTORS=1</c>) and compares them with the committed ones on every run; to
/// regenerate this file after them: <c>JORNADA_WRITE_VECTORS=1 dotnet test --project tests/Jornada.Verifier.Tests</c>.
/// </summary>
public sealed class PackageCaseGoldenVectorTests
{
    private const string WriteVariable = "JORNADA_WRITE_VECTORS";
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "verify-v1");
    private static readonly string[] Changes = ["remove", "add", "replace", "flip"];

    /// <summary>
    /// The sets of golden packages the verifier accepts: those the writer writes today, and those it wrote before part 16b of BLK-F1-016 grew the
    /// vocabulary of its test template (frozen in <c>packages-before-16b</c>, never regenerated), so a package already issued with that form still verifies.
    /// </summary>
    public static TheoryData<string> Sets => new(PackageCaseVectors.File, "packages-before-16b.json");

    [Fact]
    public void TST_045_the_committed_package_cases_are_exactly_what_the_generator_builds_from_the_committed_ZIPs()
    {
        var text = PackageCaseVectors.Build(Vectors).ToJsonString(PackageVectors.Format) + "\n";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(WriteVariable)))
        {
            File.WriteAllText(Path.Combine(SourceVectors(), PackageCaseVectors.File), text, new UTF8Encoding(false));
            return;
        }

        JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, PackageCaseVectors.File))), JsonNode.Parse(text))
            .ShouldBeTrue($"vectors/verify-v1/{PackageCaseVectors.File} is not what PackageCaseVectors builds: regenerate it with {WriteVariable}=1.");
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public void TST_045_the_golden_packages_are_the_ZIPs_the_file_names_signed_with_the_published_key_v1(string file)
    {
        var vectors = Load(file);
        vectors["spec"]!.GetValue<string>().ShouldBe(VerifyReportV1.Specification);
        vectors["jwks"]!["published"]!.GetValue<string>().ShouldBe(VerifyLoad()["jwks"]!["published"]!.GetValue<string>());
        var published = JwksV1.Parse(Encoding.UTF8.GetBytes(vectors["jwks"]!["published"]!.GetValue<string>()));
        vectors["packages"]!.AsArray().Select(static package => package!["name"]!.GetValue<string>()).ShouldBe(PackageCaseVectors.Names);
        foreach (var package in vectors["packages"]!.AsArray().Select(static package => package!.AsObject()))
        {
            var zip = File.ReadAllBytes(Path.Combine(Vectors, package["path"]!.GetValue<string>()));
            Convert.ToHexStringLower(SHA256.HashData(zip)).ShouldBe(package["sha256"]!.GetValue<string>(), "regenerate packages.json after the ZIPs");
            zip.Length.ShouldBeLessThan(32 * 1024, "a golden package stays small");
            var entries = PackageCaseVectors.Read(zip);
            var manifest = entries.Single(static entry => entry.Path == PackageV1.ManifestPath).Content;
            var signature = ManifestSignatureV1.Verify(entries.Single(static entry => entry.Path == PackageV1.SignaturePath).Content, manifest, published);
            (signature.IsValid, signature.Kid).ShouldBe((true, "export-signing-v1"));
            ManifestV1.Parse(manifest).Generator.ShouldStartWith("Jornada.Worker/", Case.Sensitive, "the package of the real writer");
        }
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public void TST_041_TST_045_each_package_case_gives_its_report_byte_for_byte_and_its_exit_code(string file)
    {
        var vectors = Load(file);
        var keySets = vectors["jwks"]!.AsObject();
        var zips = vectors["packages"]!.AsArray().ToDictionary(
            static package => package!["name"]!.GetValue<string>(),
            package => File.ReadAllBytes(Path.Combine(Vectors, package!["path"]!.GetValue<string>())),
            StringComparer.Ordinal);
        var packages = zips.ToDictionary(static pair => pair.Key, static pair => PackageCaseVectors.Read(pair.Value), StringComparer.Ordinal);
        var cases = vectors["cases"]!.AsArray().Select(static vector => vector!.AsObject()).ToList();
        cases.Count.ShouldBeGreaterThanOrEqualTo(20);
        var options = new PackageVerifierOptions { Tool = vectors["tool"]!.GetValue<string>() };
        foreach (var vector in cases)
        {
            var name = vector["name"]!.GetValue<string>();
            var package = vector["package"]!.GetValue<string>();
            var report = PackageVerifierV1.Verify(VerifyVectors.Source(PackageCaseVectors.Entries(packages[package], vector), []), PackageCaseVectors.Keys(keySets, vector), options);
            Encoding.UTF8.GetString(report.Canonicalize()).ShouldBe(vector["expected"]!["report"]!.GetValue<string>(), name);
            report.ExitCode.ShouldBe(vector["expected"]!["exitCode"]!.GetValue<int>(), name);

            // A case that changes nothing is also the report of the ZIP of the writer as the CLI reads it.
            if (Changes.All(key => vector[key]!.AsArray().Count == 0))
            {
                var zipped = PackageVerifierV1.Verify(PackageSource.FromZip(new MemoryStream(zips[package], writable: false)), PackageCaseVectors.Keys(keySets, vector), options);
                Encoding.UTF8.GetString(zipped.Canonicalize()).ShouldBe(vector["expected"]!["report"]!.GetValue<string>(), name);
            }
        }

        // Each golden package has its intact case, and today it is Incomplete (3) until step 6 (part 31c-2).
        foreach (var package in PackageCaseVectors.Names)
        {
            cases.Single(vector => vector["name"]!.GetValue<string>() == $"{package}: intact, with the published keys")["expected"]!["exitCode"]!.GetValue<int>()
                .ShouldBe(VerifyReportV1.IncompleteExitCode);
        }
    }

    private static string SourceVectors()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                return Path.Combine(directory.FullName, "tests", "Jornada.Verifier.Tests", "vectors", "verify-v1");
            }
        }

        throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
    }

    private static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, file)))!.AsObject();

    private static JsonObject VerifyLoad() => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, "verify.json")))!.AsObject();
}
