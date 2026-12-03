using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-044 and SEC-045 for the audit log: the C# implementation of <c>jornada-audit/v1</c> gives exactly the bytes, hashes and breaks of the golden
/// vectors of <c>vectors/audit-v1</c>, computed with the reference verifier in Python (<c>python/jornada_ledger_ref.py</c>), which CI runs over them as
/// well. The bytes of each entry are also rebuilt from its columns with <see cref="AuditEntryV1.Canonicalize"/>, as the platform rebuilds them from a
/// row of <c>compl.AuditEntry</c>.
/// </summary>
public sealed class AuditGoldenVectorTests
{
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "audit-v1");

    [Fact]
    public void TST_044_SEC_045_each_entry_of_the_audit_log_has_the_bytes_and_hashes_of_the_vectors_from_its_columns_and_the_chain_holds_up_to_its_head()
    {
        var chain = Load("chain.json");
        chain["spec"]!.GetValue<string>().ShouldBe(AuditV1.Specification);
        var tenant = Guid.Parse(chain["tenant"]!.GetValue<string>());
        var previous = AuditV1.Genesis(tenant);
        Convert.ToHexStringLower(previous).ShouldBe(chain["genesis"]!.GetValue<string>());

        var stored = new List<StoredLedgerEntry>();
        foreach (var vector in chain["entries"]!.AsArray())
        {
            var entry = vector!["entry"]!.AsObject();
            var seq = vector["seq"]!.GetValue<long>();

            // The same bytes from the envelope written by hand and from the columns of the row, through the builder the platform uses.
            var canonical = Jcs.Canonicalize(entry);
            var actor = entry["actor"]!;
            var built = AuditEntryV1.Canonicalize(
                Guid.Parse(entry["tenant"]!.GetValue<string>()),
                entry["seq"]!.GetValue<long>(),
                DateTimeOffset.Parse(entry["occurredAt"]!.GetValue<string>(), CultureInfo.InvariantCulture),
                new AuditActorV1(actor["kind"]!.GetValue<string>(), OptionalId(actor["user"]), actor["role"]?.GetValue<string>(), OptionalId(actor["supportGrant"])),
                entry["action"]!.GetValue<string>(),
                entry["entity"]!["type"]!.GetValue<string>(),
                entry["entity"]!["id"]!.GetValue<string>(),
                entry["scope"]?.AsObject(),
                entry["changes"]?.AsArray(),
                entry["reason"]?.GetValue<string>(),
                entry["ipCommitment"] is { } commitment ? Convert.FromHexString(commitment.GetValue<string>()) : null);
            Encoding.UTF8.GetString(canonical).ShouldBe(vector["canonical"]!.GetValue<string>(), $"entry {seq}");
            built.ShouldBe(canonical, $"entry {seq}");

            var hash = LedgerV1.EntryHash(previous, canonical);
            Convert.ToHexStringLower(previous).ShouldBe(vector["prevHash"]!.GetValue<string>(), $"entry {seq}");
            Convert.ToHexStringLower(hash).ShouldBe(vector["entryHash"]!.GetValue<string>(), $"entry {seq}");
            var parsed = AuditEntryV1.Parse(canonical);
            parsed.Seq.ShouldBe(seq);
            parsed.Tenant.ShouldBe(tenant);

            stored.Add(new StoredLedgerEntry(seq, canonical, previous, hash));
            previous = hash;
        }

        var head = chain["head"]!;
        var verification = AuditChainVerifier.Verify(
            tenant, stored, new ChainHeadDeclaration(head["lastSeq"]!.GetValue<long>(), Convert.FromHexString(head["lastEntryHash"]!.GetValue<string>())));
        verification.IsValid.ShouldBeTrue();
        verification.Count.ShouldBe(stored.Count);
        verification.LastEntryHash.ToArray().ShouldBe(previous);

        // The assisted access is told apart in the bytes themselves (RF-ADM-017 CA2), and a personal field travels only as its digest.
        var assisted = AuditEntryV1.Parse(stored[3].CanonicalBytes);
        assisted.Actor.Kind.ShouldBe(AuditActorKinds.Support);
        assisted.Actor.SupportGrant.ShouldNotBeNull();
        Encoding.UTF8.GetString(stored[2].CanonicalBytes.Span).ShouldNotContain("@");
    }

    [Fact]
    public void TST_044_SEC_045_each_altered_audit_log_of_the_vectors_breaks_at_the_entry_and_for_the_reason_the_vectors_name()
    {
        var broken = Load("broken.json");
        broken["spec"]!.GetValue<string>().ShouldBe(AuditV1.Specification);
        var tenant = Guid.Parse(broken["tenant"]!.GetValue<string>());
        var cases = broken["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThan(40);

        foreach (var vector in cases)
        {
            var name = vector!["name"]!.GetValue<string>();
            var entries = vector["entries"]!.AsArray().Select(static entry => new StoredLedgerEntry(
                entry!["seq"]!.GetValue<long>(),
                Encoding.UTF8.GetBytes(entry["canonical"]!.GetValue<string>()),
                Convert.FromHexString(entry["prevHash"]!.GetValue<string>()),
                Convert.FromHexString(entry["entryHash"]!.GetValue<string>()))).ToList();
            var head = vector["head"] is { } declared
                ? new ChainHeadDeclaration(declared["lastSeq"]!.GetValue<long>(), Convert.FromHexString(declared["lastEntryHash"]!.GetValue<string>()))
                : null;
            var verification = vector["fromSeq"] is { } fromSeq
                ? AuditChainVerifier.Verify(tenant, entries, fromSeq.GetValue<long>(), Convert.FromHexString(vector["previousEntryHash"]!.GetValue<string>()), head)
                : AuditChainVerifier.Verify(tenant, entries, head);

            var expected = vector["expected"]!;
            verification.IsValid.ShouldBe(expected["valid"]!.GetValue<bool>(), name);
            verification.Count.ShouldBe(expected["count"]!.GetValue<long>(), name);
            verification.BrokenAtSeq.ShouldBe(expected["brokenAtSeq"]?.GetValue<long>(), name);
            verification.Break?.ToString().ShouldBe(expected["break"]?.GetValue<string>(), name);
        }
    }

    private static Guid? OptionalId(JsonNode? node) => node is null ? null : Guid.Parse(node.GetValue<string>());

    private static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, file)))!.AsObject();
}
