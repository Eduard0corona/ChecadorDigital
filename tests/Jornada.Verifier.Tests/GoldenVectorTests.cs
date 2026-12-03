using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// TST-044: the C# implementation gives exactly the bytes, hashes, fingerprints and breaks of the golden vectors of <c>vectors/v1</c>, which the
/// reference verifier in Python (<c>python/jornada_ledger_ref.py</c>, standard library only) checks in CI as well. The vectors were computed with the
/// Python one: two implementations that share no code agree on every byte.
/// </summary>
public sealed class GoldenVectorTests
{
    private static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "vectors", "v1");

    [Fact]
    public void TST_044_the_canonical_form_of_each_valid_text_is_the_one_of_the_vectors_and_each_invalid_text_is_refused_for_its_reason()
    {
        var jcs = Load("jcs.json");

        foreach (var vector in jcs["valid"]!.AsArray())
        {
            var canonical = Jcs.Canonicalize(Utf8(vector!["input"]!.GetValue<string>()));
            Encoding.UTF8.GetString(canonical).ShouldBe(vector["canonical"]!.GetValue<string>(), vector["name"]!.GetValue<string>());
            Jcs.IsCanonical(canonical).ShouldBeTrue();
        }

        foreach (var vector in jcs["invalid"]!.AsArray())
        {
            var name = vector!["name"]!.GetValue<string>();
            var input = vector["inputHex"] is { } hex ? Convert.FromHexString(hex.GetValue<string>()) : Utf8(vector["input"]!.GetValue<string>());
            var refused = Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(input), name);
            refused.Error.ToString().ShouldBe(vector["error"]!.GetValue<string>(), name);
        }
    }

    [Fact]
    public void TST_044_each_entry_of_the_chain_has_the_bytes_hashes_and_fingerprint_of_the_vectors_and_the_chain_holds_up_to_its_head()
    {
        var chain = Load("chain.json");
        var tenant = Guid.Parse(chain["tenant"]!.GetValue<string>());
        var employee = Guid.Parse(chain["employee"]!.GetValue<string>());
        var previous = LedgerV1.Genesis(tenant, employee);
        Convert.ToHexStringLower(previous).ShouldBe(chain["genesis"]!.GetValue<string>());

        var stored = new List<StoredLedgerEntry>();
        foreach (var vector in chain["entries"]!.AsArray())
        {
            var entry = vector!["entry"]!.AsObject();
            var seq = vector["seq"]!.GetValue<long>();

            // The same bytes from the envelope written by hand and from the builder the platform uses.
            var canonical = Jcs.Canonicalize(entry);
            var built = LedgerEntryV1.Canonicalize(
                Guid.Parse(entry["tenant"]!.GetValue<string>()),
                Guid.Parse(entry["employer"]!.GetValue<string>()),
                Guid.Parse(entry["employee"]!.GetValue<string>()),
                entry["seq"]!.GetValue<long>(),
                entry["type"]!.GetValue<string>(),
                Guid.Parse(entry["source"]!.GetValue<string>()),
                DateTimeOffset.Parse(entry["recordedAt"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture),
                entry["body"]!.AsObject());
            Encoding.UTF8.GetString(canonical).ShouldBe(vector["canonical"]!.GetValue<string>(), $"entry {seq}");
            built.ShouldBe(canonical, $"entry {seq}");

            var hash = LedgerV1.EntryHash(previous, canonical);
            Convert.ToHexStringLower(previous).ShouldBe(vector["prevHash"]!.GetValue<string>(), $"entry {seq}");
            Convert.ToHexStringLower(hash).ShouldBe(vector["entryHash"]!.GetValue<string>(), $"entry {seq}");
            LedgerV1.Fingerprint(hash).ShouldBe(vector["fingerprint"]!.GetValue<string>(), $"entry {seq}");
            LedgerEntryV1.Parse(canonical).Seq.ShouldBe(seq);

            stored.Add(new StoredLedgerEntry(seq, canonical, previous, hash));
            previous = hash;
        }

        var head = chain["head"]!;
        var verification = ChainVerifier.Verify(
            tenant,
            employee,
            stored,
            new ChainHeadDeclaration(head["lastSeq"]!.GetValue<long>(), Convert.FromHexString(head["lastEntryHash"]!.GetValue<string>())));
        verification.IsValid.ShouldBeTrue();
        verification.Count.ShouldBe(stored.Count);
        verification.LastEntryHash.ToArray().ShouldBe(previous);
    }

    [Fact]
    public void TST_044_SEC_006_each_altered_chain_of_the_vectors_breaks_at_the_entry_and_for_the_reason_the_vectors_name()
    {
        var broken = Load("broken.json");
        var tenant = Guid.Parse(broken["tenant"]!.GetValue<string>());
        var employee = Guid.Parse(broken["employee"]!.GetValue<string>());

        foreach (var vector in broken["cases"]!.AsArray())
        {
            var name = vector!["name"]!.GetValue<string>();
            var entries = vector["entries"]!.AsArray().Select(static entry => new StoredLedgerEntry(
                entry!["seq"]!.GetValue<long>(),
                Utf8(entry["canonical"]!.GetValue<string>()),
                Convert.FromHexString(entry["prevHash"]!.GetValue<string>()),
                Convert.FromHexString(entry["entryHash"]!.GetValue<string>()))).ToList();
            var head = vector["head"] is { } declared
                ? new ChainHeadDeclaration(declared["lastSeq"]!.GetValue<long>(), Convert.FromHexString(declared["lastEntryHash"]!.GetValue<string>()))
                : null;
            var verification = vector["fromSeq"] is { } fromSeq
                ? ChainVerifier.Verify(
                    tenant,
                    employee,
                    entries,
                    fromSeq.GetValue<long>(),
                    Convert.FromHexString(vector["previousEntryHash"]!.GetValue<string>()),
                    head)
                : ChainVerifier.Verify(tenant, employee, entries, head);

            var expected = vector["expected"]!;
            verification.IsValid.ShouldBe(expected["valid"]!.GetValue<bool>(), name);
            verification.Count.ShouldBe(expected["count"]!.GetValue<long>(), name);
            verification.BrokenAtSeq.ShouldBe(expected["brokenAtSeq"]?.GetValue<long>(), name);
            verification.Break?.ToString().ShouldBe(expected["break"]?.GetValue<string>(), name);
        }
    }

    private static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Vectors, file)))!.AsObject();

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
}
