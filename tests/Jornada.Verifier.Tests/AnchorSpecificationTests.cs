using System.Data.SqlTypes;
using System.Security.Cryptography;
using System.Text;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>The edges of <c>jornada-anchor/v1</c> that the vectors do not reach: the genesis, the order of the ids, the builders and the tree itself.</summary>
public sealed class AnchorSpecificationTests
{
    private static readonly Guid Tenant = Guid.Parse("0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11");
    private static readonly Guid Employee = Guid.Parse("0193c1d0-3b4c-7d5e-9f60-718293a4b5c6");
    private static readonly Guid Employer = Guid.Parse("0193c1c5-0000-7000-8000-000000000001");
    private static readonly byte[] Hash = Enumerable.Range(0, 32).Select(static value => (byte)value).ToArray();
    private static readonly AnchorAuditHeadV1 Audit = new(0, AuditV1.Genesis(Tenant));
    private static readonly DateOnly Day = new(2027, 1, 15);
    private static readonly DateTimeOffset At = new(2027, 1, 15, 18, 10, 42, 137, TimeSpan.FromHours(-6));

    [Fact]
    public void The_genesis_of_a_tenant_is_the_hash_of_its_text_and_differs_from_the_genesis_of_its_audit_log_and_of_any_other_tenant()
    {
        AnchorV1.Genesis(Tenant).ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes("jornada-anchor/v1|genesis|0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11")));
        AnchorV1.Genesis(Tenant).ShouldNotBe(AuditV1.Genesis(Tenant));
        AnchorV1.Genesis(Tenant).ShouldNotBe(AnchorV1.Genesis(Employee));
    }

    [Fact]
    public void Ids_are_sorted_by_their_text_and_not_as_sql_server_sorts_a_uniqueidentifier()
    {
        var zeros = Guid.Parse("0193c1c5-0000-7000-8000-ffffffffffff");
        var letters = Guid.Parse("0193c1c5-aaaa-7000-8000-000000000001");
        AnchorV1.CompareIds(zeros, letters).ShouldBeLessThan(0);
        AnchorV1.CompareIds(letters, letters).ShouldBe(0);

        // SQL Server compares the last group first: an ORDER BY on the column would give the other order, and another tree.
        new SqlGuid(letters).CompareTo(new SqlGuid(zeros)).ShouldBeLessThan(0);
        AnchorV1.OrderLeaves([new AnchorLeafV1(letters, 1, Hash), new AnchorLeafV1(zeros, 1, Hash)]).Select(static leaf => leaf.Employee).ShouldBe([zeros, letters]);
    }

    [Fact]
    public void A_leaf_is_the_canonical_form_of_employee_entry_hash_and_seq_and_its_hash_carries_the_leaf_prefix()
    {
        var leaf = new AnchorLeafV1(Employee, 42, Hash);
        Encoding.UTF8.GetString(leaf.CanonicalBytes()).ShouldBe(
            """{"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","entryHash":"000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f","seq":42}""");
        leaf.Hash().ShouldBe(SHA256.HashData([0x00, .. leaf.CanonicalBytes()]));
        var read = AnchorLeafV1.Parse(leaf.CanonicalBytes());
        (read.Employee, read.Seq).ShouldBe((Employee, 42L));
        read.EntryHash.ToArray().ShouldBe(Hash);

        Should.Throw<ArgumentOutOfRangeException>(() => new AnchorLeafV1(Employee, 0, Hash).CanonicalBytes());
        Should.Throw<ArgumentOutOfRangeException>(() => new AnchorLeafV1(Employee, Jcs.MaxSafeInteger + 1, Hash).CanonicalBytes());
        Should.Throw<ArgumentException>(() => new AnchorLeafV1(Employee, 1, Hash.AsMemory(0, 31)).CanonicalBytes());
        Should.Throw<AnchorFormatException>(() => AnchorLeafV1.Parse(Bytes("""{"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","entryHash":"000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f","seq":0}""")));
        Should.Throw<AnchorFormatException>(() => AnchorLeafV1.Parse(Bytes("""{"employee":"0193C1D0-3B4C-7D5E-9F60-718293A4B5C6","entryHash":"000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f","seq":1}""")));
        Should.Throw<AnchorFormatException>(() => AnchorLeafV1.Parse(Bytes("""{"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","entryHash":"000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f","extra":1,"seq":1}""")));
        Should.Throw<AnchorFormatException>(() => AnchorLeafV1.Parse(Bytes("not json")));
    }

    [Fact]
    public void An_employer_has_one_leaf_per_employee_and_is_in_the_document_only_with_leaves()
    {
        Should.Throw<ArgumentException>(() => AnchorV1.Employer(Employer, [new AnchorLeafV1(Employee, 1, Hash), new AnchorLeafV1(Employee, 2, Hash)]));
        Should.Throw<ArgumentException>(() => AnchorV1.Employer(Employer, []));
        Should.Throw<ArgumentException>(() => AnchorV1.LeavesFile([new AnchorLeafV1(Employee, 1, Hash), new AnchorLeafV1(Employee, 2, Hash)]));
        Should.Throw<ArgumentOutOfRangeException>(() => new AnchorEmployerV1(Employer, 0, Hash).CanonicalBytes());

        var single = AnchorV1.Employer(Employer, [new AnchorLeafV1(Employee, 1, Hash)]);
        single.LeafCount.ShouldBe(1);
        single.Root.ToArray().ShouldBe(new AnchorLeafV1(Employee, 1, Hash).Hash());
        Encoding.UTF8.GetString(single.CanonicalBytes()).ShouldStartWith("""{"employer":"0193c1c5-0000-7000-8000-000000000001","leafCount":1,"root":""");
    }

    [Fact]
    public void A_leaves_file_is_read_only_when_each_line_is_a_canonical_leaf_ended_by_a_line_feed_and_sorted_by_employee()
    {
        var other = Guid.Parse("0193c1d0-0000-7000-8000-000000000001");
        var file = AnchorV1.LeavesFile([new AnchorLeafV1(Employee, 3, Hash), new AnchorLeafV1(other, 9, Hash)]);
        AnchorV1.ParseLeavesFile(file).Select(static leaf => leaf.Employee).ShouldBe([other, Employee]);
        AnchorV1.ParseLeavesFile(ReadOnlyMemory<byte>.Empty).ShouldBeEmpty();

        Should.Throw<AnchorFormatException>(() => AnchorV1.ParseLeavesFile(file.AsMemory(0, file.Length - 1)));
        var lines = Encoding.UTF8.GetString(file).Split('\n');
        Should.Throw<AnchorFormatException>(() => AnchorV1.ParseLeavesFile(Bytes(lines[1] + "\n" + lines[0] + "\n")));
        Should.Throw<AnchorFormatException>(() => AnchorV1.ParseLeavesFile(Bytes(lines[0] + "\n" + lines[0] + "\n")));
        Should.Throw<AnchorFormatException>(() => AnchorV1.ParseLeavesFile(Bytes(lines[0].Replace(",", ", ", StringComparison.Ordinal) + "\n")));
        Should.Throw<AnchorFormatException>(() => AnchorV1.ParseLeavesFile(Bytes(lines[0] + "\r\n")));
    }

    [Fact]
    public void The_audit_head_of_a_tenant_without_audit_entries_is_seq_0_with_the_genesis_of_its_audit_log()
    {
        Encoding.UTF8.GetString(Audit.CanonicalBytes()).ShouldBe($$"""{"entryHash":"{{Convert.ToHexStringLower(AuditV1.Genesis(Tenant))}}","seq":0}""");
        Should.Throw<ArgumentOutOfRangeException>(() => new AnchorAuditHeadV1(-1, Hash).CanonicalBytes());
        Should.Throw<ArgumentException>(() => new AnchorAuditHeadV1(1, Hash.AsMemory(0, 16)).CanonicalBytes());

        // The tenant tree always has the audit head as its last leaf.
        var element = AnchorV1.Employer(Employer, [new AnchorLeafV1(Employee, 1, Hash)]);
        AnchorV1.TenantLeafHashes([element], Audit).Select(static hash => Convert.ToHexStringLower(hash))
            .ShouldBe([Convert.ToHexStringLower(MerkleTree.LeafHash(element.CanonicalBytes())), Convert.ToHexStringLower(MerkleTree.LeafHash(Audit.CanonicalBytes()))]);
    }

    [Fact]
    public void A_document_sorts_its_employers_writes_its_instant_in_utc_with_milliseconds_and_refuses_what_its_reader_would_refuse()
    {
        var letters = AnchorV1.Employer(Guid.Parse("0193c1c5-aaaa-7000-8000-000000000001"), [new AnchorLeafV1(Employee, 1, Hash)]);
        var zeros = AnchorV1.Employer(Employer, [new AnchorLeafV1(Employee, 2, Hash)]);
        var document = AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), [letters, zeros], Audit, At, "Jornada.Worker/1.4.2");
        document.Employers.ShouldBe([zeros, letters]);
        document.GeneratedAt.ShouldBe("2027-01-16T00:10:42.137Z");
        document.TenantRoot.ToArray().ShouldBe(AnchorV1.TenantRoot([zeros, letters], Audit));
        var text = Encoding.UTF8.GetString(document.Canonicalize());
        text.ShouldStartWith("""{"audit":{"entryHash":""");
        text.ShouldContain(""","basis":"UTC","date":"2027-01-15","employers":[{"employer":"0193c1c5-0000-7000-8000-000000000001",""");
        text.ShouldEndWith(""","generatedAt":"2027-01-16T00:10:42.137Z","generator":"Jornada.Worker/1.4.2","prevAnchorSha256":"""
            + "\"" + Convert.ToHexStringLower(AnchorV1.Genesis(Tenant)) + "\",\"tenant\":\"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11\",\"tenantRoot\":\""
            + Convert.ToHexStringLower(document.TenantRoot.Span) + "\",\"v\":1}");
        AnchorDocumentV1.Sha256(document.Canonicalize()).ShouldBe(SHA256.HashData(document.Canonicalize()));

        Should.Throw<ArgumentException>(() => AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), [zeros, zeros], Audit, At, "Jornada.Worker/1"));
        Should.Throw<ArgumentException>(() => AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), [], Audit, At, "Jornada Worker"));
        Should.Throw<ArgumentException>(() => AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), [], Audit, At, new string('J', AnchorV1.MaxGeneratorLength + 1)));
        Should.Throw<ArgumentException>(() => AnchorDocumentV1.Create(Tenant, Day, Hash.AsMemory(0, 31), [], Audit, At, "Jornada.Worker/1"));
        AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), [], Audit, At, new string('J', AnchorV1.MaxGeneratorLength)).Generator.Length.ShouldBe(48);

        // Built by hand, a document out of its form does not give bytes that its reader would refuse.
        Should.Throw<ArgumentException>(() => (document with { Employers = [letters, zeros] }).Canonicalize());
        Should.Throw<ArgumentException>(() => (document with { GeneratedAt = "2027-01-16T00:10:42Z" }).Canonicalize());
        Should.Throw<ArgumentException>(() => (document with { TenantRoot = Hash.AsMemory(0, 8) }).Canonicalize());
        Should.Throw<ArgumentException>(() => (document with { Generator = "" }).Canonicalize());
    }

    [Fact]
    public void A_node_needs_two_hashes_and_a_leaf_can_never_pass_for_a_node_thanks_to_the_prefixes()
    {
        var left = MerkleTree.LeafHash(Bytes("a"));
        var right = MerkleTree.LeafHash(Bytes("b"));
        MerkleTree.NodeHash(left, right).ShouldBe(SHA256.HashData([0x01, .. left, .. right]));
        Should.Throw<ArgumentException>(() => MerkleTree.NodeHash(left, right.AsSpan(0, 31)));
        Should.Throw<ArgumentException>(() => MerkleTree.Root([left, right[..31]]));

        // The data of a node presented as a leaf gives another hash, so no tree of one leaf has the root of a tree of two.
        MerkleTree.Root([MerkleTree.LeafHash([.. left, .. right])]).ShouldNotBe(MerkleTree.Root([left, right]));
        MerkleTree.Root([left]).ShouldBe(left);
    }

    [Fact]
    public void An_audit_path_exists_only_for_a_leaf_of_the_tree_and_a_malformed_proof_is_false_never_an_exception()
    {
        var hashes = Enumerable.Range(0, 5).Select(static value => MerkleTree.LeafHash([(byte)value])).ToList();
        var root = MerkleTree.Root(hashes);
        Should.Throw<ArgumentOutOfRangeException>(() => MerkleTree.AuditPath(-1, hashes));
        Should.Throw<ArgumentOutOfRangeException>(() => MerkleTree.AuditPath(5, hashes));
        Should.Throw<ArgumentOutOfRangeException>(() => MerkleTree.AuditPath(0, []));

        var path = MerkleTree.AuditPath(4, hashes);
        MerkleTree.VerifyInclusion(hashes[4], 4, 5, path, root).ShouldBeTrue();
        MerkleTree.VerifyInclusion(hashes[4], 4, 0, path, root).ShouldBeFalse();
        MerkleTree.VerifyInclusion(hashes[4], -1, 5, path, root).ShouldBeFalse();
        MerkleTree.VerifyInclusion(hashes[4].AsSpan(0, 31), 4, 5, path, root).ShouldBeFalse();
        MerkleTree.VerifyInclusion(hashes[4], 4, 5, path, root.AsSpan(0, 31)).ShouldBeFalse();
        MerkleTree.VerifyInclusion(hashes[4], 4, 5, [path[0], null!], root).ShouldBeFalse();
        MerkleTree.VerifyInclusion(hashes[0], 0, 1, [], hashes[0]).ShouldBeTrue();
        MerkleTree.VerifyInclusion(hashes[0], 0, 1, [hashes[1]], hashes[0]).ShouldBeFalse();
    }

    [Fact]
    public void The_verifier_takes_a_range_after_a_trusted_day_and_breaks_at_the_first_day_missing_up_to_the_last_day_required()
    {
        var first = AnchorDocumentV1.Create(Tenant, Day, AnchorV1.Genesis(Tenant), [], Audit, At, "Jornada.Worker/1");
        var firstBytes = first.Canonicalize();
        var second = AnchorDocumentV1.Create(Tenant, Day.AddDays(1), AnchorDocumentV1.Sha256(firstBytes), [], Audit, At.AddDays(1), "Jornada.Worker/1");
        var secondBytes = second.Canonicalize();

        var whole = AnchorVerifier.Verify(Tenant, [new StoredAnchor(firstBytes), new StoredAnchor(secondBytes)], Day.AddDays(1));
        whole.IsValid.ShouldBeTrue();
        whole.LastAnchorSha256.ToArray().ShouldBe(AnchorDocumentV1.Sha256(secondBytes));

        var range = AnchorVerifier.Verify(Tenant, [new StoredAnchor(secondBytes)], Day.AddDays(1), AnchorDocumentV1.Sha256(firstBytes), Day.AddDays(3));
        (range.Count, range.BrokenAt, range.Break).ShouldBe((1, Day.AddDays(2), AnchorBreak.DayGap));

        var empty = AnchorVerifier.Verify(Tenant, [], Day, AnchorV1.Genesis(Tenant));
        (empty.IsValid, empty.Count).ShouldBe((true, 0));
        empty.LastAnchorSha256.ToArray().ShouldBe(AnchorV1.Genesis(Tenant));
        Should.Throw<ArgumentNullException>(() => AnchorVerifier.Verify(Tenant, null!));
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
