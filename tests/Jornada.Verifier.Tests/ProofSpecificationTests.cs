using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The edges of <c>jornada-proof/v1</c> that the vectors do not reach: the builder and what it refuses, the bounds of the reader, a proof built by hand
/// out of its form, and a verification that never throws.
/// </summary>
public sealed class ProofSpecificationTests
{
    private static readonly Guid Tenant = Guid.Parse("0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11");
    private static readonly Guid EmployerZeros = Guid.Parse("0193c1c5-0000-7000-8000-000000000001");
    private static readonly Guid EmployerLetters = Guid.Parse("0193c1c5-aaaa-7000-8000-000000000001");
    private static readonly Guid First = Guid.Parse("0193c1d0-0001-7000-8000-000000000001");
    private static readonly Guid Second = Guid.Parse("0193c1d0-0002-7000-8000-000000000001");
    private static readonly Guid Third = Guid.Parse("0193c1d0-0003-7000-8000-000000000001");
    private static readonly DateOnly Day = new(2027, 1, 15);
    private static readonly DateTimeOffset At = new(2027, 1, 16, 0, 10, 42, 137, TimeSpan.Zero);
    private static readonly AnchorAuditHeadV1 Audit = new(0, AuditV1.Genesis(Tenant));

    private static readonly AnchorLeafV1[] Leaves = [new(Third, 9, Hash(3)), new(First, 4, Hash(1)), new(Second, 7, Hash(2))];
    private static readonly AnchorLeafV1[] Other = [new(First, 3, Hash(4))];

    [Fact]
    public void A_proof_is_the_canonical_form_of_its_twelve_keys_without_any_root_and_its_reader_gives_it_back()
    {
        var (document, bytes) = Document();
        var proof = ProofV1.Create(document, EmployerLetters, Leaves, Second);
        var text = Encoding.UTF8.GetString(proof.Canonicalize());
        JsonNode.Parse(text)!.AsObject().Select(static pair => pair.Key).ShouldBe(
            ["anchorSha256", "auditPath", "date", "employer", "employerIndex", "leaf", "leafCount", "leafIndex", "tenant", "tenantLeafCount", "tenantPath", "v"]);
        text.ShouldNotContain("root", Case.Insensitive);
        text.ShouldStartWith("""{"anchorSha256":""" + "\"" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\",\"auditPath\":[");
        text.ShouldContain(""","date":"2027-01-15","employer":"0193c1c5-aaaa-7000-8000-000000000001","employerIndex":1,"leaf":{"employee":"0193c1d0-0002-7000-8000-000000000001",""");
        text.ShouldEndWith(""","leafCount":3,"leafIndex":1,"tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","tenantLeafCount":3,"tenantPath":[""" + Path(proof.TenantPath) + "],\"v\":1}");

        var read = ProofV1.Parse(proof.Canonicalize());
        read.Canonicalize().ShouldBe(proof.Canonicalize());
        (read.Tenant, read.Date, read.Employer, read.Leaf.Employee, read.LeafIndex, read.LeafCount, read.EmployerIndex, read.TenantLeafCount)
            .ShouldBe((Tenant, Day, EmployerLetters, Second, 1, 3, 1, 3));
        ProofV1.Verify(proof.Canonicalize(), bytes).ShouldBe(new ProofVerification(null));
        ProofV1.Specification.ShouldBe("jornada-proof/v1");
    }

