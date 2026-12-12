using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-045 (the signature; RF-AUT-003 CA2, SEC-054) for the evidence package (BLK-F1-030, part 30a-2): the golden vectors of <c>vectors/signature-v1</c>
/// are exactly what <see cref="SignatureVectors"/> builds, and the C# implementation of <c>jornada-signature/v1</c> gives each of their verdicts, which
/// the reference verifier in Python (<c>python/jornada_ledger_ref.py</c>, with its own P-256) recomputes on its own in CI. To regenerate them after a
/// deliberate change: <c>JORNADA_WRITE_VECTORS=1 dotnet test --project tests/Jornada.Verifier.Tests</c>.
/// </summary>
public sealed class SignatureGoldenVectorTests
{
    private const string WriteVariable = "JORNADA_WRITE_VECTORS";
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "signature-v1");

    [Fact]
    public void TST_045_the_committed_signature_vectors_are_exactly_what_the_generator_builds()
    {
        var built = SignatureVectors.Build();
        built.Keys.Order(StringComparer.Ordinal).ShouldBe(["jwks.json", "signature.json"]);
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
                .ShouldBeTrue($"vectors/signature-v1/{name} is not what SignatureVectors builds: regenerate it with {WriteVariable}=1.");
        }
    }

    [Fact]
    public void TST_045_the_published_key_set_of_the_vectors_is_canonical_and_signs_the_valid_manifests_of_package_v1()
    {
        var vectors = Load("signature.json");
        vectors["spec"]!.GetValue<string>().ShouldBe(ManifestSignatureV1.Specification);
        var published = Bytes(vectors["jwks"]!.GetValue<string>());
        var jwks = JwksV1.Parse(published);
        jwks.Canonicalize().ShouldBe(published);
        jwks.Keys.Select(static key => key.Kid).ShouldBe(["export-signing-v1", "export-signing-v2"]);
        jwks.Kids.ShouldBe(["export-signing-v1", "export-signing-v2"]);

        // The manifests signed are those of package-v1, byte for byte.
        var manifests = vectors["manifests"]!.AsObject();
        foreach (var (name, manifest) in PackageVectors.ValidManifests())
        {
            manifests[name]!.GetValue<string>().ShouldBe(manifest, name);
            vectors["cases"]!.AsArray().ShouldContain(vector => vector!["manifest"]!.GetValue<string>() == name && vector["expected"]!["break"] == null, name);
        }
    }

    [Fact]
    public void TST_045_each_signature_case_gives_its_first_break_and_its_kid_and_never_throws()
    {
        var vectors = Load("signature.json");
        var manifests = vectors["manifests"]!.AsObject();
        var cases = vectors["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(100);
        var breaks = new HashSet<SignatureBreak?>();
        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var manifest = Bytes(manifests[vector["manifest"]!.GetValue<string>()]!.GetValue<string>());
            var jws = Bytes(vector["jws"]!.GetValue<string>());
            var jwks = JwksV1.Parse(Bytes(vector["jwks"]!.GetValue<string>()));
            var expected = vector["expected"]!;

            var verdict = ManifestSignatureV1.Verify(jws, manifest, jwks);

            verdict.Break?.ToString().ShouldBe(expected["break"]?.GetValue<string>(), name);
            verdict.Kid.ShouldBe(expected["kid"]?.GetValue<string>(), name);
            verdict.IsValid.ShouldBe(expected["break"] is null, name);
            breaks.Add(verdict.Break);

            // The first four checks are those of the reader, and a signature read verifies as its bytes do.
            if (verdict.Break is SignatureBreak.MalformedJws or SignatureBreak.NotCanonicalHeader or SignatureBreak.UnsupportedHeader or SignatureBreak.MalformedSignature)
            {
                Should.Throw<SignatureFormatException>(() => ManifestSignatureV1.Parse(jws), name).Break.ShouldBe(verdict.Break.Value, name);
                continue;
            }

            var read = ManifestSignatureV1.Parse(jws);
            read.Canonicalize().ShouldBe(jws, name);
            ManifestSignatureV1.Verify(read, manifest, jwks).ShouldBe(verdict, name);
        }

        // Every break, and the valid signature, has a case.
        breaks.Count.ShouldBe(Enum.GetValues<SignatureBreak>().Length + 1);
    }

    [Fact]
    public void TST_045_each_key_set_case_gives_its_error_or_its_keys_and_its_kids_and_never_throws()
    {
        var vectors = Load("jwks.json");
        var cases = vectors["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(60);
        var errors = new HashSet<JwksError?>();
        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var bytes = Bytes(vector["jwks"]!.GetValue<string>());
            var expected = vector["expected"]!;

            var reading = JwksV1.Read(bytes);

            reading.Error?.ToString().ShouldBe(expected["error"]?.GetValue<string>(), name);
            errors.Add(reading.Error);
            if (reading.Error is { } error)
            {
                reading.Jwks.ShouldBeNull(name);
                Should.Throw<JwksFormatException>(() => JwksV1.Parse(bytes), name).Error.ShouldBe(error, name);
                continue;
            }

            reading.Jwks!.Keys.Select(static key => key.Kid).ShouldBe(Strings(expected["keys"]!), name);
            reading.Jwks.Kids.ShouldBe(Strings(expected["kids"]!), name);

            // What the writer gives back for a set read is a set of the same keys.
            var written = JwksV1.Parse(reading.Jwks.Canonicalize());
            written.Keys.Select(static key => key.Kid).ShouldBe(Strings(expected["keys"]!), name);
            written.Kids.ShouldBe(Strings(expected["keys"]!), name);
        }

        errors.Count.ShouldBe(Enum.GetValues<JwksError>().Length + 1);
    }

    private static List<string> Strings(JsonNode list) => [.. list.AsArray().Select(static item => item!.GetValue<string>())];

    private static string SourceVectors()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                var target = Path.Combine(directory.FullName, "tests", "Jornada.Verifier.Tests", "vectors", "signature-v1");
                Directory.CreateDirectory(target);
                return target;
            }
        }

        throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
    }

    private static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, file)))!.AsObject();

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
