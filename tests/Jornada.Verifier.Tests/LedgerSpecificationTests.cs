using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>The edges of <c>jornada-ledger/v1</c> that the vectors do not reach: values built in memory, the envelope, the instants and the hashes.</summary>
public sealed class LedgerSpecificationTests
{
    private static readonly Guid Tenant = Guid.Parse("0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11");
    private static readonly Guid Employer = Guid.Parse("0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70");
    private static readonly Guid Employee = Guid.Parse("0193c1d0-3b4c-7d5e-9f60-718293a4b5c6");
    private static readonly Guid Source = Guid.Parse("0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f");

    [Fact]
    public void A_number_built_in_memory_must_be_of_an_integer_type_even_when_it_is_whole()
    {
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonObject { ["d"] = 300.0 })).Error.ShouldBe(CanonicalJsonError.NotAnInteger);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonObject { ["d"] = 300f })).Error.ShouldBe(CanonicalJsonError.NotAnInteger);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonArray(300m))).Error.ShouldBe(CanonicalJsonError.NotAnInteger);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonObject { ["ns"] = Jcs.MaxSafeInteger + 1 }))
            .Error.ShouldBe(CanonicalJsonError.UnsafeInteger);

        Encoding.UTF8.GetString(Jcs.Canonicalize(new JsonObject { ["b"] = 300, ["a"] = 7L, ["c"] = (short)-2, ["n"] = null }))
            .ShouldBe("""{"a":7,"b":300,"c":-2,"n":null}""");
        Encoding.UTF8.GetString(Jcs.Canonicalize(JsonNode.Parse("""{"d":300}"""))).ShouldBe("""{"d":300}""");
        Encoding.UTF8.GetString(Jcs.Canonicalize((JsonNode?)null)).ShouldBe("null");
    }

    [Fact]
    public void The_order_in_which_the_members_were_written_never_changes_the_bytes()
    {
        var one = new JsonObject { ["seq"] = 1, ["body"] = new JsonObject { ["z"] = "1", ["a"] = new JsonArray(1, 2) }, ["Type"] = "x" };
        var other = new JsonObject { ["Type"] = "x", ["body"] = new JsonObject { ["a"] = new JsonArray(1, 2), ["z"] = "1" }, ["seq"] = 1 };

        Jcs.Canonicalize(one).ShouldBe(Jcs.Canonicalize(other));
        Jcs.IsCanonical(Encoding.UTF8.GetBytes("""{"seq":1, "Type":"x"}""")).ShouldBeFalse();
        Jcs.IsCanonical(Encoding.UTF8.GetBytes("not json")).ShouldBeFalse();
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new byte[] { 0x22, 0xC3, 0x28, 0x22 })).Error.ShouldBe(CanonicalJsonError.InvalidJson);
    }

    [Fact]
    public void An_entry_is_built_with_lowercase_ids_and_its_instant_in_utc_with_milliseconds_and_read_back_from_its_bytes()
    {
        var recordedAt = new DateTimeOffset(2027, 1, 15, 9, 2, 11, 482, TimeSpan.FromHours(-6)).AddTicks(9_999);
        var bytes = LedgerEntryV1.Canonicalize(
            Tenant, Employer, Employee, 42, LedgerEntryTypes.PunchStatusChanged, Source, recordedAt, new JsonObject { ["to"] = "Valid" });

        Encoding.UTF8.GetString(bytes).ShouldBe(string.Concat(
            """{"body":{"to":"Valid"},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6",""",
            """ "employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":42,""".TrimStart(),
            """ "source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11",""".TrimStart(),
            """ "type":"PunchStatusChanged","v":1}""".TrimStart()));
        LedgerEntryV1.Parse(bytes).ShouldBe(new LedgerEntryV1(
            Tenant, Employer, Employee, 42, LedgerEntryTypes.PunchStatusChanged, Source, "2027-01-15T15:02:11.482Z"));
        LedgerV1.TruncateToMilliseconds(recordedAt).ShouldBe(new DateTimeOffset(2027, 1, 15, 15, 2, 11, 482, TimeSpan.Zero));
        LedgerV1.FormatInstant(LedgerV1.TruncateToMilliseconds(recordedAt)).ShouldBe(LedgerV1.FormatInstant(recordedAt));

        Should.Throw<ArgumentOutOfRangeException>(() => LedgerEntryV1.Canonicalize(Tenant, Employer, Employee, 0, "X", Source, recordedAt, []));
        Should.Throw<ArgumentException>(() => LedgerEntryV1.Canonicalize(Tenant, Employer, Employee, 1, "Punch-Recorded", Source, recordedAt, []));
        Should.Throw<ArgumentException>(() => LedgerEntryV1.Canonicalize(Tenant, Employer, Employee, 1, "PunchRecorded\n", Source, recordedAt, []));
        Should.Throw<CanonicalJsonException>(() => LedgerEntryV1.Canonicalize(
            Tenant, Employer, Employee, 1, "X", Source, recordedAt, new JsonObject { ["distanceM"] = 0.5 }));
        LedgerEntryTypes.V1.Count.ShouldBe(11);
        LedgerEntryTypes.V1.ShouldBeUnique();
    }

    [Theory]
    [InlineData("""[1]""")]
    [InlineData("""{"v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","extra":1,"recordedAt":"2027-01-15T15:02:11.482Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":2}""")]
    [InlineData("""{"body":{},"employee":"0193C1D0-3B4C-7D5E-9F60-718293A4B5C6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":0,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-02-30T15:02:11.482Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    [InlineData("""{"body":[],"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":"1","source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X\n","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11\n","type":"X","v":1}""")]
    [InlineData("""{"body":{},"employee":"0193c1d0-3b4c-7d5e-9f60-718293a4b5c6","employer":"0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70","recordedAt":"2027-01-15T15:02:11.482Z\n","seq":1,"source":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","type":"X","v":1}""")]
    public void Bytes_that_are_not_an_entry_of_version_1_are_refused(string json) =>
        Should.Throw<LedgerFormatException>(() => LedgerEntryV1.Parse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void A_value_built_in_memory_is_a_node_or_an_admitted_primitive_and_never_a_dotnet_object_the_serializer_would_rewrite()
    {
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonArray(JsonValue.Create((Half)300)))).Error.ShouldBe(CanonicalJsonError.NotAnInteger);
        Should.Throw<ArgumentException>(() => Jcs.Canonicalize(new JsonObject { ["d"] = JsonValue.Create(WholeDoubles) }));
        Should.Throw<ArgumentException>(() => Jcs.Canonicalize(new JsonObject { ["note"] = JsonValue.Create(new Note("a\ud800")) }));
        Should.Throw<ArgumentException>(() => Jcs.Canonicalize(new JsonObject { ["map"] = JsonValue.Create(new Dictionary<string, string> { ["a"] = "b" }) }));
        Should.Throw<ArgumentException>(() => Jcs.Canonicalize(new JsonObject { ["id"] = JsonValue.Create(Tenant) }));
        Should.Throw<ArgumentException>(() => LedgerEntryV1.Canonicalize(
            Tenant, Employer, Employee, 1, "X", Source, DateTimeOffset.UnixEpoch, new JsonObject { ["note"] = JsonValue.Create(new Note("a")) }));

        // What is admitted: nodes, strings, chars, booleans, every integer type and values read from a JsonElement.
        var element = JsonDocument.Parse("12").RootElement.Clone();
        Encoding.UTF8.GetString(Jcs.Canonicalize(new JsonObject
        {
            ["b"] = true, ["c"] = 'c', ["i8"] = (sbyte)-8, ["u8"] = (byte)8, ["i16"] = (short)-16, ["u16"] = (ushort)16, ["i32"] = -32, ["u32"] = 32u,
            ["i64"] = -64L, ["u64"] = 64UL, ["s"] = "s", ["e"] = JsonNode.Parse("""{"z":[1,"x"]}"""), ["p"] = JsonValue.Create(element), ["n"] = null,
        })).ShouldBe("""{"b":true,"c":"c","e":{"z":[1,"x"]},"i16":-16,"i32":-32,"i64":-64,"i8":-8,"n":null,"p":12,"s":"s","u16":16,"u32":32,"u64":64,"u8":8}""");
    }

    private static readonly double[] WholeDoubles = [300.0];

    private sealed record Note(string Text);

    [Fact]
    public void A_string_built_in_memory_with_a_lone_surrogate_is_refused_and_never_sealed_as_another_text()
    {
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonObject { ["s"] = "a\ud800" })).Error.ShouldBe(CanonicalJsonError.LoneSurrogate);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonArray("\udc00b"))).Error.ShouldBe(CanonicalJsonError.LoneSurrogate);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(new JsonArray(JsonValue.Create('\ud800')))).Error.ShouldBe(CanonicalJsonError.LoneSurrogate);
        Should.Throw<CanonicalJsonException>(() => LedgerEntryV1.Canonicalize(
            Tenant, Employer, Employee, 1, "X", Source, DateTimeOffset.UnixEpoch, new JsonObject { ["x"] = "a\ud800" })).Error.ShouldBe(CanonicalJsonError.LoneSurrogate);

        // A pair is one character, written as UTF-8 like any other.
        Encoding.UTF8.GetString(Jcs.Canonicalize(new JsonObject { ["s"] = "a\ud83d\ude00" })).ShouldBe("{\"s\":\"a\ud83d\ude00\"}");
    }

    [Fact]
    public void A_value_is_nested_at_most_64_levels_whether_it_is_read_or_built_in_memory()
    {
        Jcs.MaxDepth.ShouldBe(64);
        Jcs.Canonicalize(Encoding.UTF8.GetBytes(new string('[', 64) + new string(']', 64))).Length.ShouldBe(128);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(Encoding.UTF8.GetBytes(new string('[', 65) + new string(']', 65))))
            .Error.ShouldBe(CanonicalJsonError.InvalidJson);

        Jcs.Canonicalize(Nested(64)).Length.ShouldBe(128);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(Nested(65))).Error.ShouldBe(CanonicalJsonError.InvalidJson);
        Should.Throw<CanonicalJsonException>(() => Jcs.Canonicalize(Nested(1_000))).Error.ShouldBe(CanonicalJsonError.InvalidJson);

        static JsonArray Nested(int levels)
        {
            var outer = new JsonArray();
            for (var level = 1; level < levels; level++)
            {
                outer = [outer];
            }

            return outer;
        }
    }

    [Fact]
    public void The_genesis_names_the_specification_the_tenant_and_the_employee_and_each_hash_takes_the_previous_one()
    {
        var genesis = LedgerV1.Genesis(Tenant, Employee);
        genesis.ShouldBe(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
            "jornada-ledger/v1|genesis|0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11|0193c1d0-3b4c-7d5e-9f60-718293a4b5c6")));
        LedgerV1.Genesis(Employee, Tenant).ShouldNotBe(genesis);

        var bytes = Encoding.UTF8.GetBytes("{}");
        LedgerV1.EntryHash(genesis, bytes).ShouldBe(System.Security.Cryptography.SHA256.HashData([.. genesis, .. bytes]));
        Should.Throw<ArgumentException>(() => LedgerV1.EntryHash(new byte[31], bytes));
    }

    [Fact]
    public void The_fingerprint_is_the_first_40_bits_in_crockford_base32()
    {
        LedgerV1.Fingerprint(new byte[32]).ShouldBe("00000000");
        LedgerV1.Fingerprint([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00]).ShouldBe("ZZZZZZZZ");
        LedgerV1.Fingerprint([0x08, 0x42, 0x10, 0x84, 0x21]).ShouldBe("11111111");
        Should.Throw<ArgumentException>(() => LedgerV1.Fingerprint(new byte[4]));
    }

    [Fact]
    public void An_empty_chain_holds_at_its_genesis_and_a_chain_never_starts_before_1()
    {
        var genesis = LedgerV1.Genesis(Tenant, Employee);
        var empty = ChainVerifier.Verify(Tenant, Employee, [], new ChainHeadDeclaration(0, genesis));
        empty.IsValid.ShouldBeTrue();
        empty.Count.ShouldBe(0);
        empty.LastEntryHash.ToArray().ShouldBe(genesis);

        ChainVerifier.Verify(Tenant, Employee, [], new ChainHeadDeclaration(1, genesis)).Break.ShouldBe(ChainBreak.SeqGap);
        Should.Throw<ArgumentOutOfRangeException>(() => ChainVerifier.Verify(Tenant, Employee, [], 0, genesis));
    }

    [Fact]
    public void The_library_depends_on_nothing_of_the_platform()
    {
        var references = typeof(Jcs).Assembly.GetReferencedAssemblies().Select(static name => name.Name!).ToList();

        references.ShouldNotBeEmpty();
        references.ShouldAllBe(static name => name == "System" || name == "netstandard" || name.StartsWith("System.", StringComparison.Ordinal));
    }
}