    [Fact]
    public void The_builder_sorts_the_leaves_and_gives_the_paths_of_both_trees_for_every_leaf_of_every_employer()
    {
        var (document, bytes) = Document();
        foreach (var (employer, leaves) in new[] { (EmployerLetters, Leaves), (EmployerZeros, Other) })
        {
            foreach (var leaf in leaves)
            {
                var proof = ProofV1.Create(document, employer, Enumerable.Reverse(leaves), leaf.Employee);
                proof.Leaf.ShouldBe(leaf);
                proof.AnchorSha256.ToArray().ShouldBe(SHA256.HashData(bytes));
                ProofV1.Verify(proof, bytes).IsValid.ShouldBeTrue();
            }
        }

        // A single leaf has an empty audit path; a day with one employer has a tenant tree of two leaves.
        var single = Document(single: true);
        var lone = ProofV1.Create(single.Document, EmployerZeros, Other, First);
        (lone.LeafIndex, lone.LeafCount, lone.AuditPath.Count, lone.EmployerIndex, lone.TenantLeafCount, lone.TenantPath.Count).ShouldBe((0, 1, 0, 0, 2, 1));
        ProofV1.Verify(lone.Canonicalize(), single.Bytes).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void The_builder_refuses_an_employer_absent_that_day_other_leaves_an_employee_without_a_leaf_and_a_document_that_does_not_give_its_root()
    {
        var (document, _) = Document();
        Should.Throw<ArgumentException>(() => ProofV1.Create(document, Guid.Parse("0193c1c5-bbbb-7000-8000-000000000001"), Leaves, First)).ParamName.ShouldBe("employer");
        Should.Throw<ArgumentException>(() => ProofV1.Create(document, EmployerLetters, Leaves[..2], First)).ParamName.ShouldBe("leaves");
        Should.Throw<ArgumentException>(() => ProofV1.Create(document, EmployerLetters, [Leaves[0], Leaves[1], new AnchorLeafV1(Second, 8, Hash(2))], First)).ParamName.ShouldBe("leaves");
        Should.Throw<ArgumentException>(() => ProofV1.Create(document, EmployerZeros, Leaves, First)).ParamName.ShouldBe("leaves");
        Should.Throw<ArgumentException>(() => ProofV1.Create(document, EmployerZeros, Other, Second)).ParamName.ShouldBe("employee");
        Should.Throw<ArgumentException>(() => ProofV1.Create(document with { TenantRoot = Hash(9) }, EmployerZeros, Other, First)).ParamName.ShouldBe("anchor");
        Should.Throw<ArgumentNullException>(() => ProofV1.Create(null!, EmployerZeros, Other, First));
        Should.Throw<ArgumentNullException>(() => ProofV1.Create(document, EmployerZeros, null!, First));
    }

    [Fact]
    public void A_proof_built_by_hand_out_of_its_form_gives_no_bytes_and_verifies_as_malformed_without_throwing()
    {
        var (document, bytes) = Document();
        var proof = ProofV1.Create(document, EmployerLetters, Leaves, Second);
        ProofV1[] malformed =
        [
            proof with { LeafIndex = -1 },
            proof with { LeafCount = 0 },
            proof with { EmployerIndex = -1 },
            proof with { TenantLeafCount = 0 },
            proof with { AnchorSha256 = Hash(1).AsMemory(0, 31) },
            proof with { AuditPath = [Hash(1), Hash(2).AsSpan(0, 31).ToArray()] },
            proof with { TenantPath = [null!] },
            proof with { AuditPath = null! },
            proof with { Leaf = new AnchorLeafV1(Second, 0, Hash(2)) },
            proof with { Leaf = null! },
        ];
        foreach (var bad in malformed)
        {
            Should.Throw<ArgumentException>(() => bad.Canonicalize());
            ProofV1.Verify(bad, bytes).Break.ShouldBe(ProofBreak.MalformedProof);
        }

        Should.Throw<ArgumentNullException>(() => ProofV1.Verify((ProofV1)null!, bytes));
    }

    [Fact]
    public void The_reader_takes_the_indices_from_0_and_the_counts_from_1_up_to_int_max_and_refuses_the_rest()
    {
        var (document, bytes) = Document();
        var proof = ProofV1.Create(document, EmployerLetters, Leaves, Second);
        var node = JsonNode.Parse(proof.Canonicalize())!.AsObject();
        string Changed(string key, JsonNode? value)
        {
            var copy = node.DeepClone().AsObject();
            copy[key] = value?.DeepClone();
            return Encoding.UTF8.GetString(Jcs.Canonicalize(copy));
        }

        ProofV1.Parse(Bytes(Changed("leafIndex", int.MaxValue))).LeafIndex.ShouldBe(int.MaxValue);
        ProofV1.Parse(Bytes(Changed("tenantLeafCount", int.MaxValue))).TenantLeafCount.ShouldBe(int.MaxValue);
        ProofV1.Parse(Bytes(Changed("employerIndex", 0))).EmployerIndex.ShouldBe(0);
        foreach (var (key, value) in new (string, JsonNode?)[]
        {
            ("leafIndex", -1), ("leafIndex", 2_147_483_648L), ("leafCount", 0), ("employerIndex", "1"), ("tenantLeafCount", null), ("v", 0),
            ("auditPath", new JsonArray(JsonValue.Create(7))), ("tenantPath", new JsonObject()), ("leaf", new JsonArray()),
        })
        {
            Should.Throw<ProofFormatException>(() => ProofV1.Parse(Bytes(Changed(key, value))), $"{key} = {value?.ToJsonString()}");
            ProofV1.Verify(Bytes(Changed(key, value)), bytes).Break.ShouldBe(ProofBreak.MalformedProof);
        }

        Should.Throw<ProofFormatException>(() => ProofV1.Parse(Bytes("not a proof")));
        Should.Throw<ProofFormatException>(() => ProofV1.Parse(Bytes("{}")));
    }

    [Fact]
    public void A_proof_against_an_anchor_whose_root_changed_names_the_tree_that_no_longer_holds_and_garbage_never_throws()
    {
        var (document, bytes) = Document();
        var proof = ProofV1.Create(document, EmployerLetters, Leaves, Second);

        // An anchor with another tenantRoot, and a proof that names it: the leaf is still in its employer, but the employer is no longer in the day.
        var rerooted = (document with { TenantRoot = Hash(9) }).Canonicalize();
        ProofV1.Verify(proof with { AnchorSha256 = SHA256.HashData(rerooted) }, rerooted).Break.ShouldBe(ProofBreak.TenantPathMismatch);

        // An anchor whose employer has another root: the leaf is no longer in it.
        var element = document.Employers[1] with { Root = Hash(8) };
        var rebranched = (document with { Employers = [document.Employers[0], element] }).Canonicalize();
        ProofV1.Verify(proof with { AnchorSha256 = SHA256.HashData(rebranched) }, rebranched).Break.ShouldBe(ProofBreak.LeafPathMismatch);

        foreach (var garbage in new[] { "", "null", "[]", "{", "\"proof\"", "{\"v\":1}", new string('[', 10_000) })
        {
            ProofV1.Verify(Bytes(garbage), bytes).IsValid.ShouldBeFalse(garbage.Length > 20 ? "deep nesting" : garbage);
            ProofV1.Verify(proof.Canonicalize(), Bytes(garbage)).Break.ShouldBe(ProofBreak.AnchorSha256Mismatch);
        }

        foreach (var garbage in new[] { "", "null", "{}", "not an anchor" })
        {
            ProofV1.Verify(proof with { AnchorSha256 = SHA256.HashData(Bytes(garbage)) }, Bytes(garbage)).IsValid.ShouldBeFalse(garbage);
        }
    }

    private static (AnchorDocumentV1 Document, byte[] Bytes) Document(bool single = false)
    {
        AnchorEmployerV1[] employers = single
            ? [AnchorV1.Employer(EmployerZeros, Other)]
            : [AnchorV1.Employer(EmployerLetters, Leaves), AnchorV1.Employer(EmployerZeros, Other)];
        var document = AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), employers, Audit, At, "Jornada.Worker/1.5.0");
        return (document, document.Canonicalize());
    }

    private static string Path(IReadOnlyList<byte[]> nodes) => string.Join(",", nodes.Select(static node => "\"" + Convert.ToHexStringLower(node) + "\""));

    private static byte[] Hash(int seed) => SHA256.HashData([(byte)seed]);

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
