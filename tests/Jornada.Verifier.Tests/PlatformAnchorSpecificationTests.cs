using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The edges of <c>jornada-platform-anchor/v1</c> (BLK-F1-031 part 31g-1; ADR-IMP-013) that the vectors do not reach: the genesis and the hash of a
/// tenant, the order of the leaves, the builders and what they refuse, what the public documents never carry, and verifications that never throw.
/// </summary>
public sealed class PlatformAnchorSpecificationTests
{
    private static readonly Guid Tenant = Guid.Parse("0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11");
    private static readonly Guid Other = Guid.Parse("0193c1c4-0000-7000-8000-000000000002");
    private static readonly Guid Third = Guid.Parse("0193c1c4-aaaa-7000-8000-000000000003");
    private static readonly DateOnly Day = new(2027, 1, 15);
    private static readonly DateTimeOffset At = new(2027, 1, 15, 18, 40, 12, 345, TimeSpan.FromHours(-6));
    private static readonly byte[] Hash = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];

    [Fact]
    public void The_genesis_and_the_hash_of_a_tenant_are_hashes_of_their_texts_and_differ_from_the_genesis_of_any_tenant_anchor()
    {
        PlatformAnchorV1.Specification.ShouldBe("jornada-platform-anchor/v1");
        PlatformAnchorV1.Genesis().ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes("jornada-platform-anchor/v1|genesis")));
        PlatformAnchorV1.TenantHash(Tenant)
            .ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes("jornada-platform-anchor/v1|tenant|0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11")));
        PlatformAnchorV1.TenantHash(Tenant).ShouldNotBe(PlatformAnchorV1.TenantHash(Other));
        PlatformAnchorV1.TenantHash(Tenant).ShouldNotBe(AnchorV1.Genesis(Tenant));
        PlatformAnchorV1.Genesis().ShouldNotBe(AnchorV1.Genesis(Tenant));
    }

    [Fact]
    public void Leaves_are_sorted_by_the_bytes_of_the_hash_of_the_tenant_which_is_the_ordinal_order_of_its_lowercase_hex()
    {
        var leaves = new[] { Tenant, Other, Third }.Select(static tenant => new PlatformLeafV1(PlatformAnchorV1.TenantHash(tenant), Hash)).ToList();
        var ordered = PlatformAnchorV1.OrderLeaves(leaves);
        ordered.Select(static leaf => Convert.ToHexStringLower(leaf.Tenant.Span))
            .ShouldBe(leaves.Select(static leaf => Convert.ToHexStringLower(leaf.Tenant.Span)).Order(StringComparer.Ordinal));
        PlatformAnchorV1.CompareTenants([0x0f], [0xa0]).ShouldBeLessThan(0);
        PlatformAnchorV1.CompareTenants(Hash, Hash).ShouldBe(0);

        // One leaf per tenant and day, and every hash of 32 bytes.
        Should.Throw<ArgumentException>(() => PlatformAnchorV1.OrderLeaves([leaves[0], leaves[0] with { AnchorSha256 = SHA256.HashData(Hash) }]));
        Should.Throw<ArgumentException>(() => PlatformAnchorV1.Root([new PlatformLeafV1(Hash.AsMemory(0, 31), Hash)]));
        Should.Throw<ArgumentException>(() => PlatformAnchorV1.LeavesFile([new PlatformLeafV1(Hash, Hash.AsMemory(0, 31))]));
        Should.Throw<ArgumentNullException>(() => PlatformAnchorV1.OrderLeaves(null!));
    }

    [Fact]
    public void A_leaf_is_the_canonical_form_of_anchor_sha256_and_the_hash_of_the_tenant_and_never_the_id()
    {
        var anchor = Encoding.UTF8.GetBytes("""{"v":1}""");
        var leaf = PlatformLeafV1.Of(Tenant, anchor);
        leaf.Tenant.ToArray().ShouldBe(PlatformAnchorV1.TenantHash(Tenant));
        leaf.AnchorSha256.ToArray().ShouldBe(SHA256.HashData(anchor));
        var text = Encoding.UTF8.GetString(leaf.CanonicalBytes());
        text.ShouldBe(
            "{\"anchorSha256\":\"" + Convert.ToHexStringLower(SHA256.HashData(anchor)) + "\",\"tenant\":\"" + Convert.ToHexStringLower(PlatformAnchorV1.TenantHash(Tenant)) + "\"}");
        text.ShouldNotContain(Tenant.ToString("D"));
        leaf.Hash().ShouldBe(SHA256.HashData([0x00, .. leaf.CanonicalBytes()]));
        PlatformLeafV1.Parse(leaf.CanonicalBytes()).CanonicalBytes().ShouldBe(leaf.CanonicalBytes());

        var hex = Convert.ToHexStringLower(Hash);
        Should.Throw<PlatformAnchorFormatException>(() => PlatformLeafV1.Parse(Bytes($$"""{"anchorSha256":"{{hex}}","tenant":"{{Tenant:D}}"}""")));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformLeafV1.Parse(Bytes($$"""{"anchorSha256":"{{hex.ToUpperInvariant()}}","tenant":"{{hex}}"}""")));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformLeafV1.Parse(Bytes($$"""{"anchorSha256":"{{hex}}","date":"2027-01-15","tenant":"{{hex}}"}""")));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformLeafV1.Parse(Bytes("not json")));
        Should.Throw<ArgumentException>(() => new PlatformLeafV1(Hash, Hash.AsMemory(0, 16)).CanonicalBytes());
    }

    [Fact]
    public void A_leaves_file_is_read_only_when_each_line_is_a_canonical_leaf_ended_by_a_line_feed_and_sorted_by_tenant()
    {
        var leaves = new[] { Tenant, Other }.Select(static tenant => new PlatformLeafV1(PlatformAnchorV1.TenantHash(tenant), Hash)).ToList();
        var file = PlatformAnchorV1.LeavesFile(leaves);
        PlatformAnchorV1.ParseLeavesFile(file).Select(static leaf => leaf.CanonicalBytes())
            .ShouldBe(PlatformAnchorV1.OrderLeaves(leaves).Select(static leaf => leaf.CanonicalBytes()));
        PlatformAnchorV1.LeavesFile([]).ShouldBeEmpty();
        PlatformAnchorV1.ParseLeavesFile(ReadOnlyMemory<byte>.Empty).ShouldBeEmpty();

        var lines = Encoding.UTF8.GetString(file).Split('\n');
        Should.Throw<PlatformAnchorFormatException>(() => PlatformAnchorV1.ParseLeavesFile(file.AsMemory(0, file.Length - 1)));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformAnchorV1.ParseLeavesFile(Bytes(lines[1] + "\n" + lines[0] + "\n")));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformAnchorV1.ParseLeavesFile(Bytes(lines[0] + "\n" + lines[0] + "\n")));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformAnchorV1.ParseLeavesFile(Bytes(lines[0].Replace(",", ", ", StringComparison.Ordinal) + "\n")));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformAnchorV1.ParseLeavesFile(Bytes(lines[0] + "\r\n")));
    }

    [Fact]
    public void A_document_without_tenants_has_the_root_of_the_empty_tree_and_exactly_its_seven_keys_without_a_count()
    {
        var document = PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), [], At, "Jornada.Worker/1.4.2");
        document.Root.ToArray().ShouldBe(SHA256.HashData([]));
        document.GeneratedAt.ShouldBe("2027-01-16T00:40:12.345Z");
        var text = Encoding.UTF8.GetString(document.Canonicalize());
        text.ShouldBe(
            "{\"basis\":\"UTC\",\"date\":\"2027-01-15\",\"generatedAt\":\"2027-01-16T00:40:12.345Z\",\"generator\":\"Jornada.Worker/1.4.2\","
            + "\"prevPlatformSha256\":\"" + Convert.ToHexStringLower(PlatformAnchorV1.Genesis()) + "\","
            + "\"root\":\"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855\",\"v\":1}");
        JsonNode.Parse(text)!.AsObject().Select(static pair => pair.Key).ShouldBe(["basis", "date", "generatedAt", "generator", "prevPlatformSha256", "root", "v"]);
        PlatformDocumentV1.Sha256(document.Canonicalize()).ShouldBe(SHA256.HashData(document.Canonicalize()));
        PlatformDocumentV1.Parse(document.Canonicalize()).Canonicalize().ShouldBe(document.Canonicalize());

        // With one tenant the root is the hash of its leaf; with more, the leaves are sorted whatever order they come in.
        var one = new PlatformLeafV1(PlatformAnchorV1.TenantHash(Tenant), Hash);
        PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), [one], At, "Jornada.Worker/1").Root.ToArray().ShouldBe(one.Hash());
        var two = new PlatformLeafV1(PlatformAnchorV1.TenantHash(Other), Hash);
        PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), [one, two], At, "Jornada.Worker/1").Root.ToArray()
            .ShouldBe(PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), [two, one], At, "Jornada.Worker/1").Root.ToArray());
    }

    [Fact]
    public void A_document_refuses_what_its_reader_would_refuse_and_its_reader_refuses_an_anchor_of_a_tenant()
    {
        Should.Throw<ArgumentException>(() => PlatformDocumentV1.Create(Day, Hash.AsMemory(0, 31), [], At, "Jornada.Worker/1"));
        Should.Throw<ArgumentException>(() => PlatformDocumentV1.Create(Day, Hash, [], At, "Jornada Worker"));
        Should.Throw<ArgumentException>(() => PlatformDocumentV1.Create(Day, Hash, [], At, new string('J', AnchorV1.MaxGeneratorLength + 1)));
        var one = new PlatformLeafV1(PlatformAnchorV1.TenantHash(Tenant), Hash);
        Should.Throw<ArgumentException>(() => PlatformDocumentV1.Create(Day, Hash, [one, one], At, "Jornada.Worker/1"));

        var document = PlatformDocumentV1.Create(Day, Hash, [one], At, "Jornada.Worker/1");
        Should.Throw<ArgumentException>(() => (document with { GeneratedAt = "2027-01-16T00:40:12Z" }).Canonicalize());
        Should.Throw<ArgumentException>(() => (document with { Root = Hash.AsMemory(0, 8) }).Canonicalize());
        Should.Throw<ArgumentException>(() => (document with { Generator = "" }).Canonicalize());

        var anchor = AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), [], new AnchorAuditHeadV1(0, AuditV1.Genesis(Tenant)), At, "Jornada.Worker/1");
        Should.Throw<PlatformAnchorFormatException>(() => PlatformDocumentV1.Parse(anchor.Canonicalize()));
        Should.Throw<PlatformAnchorFormatException>(() => PlatformDocumentV1.Parse(Bytes("[]")));
    }

    [Fact]
    public void A_proof_is_the_canonical_form_of_its_eight_keys_without_the_root_nor_the_id_of_the_tenant_and_its_reader_gives_it_back()
    {
        var (document, bytes, leaves) = Platform();
        var proof = PlatformProofV1.Create(document, Enumerable.Reverse(leaves), PlatformAnchorV1.TenantHash(Tenant));
        var text = Encoding.UTF8.GetString(proof.Canonicalize());
        JsonNode.Parse(text)!.AsObject().Select(static pair => pair.Key)
            .ShouldBe(["anchorSha256", "auditPath", "date", "leafCount", "leafIndex", "platformSha256", "tenant", "v"]);
        text.ShouldNotContain("root", Case.Insensitive);
        text.ShouldNotContain(Tenant.ToString("D"));
        text.ShouldContain("\"date\":\"2027-01-15\",\"leafCount\":3,");
        text.ShouldContain("\"platformSha256\":\"" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\",\"tenant\":\"" + Convert.ToHexStringLower(PlatformAnchorV1.TenantHash(Tenant)) + "\",\"v\":1}");
        proof.Leaf.CanonicalBytes().ShouldBe(leaves.Single(leaf => leaf.Tenant.Span.SequenceEqual(PlatformAnchorV1.TenantHash(Tenant))).CanonicalBytes());

        var read = PlatformProofV1.Parse(proof.Canonicalize());
        read.Canonicalize().ShouldBe(proof.Canonicalize());
        (read.Date, read.LeafIndex, read.LeafCount).ShouldBe((Day, proof.LeafIndex, 3));
        PlatformProofV1.Verify(proof.Canonicalize(), bytes).ShouldBe(new PlatformProofVerification(null));
        PlatformProofV1.Verify(proof, bytes).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void The_builder_gives_a_proof_for_every_tenant_of_the_day_and_refuses_a_tenant_without_an_anchor_and_leaves_of_another_tree()
    {
        var (document, bytes, leaves) = Platform();
        foreach (var leaf in leaves)
        {
            PlatformProofV1.Verify(PlatformProofV1.Create(document, leaves, leaf.Tenant).Canonicalize(), bytes).IsValid.ShouldBeTrue();
        }

        Should.Throw<ArgumentException>(() => PlatformProofV1.Create(document, leaves, PlatformAnchorV1.TenantHash(Guid.Parse("0193c1c4-ffff-7000-8000-000000000009"))));
        Should.Throw<ArgumentException>(() => PlatformProofV1.Create(document, leaves.Take(2), leaves[0].Tenant));
        Should.Throw<ArgumentException>(() => PlatformProofV1.Create(document, leaves, Hash.AsMemory(0, 31)));
        Should.Throw<ArgumentException>(() => PlatformProofV1.Create(document with { Generator = "with a space" }, leaves, leaves[0].Tenant));
        Should.Throw<ArgumentNullException>(() => PlatformProofV1.Create(null!, leaves, leaves[0].Tenant));

        // A single tenant has an empty path: its leaf is the root.
        var single = PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), [leaves[0]], At, "Jornada.Worker/1");
        var proof = PlatformProofV1.Create(single, [leaves[0]], leaves[0].Tenant);
        (proof.LeafIndex, proof.LeafCount, proof.AuditPath.Count).ShouldBe((0, 1, 0));
        PlatformProofV1.Verify(proof.Canonicalize(), single.Canonicalize()).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void A_proof_built_by_hand_out_of_its_form_is_malformed_and_no_bytes_make_a_verification_throw()
    {
        var (document, bytes, leaves) = Platform();
        var proof = PlatformProofV1.Create(document, leaves, leaves[1].Tenant);
        PlatformProofV1.Verify(proof with { LeafIndex = -1 }, bytes).Break.ShouldBe(PlatformProofBreak.MalformedProof);
        PlatformProofV1.Verify(proof with { LeafCount = 0 }, bytes).Break.ShouldBe(PlatformProofBreak.MalformedProof);
        PlatformProofV1.Verify(proof with { Tenant = Hash.AsMemory(0, 31) }, bytes).Break.ShouldBe(PlatformProofBreak.MalformedProof);
        PlatformProofV1.Verify(proof with { AuditPath = [Hash.AsSpan(0, 31).ToArray()] }, bytes).Break.ShouldBe(PlatformProofBreak.MalformedProof);
        PlatformProofV1.Verify(proof with { AuditPath = null! }, bytes).Break.ShouldBe(PlatformProofBreak.MalformedProof);
        Should.Throw<ArgumentNullException>(() => PlatformProofV1.Verify((PlatformProofV1)null!, bytes));

        // Every prefix of the proof and of the document, and the bytes of one as the other: a verdict, never an exception.
        var proofBytes = proof.Canonicalize();
        var anchor = Encoding.UTF8.GetBytes("""{"v":1}""");
        for (var length = 0; length <= proofBytes.Length; length++)
        {
            PlatformProofV1.Verify(proofBytes.AsMemory(0, length), bytes).ShouldNotBeNull();
            PlatformProofV1.VerifyAnchor(anchor, Tenant, proofBytes.AsMemory(0, length), bytes).ShouldNotBeNull();
        }

        for (var length = 0; length < bytes.Length; length++)
        {
            PlatformProofV1.Verify(proofBytes, bytes.AsMemory(0, length)).Break.ShouldBe(PlatformProofBreak.PlatformSha256Mismatch);
        }

        PlatformProofV1.Verify(bytes, proofBytes).Break.ShouldBe(PlatformProofBreak.MalformedProof);
        PlatformProofV1.Verify(Encoding.UTF8.GetBytes("\"\\ud800\""), bytes).Break.ShouldBe(PlatformProofBreak.NotCanonical);
    }

    [Fact]
    public void The_link_needs_the_anchor_of_the_tenant_of_that_day_and_the_proof_of_its_hash()
    {
        var other = AnchorOf(Other, Day);
        var anchor = AnchorOf(Tenant, Day);
        var leaves = new List<PlatformLeafV1> { PlatformLeafV1.Of(Tenant, anchor), PlatformLeafV1.Of(Other, other) };
        var document = PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), leaves, At, "Jornada.Worker/1");
        var bytes = document.Canonicalize();
        var proof = PlatformProofV1.Create(document, leaves, PlatformAnchorV1.TenantHash(Tenant)).Canonicalize();

        PlatformProofV1.VerifyAnchor(anchor, Tenant, proof, bytes).IsValid.ShouldBeTrue();
        PlatformProofV1.VerifyAnchor(other, Other, proof, bytes).Break.ShouldBe(PlatformProofBreak.WrongTenant);
        PlatformProofV1.VerifyAnchor(other, Tenant, proof, bytes).Break.ShouldBe(PlatformProofBreak.AnchorSha256Mismatch);
        PlatformProofV1.VerifyAnchor(AnchorOf(Tenant, Day.AddDays(1)), Tenant, proof, bytes).Break.ShouldBe(PlatformProofBreak.AnchorSha256Mismatch);

        // The link only reads the anchor: an anchor that is not the first of its tenant links the same way.
        var later = AnchorDocumentV1.Create(Tenant, Day, SHA256.HashData(Hash), [], new AnchorAuditHeadV1(4, Hash), At, "Jornada.Worker/1").Canonicalize();
        var laterLeaves = new List<PlatformLeafV1> { PlatformLeafV1.Of(Tenant, later) };
        var laterDocument = PlatformDocumentV1.Create(Day, Hash, laterLeaves, At, "Jornada.Worker/1");
        PlatformProofV1.VerifyAnchor(later, Tenant, PlatformProofV1.Create(laterDocument, laterLeaves, laterLeaves[0].Tenant).Canonicalize(), laterDocument.Canonicalize())
            .IsValid.ShouldBeTrue();
    }

    [Fact]
    public void The_verifier_takes_a_range_after_a_trusted_day_and_breaks_at_the_first_day_missing_up_to_the_last_day_required()
    {
        var first = PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), [], At, "Jornada.Worker/1").Canonicalize();
        var second = PlatformDocumentV1.Create(Day.AddDays(1), SHA256.HashData(first), [], At.AddDays(1), "Jornada.Worker/1").Canonicalize();

        var whole = PlatformAnchorVerifier.Verify([new StoredPlatformAnchor(first), new StoredPlatformAnchor(second, [])], Day.AddDays(1));
        whole.IsValid.ShouldBeTrue();
        whole.LastPlatformSha256.ToArray().ShouldBe(SHA256.HashData(second));

        var range = PlatformAnchorVerifier.Verify([new StoredPlatformAnchor(second)], Day.AddDays(1), SHA256.HashData(first), Day.AddDays(3));
        (range.Count, range.BrokenAt, range.Break).ShouldBe((1, Day.AddDays(2), PlatformAnchorBreak.DayGap));

        var empty = PlatformAnchorVerifier.Verify([], Day, PlatformAnchorV1.Genesis());
        (empty.IsValid, empty.Count).ShouldBe((true, 0));
        empty.LastPlatformSha256.ToArray().ShouldBe(PlatformAnchorV1.Genesis());
        Should.Throw<ArgumentNullException>(() => PlatformAnchorVerifier.Verify(null!));
        Should.Throw<ArgumentNullException>(() => PlatformAnchorVerifier.Verify([null!]));
    }

    private static (PlatformDocumentV1 Document, byte[] Bytes, List<PlatformLeafV1> Leaves) Platform()
    {
        var leaves = new[] { Tenant, Other, Third }.Select(static tenant => PlatformLeafV1.Of(tenant, AnchorOf(tenant, Day))).ToList();
        var document = PlatformDocumentV1.Create(Day, PlatformAnchorV1.Genesis(), leaves, At, "Jornada.Worker/1.4.2");
        return (document, document.Canonicalize(), leaves);
    }

    private static byte[] AnchorOf(Guid tenant, DateOnly day) =>
        AnchorDocumentV1.Create(tenant, day, AnchorV1.Genesis(tenant), [], new AnchorAuditHeadV1(0, AuditV1.Genesis(tenant)), At, "Jornada.Worker/1").Canonicalize();

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
