using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-043 (the part that does not need storage) and TST-044 for the daily anchor: the C# implementation of <c>jornada-anchor/v1</c> gives exactly
/// the roots, paths, documents, hashes and breaks of the golden vectors of <c>vectors/anchor-v1</c>, computed with the reference verifier in Python
/// (<c>python/jornada_ledger_ref.py</c>), which CI runs over them as well. The Merkle tree is checked against the leaves of the Certificate Transparency
/// reference implementation, whose root for 8 leaves is published.
/// </summary>
public sealed class AnchorGoldenVectorTests
{
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "anchor-v1");

    [Fact]
    public void TST_043_the_merkle_tree_gives_the_roots_and_audit_paths_of_rfc_6962_and_proves_each_leaf_with_rfc_9162()
    {
        var merkle = Load("merkle.json");
        var data = merkle["leaves"]!.AsArray().Select(static leaf => Convert.FromHexString(leaf!.GetValue<string>())).ToList();
        Convert.ToHexStringLower(MerkleTree.EmptyRoot()).ShouldBe(merkle["emptyRoot"]!.GetValue<string>());
        MerkleTree.Root([]).ShouldBe(MerkleTree.EmptyRoot());

        var trees = merkle["trees"]!.AsArray();
        trees.Count.ShouldBe(8);
        foreach (var tree in trees)
        {
            var size = tree!["size"]!.GetValue<int>();
            var hashes = data.Take(size).Select(static item => MerkleTree.LeafHash(item)).ToList();
            var root = MerkleTree.Root(hashes);
            Convert.ToHexStringLower(root).ShouldBe(tree["root"]!.GetValue<string>(), $"root of {size}");
            var paths = tree["paths"]!.AsArray();
            paths.Count.ShouldBe(size);
            for (var index = 0; index < size; index++)
            {
                var expected = paths[index]!.AsArray().Select(static node => node!.GetValue<string>()).ToList();
                var path = MerkleTree.AuditPath(index, hashes);
                path.Select(static node => Convert.ToHexStringLower(node)).ShouldBe(expected, $"path {index} of {size}");
                MerkleTree.VerifyInclusion(hashes[index], index, size, path, root).ShouldBeTrue($"proof {index} of {size}");
            }
        }

        // The published root of the 8 leaves of the Certificate Transparency reference implementation.
        trees[^1]!["root"]!.GetValue<string>().ShouldBe("5dc9da79a70659a9ad559cb701ded9a2ab9d823aad2f4960cfe370eff4604328");
    }

    [Fact]
    public void TST_043_a_proof_altered_in_its_index_path_root_or_size_proves_nothing_and_never_throws()
    {
        var bad = Load("merkle.json")["badProofs"]!.AsArray();
        bad.Count.ShouldBeGreaterThanOrEqualTo(9);
        foreach (var proof in bad)
        {
            var name = proof!["name"]!.GetValue<string>();
            MerkleTree.VerifyInclusion(
                    Convert.FromHexString(proof["leafHash"]!.GetValue<string>()),
                    proof["index"]!.GetValue<long>(),
                    proof["treeSize"]!.GetValue<long>(),
                    proof["path"]!.AsArray().Select(static node => Convert.FromHexString(node!.GetValue<string>())).ToList(),
                    Convert.FromHexString(proof["root"]!.GetValue<string>()))
                .ShouldBeFalse(name);
        }
    }

    [Fact]
    public void TST_043_TST_044_each_day_of_the_vectors_gives_its_employer_trees_leaves_file_document_and_proofs_and_the_chain_holds()
    {
        var chain = Load("chain.json");
        chain["spec"]!.GetValue<string>().ShouldBe(AnchorV1.Specification);
        var tenant = Guid.Parse(chain["tenant"]!.GetValue<string>());
        var previous = AnchorV1.Genesis(tenant);
        Convert.ToHexStringLower(previous).ShouldBe(chain["genesis"]!.GetValue<string>());
        Convert.ToHexStringLower(AuditV1.Genesis(tenant)).ShouldBe(chain["auditGenesis"]!.GetValue<string>());

        var stored = new List<StoredAnchor>();
        foreach (var day in chain["days"]!.AsArray())
        {
            var date = DateOnly.ParseExact(day!["date"]!.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var employers = new List<AnchorEmployerV1>();
            var leavesByEmployer = new Dictionary<Guid, IReadOnlyList<AnchorLeafV1>>();
            var files = new Dictionary<Guid, ReadOnlyMemory<byte>>();
            foreach (var vector in day["employers"]!.AsArray())
            {
                var employer = Guid.Parse(vector!["employer"]!.GetValue<string>());
                var leaves = vector["leaves"]!.AsArray().Select(static leaf => new AnchorLeafV1(
                    Guid.Parse(leaf!["employee"]!.GetValue<string>()),
                    leaf["seq"]!.GetValue<long>(),
                    Convert.FromHexString(leaf["entryHash"]!.GetValue<string>()))).ToList();

                // The leaves come in any order: the element, the file and the tree sort them by employee.
                var element = AnchorV1.Employer(employer, leaves);
                element.LeafCount.ShouldBe(leaves.Count);
                Convert.ToHexStringLower(element.Root.Span).ShouldBe(vector["root"]!.GetValue<string>(), $"{date} {employer}");
                var file = AnchorV1.LeavesFile(leaves);
                Encoding.UTF8.GetString(file).ShouldBe(vector["leavesFile"]!.GetValue<string>(), $"{date} {employer}");
                Convert.ToHexStringLower(SHA256.HashData(file)).ShouldBe(vector["leavesSha256"]!.GetValue<string>(), $"{date} {employer}");
                var parsed = AnchorV1.ParseLeavesFile(file);
                parsed.Select(static leaf => leaf.Employee).ShouldBe(AnchorV1.OrderLeaves(leaves).Select(static leaf => leaf.Employee));
                parsed.Select(static leaf => leaf.CanonicalBytes()).ShouldBe(AnchorV1.OrderLeaves(leaves).Select(static leaf => leaf.CanonicalBytes()));

                employers.Add(element);
                leavesByEmployer[employer] = AnchorV1.OrderLeaves(leaves);
                files[employer] = file;
            }

            var audit = day["audit"]!;
            var head = new AnchorAuditHeadV1(audit["seq"]!.GetValue<long>(), Convert.FromHexString(audit["entryHash"]!.GetValue<string>()));
            var document = AnchorDocumentV1.Create(
                tenant,
                date,
                previous,
                employers,
                head,
                DateTimeOffset.Parse(day["generatedAt"]!.GetValue<string>(), CultureInfo.InvariantCulture),
                day["generator"]!.GetValue<string>());
            var bytes = document.Canonicalize();
            Encoding.UTF8.GetString(bytes).ShouldBe(day["anchor"]!.GetValue<string>(), $"{date}");
            Convert.ToHexStringLower(document.TenantRoot.Span).ShouldBe(day["tenantRoot"]!.GetValue<string>(), $"{date}");
            var sha = AnchorDocumentV1.Sha256(bytes);
            Convert.ToHexStringLower(sha).ShouldBe(day["anchorSha256"]!.GetValue<string>(), $"{date}");

            // Read back from its bytes, the document is the same one and gives the same bytes.
            var read = AnchorDocumentV1.Parse(bytes);
            read.Tenant.ShouldBe(tenant);
            read.Date.ShouldBe(date);
            read.PrevAnchorSha256.ToArray().ShouldBe(previous);
            read.Employers.Select(static element => element.Employer).ShouldBe(document.Employers.Select(static element => element.Employer));
            read.Audit.Seq.ShouldBe(head.Seq);
            read.Canonicalize().ShouldBe(bytes);

            // Each proof of the vectors goes from the leaf of an employee to the root of its employer and from that element to the tenant root.
            var tenantHashes = AnchorV1.TenantLeafHashes(document.Employers, head);
            foreach (var proof in day["proofs"]!.AsArray())
            {
                var employer = Guid.Parse(proof!["employer"]!.GetValue<string>());
                var employee = Guid.Parse(proof["employee"]!.GetValue<string>());
                var leaves = leavesByEmployer[employer];
                var index = leaves.ToList().FindIndex(leaf => leaf.Employee == employee);
                index.ShouldBe(proof["index"]!.GetValue<int>());
                var leafHash = leaves[index].Hash();
                Convert.ToHexStringLower(leafHash).ShouldBe(proof["leafHash"]!.GetValue<string>());
                var path = MerkleTree.AuditPath(index, leaves.Select(static leaf => leaf.Hash()).ToList());
                path.Select(static node => Convert.ToHexStringLower(node)).ShouldBe(Strings(proof["auditPath"]!));
                var element = document.Employers.Single(item => item.Employer == employer);
                MerkleTree.VerifyInclusion(leafHash, index, element.LeafCount, path, element.Root.Span).ShouldBeTrue();

                var tenantIndex = document.Employers.ToList().IndexOf(element);
                tenantIndex.ShouldBe(proof["tenantIndex"]!.GetValue<int>());
                var tenantPath = MerkleTree.AuditPath(tenantIndex, tenantHashes);
                tenantPath.Select(static node => Convert.ToHexStringLower(node)).ShouldBe(Strings(proof["tenantPath"]!));
                MerkleTree.VerifyInclusion(MerkleTree.LeafHash(element.CanonicalBytes()), tenantIndex, tenantHashes.Count, tenantPath, document.TenantRoot.Span)
                    .ShouldBeTrue();
            }

            // The leaves files the day stores, one per employer of the document, are the ones built from its leaves.
            var storedLeaves = day["leaves"]!.AsObject();
            storedLeaves.Select(static pair => Guid.Parse(pair.Key)).Order().ShouldBe(files.Keys.Order(), $"{date}");
            foreach (var (key, value) in storedLeaves)
            {
                Encoding.UTF8.GetString(files[Guid.Parse(key)].Span).ShouldBe(value!.GetValue<string>(), $"{date} {key}");
            }

            stored.Add(new StoredAnchor(bytes, files));
            previous = sha;
        }

        var lastDay = DateOnly.ParseExact(chain["days"]!.AsArray()[^1]!["date"]!.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var verification = AnchorVerifier.Verify(tenant, stored, lastDay);
        verification.IsValid.ShouldBeTrue();
        verification.Count.ShouldBe(stored.Count);
        verification.BrokenAt.ShouldBeNull();
        verification.LastAnchorSha256.ToArray().ShouldBe(previous);

        // A day without activity commits to the audit head alone: its tenant root is the hash of that leaf, never the root of an empty tree.
        var quiet = AnchorDocumentV1.Parse(stored[1].Bytes);
        quiet.Employers.ShouldBeEmpty();
        quiet.TenantRoot.ToArray().ShouldBe(MerkleTree.LeafHash(quiet.Audit.CanonicalBytes()));
    }

    [Fact]
    public void TST_043_TST_044_each_altered_chain_of_anchors_of_the_vectors_breaks_at_the_day_and_for_the_reason_the_vectors_name()
    {
        var broken = Load("broken.json");
        broken["spec"]!.GetValue<string>().ShouldBe(AnchorV1.Specification);
        var tenant = Guid.Parse(broken["tenant"]!.GetValue<string>());
        var cases = broken["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThan(40);

        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var anchors = vector["anchors"]!.AsArray().Select(static item => new StoredAnchor(
                Encoding.UTF8.GetBytes(item!["anchor"]!.GetValue<string>()),
                item["leaves"] is JsonObject leaves
                    ? leaves.ToDictionary(static pair => Guid.Parse(pair.Key), static pair => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(pair.Value!.GetValue<string>()))
                    : null)).ToList();
            var caseTenant = vector["tenant"] is { } other ? Guid.Parse(other.GetValue<string>()) : tenant;
            var through = Day(vector["throughDate"]);
            var verification = vector["previousAnchorSha256"] is { } trusted
                ? AnchorVerifier.Verify(caseTenant, anchors, Day(vector["fromDate"]), Convert.FromHexString(trusted.GetValue<string>()), through)
                : AnchorVerifier.Verify(caseTenant, anchors, through);

            var expected = vector["expected"]!;
            verification.Count.ShouldBe(expected["count"]!.GetValue<int>(), name);
            verification.BrokenAt.ShouldBe(Day(expected["brokenAt"]), name);
            verification.Break?.ToString().ShouldBe(expected["break"]?.GetValue<string>(), name);
            verification.IsValid.ShouldBe(expected["break"] is null, name);
        }
    }

    private static DateOnly? Day(JsonNode? node) =>
        node is null ? null : DateOnly.ParseExact(node.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static List<string> Strings(JsonNode node) => node.AsArray().Select(static item => item!.GetValue<string>()).ToList();

    private static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, file)))!.AsObject();
}
