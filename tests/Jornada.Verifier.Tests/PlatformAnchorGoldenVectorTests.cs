using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-044 (and TST-043 in its part without storage) for the root of the platform (BLK-F1-031 part 31g-1; ADR-IMP-013): the golden vectors of
/// <c>vectors/platform-anchor-v1</c> are exactly what <see cref="PlatformAnchorVectors"/> builds, and the C# implementation of
/// <c>jornada-platform-anchor/v1</c> gives each of their bytes and verdicts, which the reference verifier in Python (<c>python/jornada_ledger_ref.py</c>)
/// recomputes on its own in CI. To regenerate them after a deliberate change: <c>JORNADA_WRITE_VECTORS=1 dotnet test --project tests/Jornada.Verifier.Tests</c>.
/// </summary>
public sealed class PlatformAnchorGoldenVectorTests
{
    private const string WriteVariable = "JORNADA_WRITE_VECTORS";
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "platform-anchor-v1");

    [Fact]
    public void TST_044_the_committed_vectors_are_exactly_what_the_generator_builds()
    {
        var built = PlatformAnchorVectors.Build();
        built.Keys.Order(StringComparer.Ordinal).ShouldBe(["broken.json", "chain.json", "proof.json"]);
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
                .ShouldBeTrue($"vectors/platform-anchor-v1/{name} is not what PlatformAnchorVectors builds: regenerate it with {WriteVariable}=1.");
        }
    }

    [Fact]
    public void TST_043_TST_044_each_day_of_the_vectors_gives_its_leaves_root_document_and_proofs_and_the_chain_holds_with_its_leaves()
    {
        var chain = Load("chain.json");
        chain["spec"]!.GetValue<string>().ShouldBe(PlatformAnchorV1.Specification);
        Convert.ToHexStringLower(PlatformAnchorV1.Genesis()).ShouldBe(chain["genesis"]!.GetValue<string>());
        Convert.ToHexStringLower(MerkleTree.EmptyRoot()).ShouldBe(chain["emptyRoot"]!.GetValue<string>());
        foreach (var tenant in chain["tenants"]!.AsArray())
        {
            Convert.ToHexStringLower(PlatformAnchorV1.TenantHash(Guid.Parse(tenant!["tenant"]!.GetValue<string>())))
                .ShouldBe(tenant["hash"]!.GetValue<string>());
        }

        var previous = PlatformAnchorV1.Genesis();
        var stored = new List<StoredPlatformAnchor>();
        var counts = new List<int>();
        foreach (var day in chain["days"]!.AsArray())
        {
            var date = DateOnly.ParseExact(day!["date"]!.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var anchors = day["anchors"]!.AsArray()
                .Select(static item => (Tenant: Guid.Parse(item!["tenant"]!.GetValue<string>()), Anchor: Bytes(item["anchor"]!.GetValue<string>())))
                .ToList();

            // The leaves come in the order the tenants were found: the tree, the file and the proofs sort them by the hash of the tenant.
            var leaves = anchors.Select(static item => PlatformLeafV1.Of(item.Tenant, item.Anchor)).ToList();
            var ordered = PlatformAnchorV1.OrderLeaves(leaves);
            var expectedLeaves = day["leaves"]!.AsArray();
            ordered.Count.ShouldBe(expectedLeaves.Count, $"{date}");
            for (var index = 0; index < ordered.Count; index++)
            {
                var vector = expectedLeaves[index]!;
                Convert.ToHexStringLower(ordered[index].Tenant.Span).ShouldBe(vector["tenant"]!.GetValue<string>(), $"{date} {index}");
                Convert.ToHexStringLower(ordered[index].AnchorSha256.Span).ShouldBe(vector["anchorSha256"]!.GetValue<string>(), $"{date} {index}");
                Encoding.UTF8.GetString(ordered[index].CanonicalBytes()).ShouldBe(vector["leaf"]!.GetValue<string>(), $"{date} {index}");
                Convert.ToHexStringLower(ordered[index].Hash()).ShouldBe(vector["leafHash"]!.GetValue<string>(), $"{date} {index}");
            }

            var file = PlatformAnchorV1.LeavesFile(leaves);
            Encoding.UTF8.GetString(file).ShouldBe(day["leavesFile"]!.GetValue<string>(), $"{date}");
            Convert.ToHexStringLower(SHA256.HashData(file)).ShouldBe(day["leavesSha256"]!.GetValue<string>(), $"{date}");
            PlatformAnchorV1.ParseLeavesFile(file).Select(static leaf => leaf.CanonicalBytes()).ShouldBe(ordered.Select(static leaf => leaf.CanonicalBytes()));
            Convert.ToHexStringLower(PlatformAnchorV1.Root(leaves)).ShouldBe(day["root"]!.GetValue<string>(), $"{date}");

            var document = PlatformDocumentV1.Create(
                date,
                previous,
                leaves,
                DateTimeOffset.Parse(day["generatedAt"]!.GetValue<string>(), CultureInfo.InvariantCulture),
                day["generator"]!.GetValue<string>());
            var bytes = document.Canonicalize();
            Encoding.UTF8.GetString(bytes).ShouldBe(day["platform"]!.GetValue<string>(), $"{date}");
            var sha = PlatformDocumentV1.Sha256(bytes);
            Convert.ToHexStringLower(sha).ShouldBe(day["platformSha256"]!.GetValue<string>(), $"{date}");
            var read = PlatformDocumentV1.Parse(bytes);
            (read.Date, read.GeneratedAt, read.Generator).ShouldBe((date, document.GeneratedAt, document.Generator));
            read.Canonicalize().ShouldBe(bytes);

            // One proof per tenant of the day, in the order of the tree: each one proves its leaf and links the anchor of its tenant.
            var proofs = day["proofs"]!.AsArray();
            proofs.Count.ShouldBe(anchors.Count, $"{date}");
            foreach (var vector in proofs)
            {
                var tenant = Guid.Parse(vector!["tenant"]!.GetValue<string>());
                var expected = vector["proof"]!.GetValue<string>();
                var proof = PlatformProofV1.Create(document, leaves, PlatformAnchorV1.TenantHash(tenant));
                Encoding.UTF8.GetString(proof.Canonicalize()).ShouldBe(expected, $"{date} {tenant}");
                PlatformProofV1.Parse(Bytes(expected)).Canonicalize().ShouldBe(Bytes(expected), $"{date} {tenant}");
                PlatformProofV1.Verify(Bytes(expected), bytes).IsValid.ShouldBeTrue($"{date} {tenant}");
                PlatformProofV1.VerifyAnchor(anchors.Single(item => item.Tenant == tenant).Anchor, tenant, Bytes(expected), bytes).IsValid.ShouldBeTrue($"{date} {tenant}");
            }

            stored.Add(new StoredPlatformAnchor(bytes, file));
            counts.Add(anchors.Count);
            previous = sha;
        }

        // The days of the vectors: one without tenants (the first, from the genesis), one with a single tenant, and two that are not a power of 2 or are.
        counts.ShouldBe([0, 1, 5, 4]);
        PlatformDocumentV1.Parse(stored[0].Bytes).Root.ToArray().ShouldBe(MerkleTree.EmptyRoot());
        PlatformDocumentV1.Parse(stored[0].Bytes).PrevPlatformSha256.ToArray().ShouldBe(PlatformAnchorV1.Genesis());

        var lastDay = DateOnly.ParseExact(chain["days"]!.AsArray()[^1]!["date"]!.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var verification = PlatformAnchorVerifier.Verify(stored, lastDay);
        (verification.IsValid, verification.Count, verification.BrokenAt).ShouldBe((true, stored.Count, (DateOnly?)null));
        verification.LastPlatformSha256.ToArray().ShouldBe(previous);
    }

    [Fact]
    public void TST_043_TST_044_each_altered_chain_of_platform_documents_breaks_at_the_day_and_for_the_reason_the_vectors_name()
    {
        var broken = Load("broken.json");
        broken["spec"]!.GetValue<string>().ShouldBe(PlatformAnchorV1.Specification);
        var cases = broken["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(50);
        var breaks = new HashSet<string?>();
        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var documents = vector["platforms"]!.AsArray().Select(static item => new StoredPlatformAnchor(
                Bytes(item!["platform"]!.GetValue<string>()),
                item["leaves"] is { } leaves ? Bytes(leaves.GetValue<string>()) : null)).ToList();
            var through = Day(vector["throughDate"]);
            var verification = vector["previousPlatformSha256"] is { } trusted
                ? PlatformAnchorVerifier.Verify(documents, Day(vector["fromDate"]), Convert.FromHexString(trusted.GetValue<string>()), through)
                : PlatformAnchorVerifier.Verify(documents, through);

            var expected = vector["expected"]!;
            verification.Count.ShouldBe(expected["count"]!.GetValue<int>(), name);
            verification.BrokenAt.ShouldBe(Day(expected["brokenAt"]), name);
            verification.Break?.ToString().ShouldBe(expected["break"]?.GetValue<string>(), name);
            verification.IsValid.ShouldBe(expected["break"] is null, name);
            breaks.Add(expected["break"]?.GetValue<string>());
        }

        breaks.ShouldBe([null, .. Enum.GetNames<PlatformAnchorBreak>()], ignoreOrder: true);
    }

    [Fact]
    public void TST_044_each_proof_case_gives_its_first_break_against_its_document_and_never_throws()
    {
        var vectors = Load("proof.json");
        vectors["spec"]!.GetValue<string>().ShouldBe(PlatformAnchorV1.Specification);
        var cases = vectors["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThanOrEqualTo(60);
        var breaks = new HashSet<string?>();
        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var expected = vector["expected"]!["break"]?.GetValue<string>();
            var verdict = PlatformProofV1.Verify(Bytes(vector["proof"]!.GetValue<string>()), Bytes(vector["platform"]!.GetValue<string>()));
            verdict.Break?.ToString().ShouldBe(expected, name);
            verdict.IsValid.ShouldBe(expected is null, name);
            breaks.Add(expected);
        }

        // The verification of a proof alone never reaches the checks of the tenant and of its anchor.
        breaks.ShouldBe(
            [null, "NotCanonical", "MalformedProof", "PlatformSha256Mismatch", "PlatformNotCanonical", "MalformedPlatform", "WrongDate", "PathMismatch"],
            ignoreOrder: true);
    }

    [Fact]
    public void TST_044_each_link_case_says_whether_the_anchor_of_the_tenant_is_in_the_root_of_the_platform_with_its_first_break()
    {
        var links = Load("proof.json")["links"]!.AsArray();
        links.Count.ShouldBeGreaterThanOrEqualTo(30);
        var breaks = new HashSet<string?>();
        foreach (var vector in links)
        {
            var name = vector!["name"]!.GetValue<string>();
            var expected = vector["expected"]!["break"]?.GetValue<string>();
            var verdict = PlatformProofV1.VerifyAnchor(
                Bytes(vector["anchor"]!.GetValue<string>()),
                Guid.Parse(vector["tenant"]!.GetValue<string>()),
                Bytes(vector["proof"]!.GetValue<string>()),
                Bytes(vector["platform"]!.GetValue<string>()));
            verdict.Break?.ToString().ShouldBe(expected, name);
            verdict.IsValid.ShouldBe(expected is null, name);
            breaks.Add(expected);
        }

        breaks.ShouldBe([null, .. Enum.GetNames<PlatformProofBreak>()], ignoreOrder: true);
    }

    private static DateOnly? Day(JsonNode? node) =>
        node is null ? null : DateOnly.ParseExact(node.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, file)))!.AsObject();

    private static string SourceVectors()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                var target = Path.Combine(directory.FullName, "tests", "Jornada.Verifier.Tests", "vectors", "platform-anchor-v1");
                Directory.CreateDirectory(target);
                return target;
            }
        }

        throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
    }
}
