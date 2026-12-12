using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>The edges of <c>jornada-audit/v1</c> that the vectors do not reach: the builder, the genesis and the separation from <c>jornada-ledger/v1</c>.</summary>
public sealed class AuditSpecificationTests
{
    private static readonly Guid Tenant = Guid.Parse("0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11");
    private static readonly Guid Employee = Guid.Parse("0193c1d0-3b4c-7d5e-9f60-718293a4b5c6");
    private static readonly Guid User = Guid.Parse("0193b0a2-3d4e-7f50-9a6b-7c8d9e0f1a23");
    private static readonly Guid Grant = Guid.Parse("0193e7a0-5b6c-7d8e-9f01-a2b3c4d5e6f7");
    private static readonly AuditActorV1 Hr = new(AuditActorKinds.User, User, "HrGeneralist", null);
    private static readonly DateTimeOffset At = new(2027, 1, 15, 8, 3, 41, 902, TimeSpan.FromHours(-6));

    [Fact]
    public void An_entry_is_built_from_its_columns_with_lowercase_ids_its_instant_in_utc_with_milliseconds_and_read_back_from_its_bytes()
    {
        var bytes = AuditEntryV1.Canonicalize(
            Tenant,
            7,
            At,
            new AuditActorV1(AuditActorKinds.Support, User, "PlatformSupport", Grant),
            "SensitiveDataAccessed",
            "PunchSelfie",
            "Punch.offline_window_hours",
            new JsonObject { ["fields"] = new JsonArray("selfie") },
            null,
            "Revisión solicitada",
            new byte[32]);

        Encoding.UTF8.GetString(bytes).ShouldBe(
            """{"action":"SensitiveDataAccessed","actor":{"kind":"Support","role":"PlatformSupport","supportGrant":"0193e7a0-5b6c-7d8e-9f01-a2b3c4d5e6f7","user":"0193b0a2-3d4e-7f50-9a6b-7c8d9e0f1a23"},"changes":null,"entity":{"id":"Punch.offline_window_hours","type":"PunchSelfie"},"ipCommitment":"0000000000000000000000000000000000000000000000000000000000000000","occurredAt":"2027-01-15T14:03:41.902Z","reason":"Revisión solicitada","scope":{"fields":["selfie"]},"seq":7,"tenant":"0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11","v":1}""");
        AuditEntryV1.Parse(bytes).ShouldBe(new AuditEntryV1(
            Tenant,
            7,
            "2027-01-15T14:03:41.902Z",
            new AuditActorV1(AuditActorKinds.Support, User, "PlatformSupport", Grant),
            "SensitiveDataAccessed",
            "PunchSelfie",
            "Punch.offline_window_hours",
            "Revisión solicitada",
            new string('0', 64)));

        var system = AuditEntryV1.Parse(AuditEntryV1.Canonicalize(
            Tenant, 1, At, new AuditActorV1(AuditActorKinds.System, null, null, null), "PolicyChanged", "TenantPolicy", "x", null, [], null, null));
        system.Actor.ShouldBe(new AuditActorV1("System", null, null, null));
        system.Reason.ShouldBeNull();
        system.IpCommitment.ShouldBeNull();
        AuditActorKinds.All.ShouldBe(["User", "System", "Kiosk", "Support"]);
    }

    [Fact]
    public void The_builder_refuses_what_a_column_of_the_audit_log_could_not_hold_or_the_reader_would_refuse()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Build(seq: 0));

        // The row keeps the instant in datetime2(3), which rounds: a part below the millisecond would seal an instant the row does not rebuild (.9029999
        // sealed as .902, kept as .903). The writer truncates first.
        Should.Throw<ArgumentException>(() => Build(occurredAt: At.AddTicks(9_999))).ParamName.ShouldBe("occurredAt");
        Should.Throw<ArgumentException>(() => Build(occurredAt: At.AddTicks(1)));
        Build(occurredAt: LedgerV1.TruncateToMilliseconds(At.AddTicks(9_999))).ShouldBe(Build(), "truncated first, the instant is the one of the row");

        Should.Throw<ArgumentException>(() => Build(actor: Hr with { Kind = "Usuario-1" }));
        Should.Throw<ArgumentException>(() => Build(actor: Hr with { Kind = new string('U', 17) }));
        Should.Throw<ArgumentException>(() => Build(actor: Hr with { Role = "Hr Generalist" }));
        Should.Throw<ArgumentException>(() => Build(action: "GeofenceChanged\n"));
        Should.Throw<ArgumentException>(() => Build(action: new string('A', 65)));
        Should.Throw<ArgumentException>(() => Build(entityType: "Geo-fence"));
        Should.Throw<ArgumentException>(() => Build(entityId: string.Empty));
        Should.Throw<ArgumentException>(() => Build(entityId: "with space"));
        Should.Throw<ArgumentException>(() => Build(entityId: "geocerca-ñ"));
        Should.Throw<ArgumentException>(() => Build(entityId: new string('x', 65)));
        Should.Throw<ArgumentException>(() => Build(ipCommitment: new byte[31]));

        // What the canonical form refuses, in the scope, the changes or the reason, never reaches the chain as another text.
        Should.Throw<CanonicalJsonException>(() => Build(changes: [new JsonObject { ["field"] = "radiusM", ["after"] = 200.5 }]))
            .Error.ShouldBe(CanonicalJsonError.NotAnInteger);
        Should.Throw<CanonicalJsonException>(() => Build(reason: "a\ud800")).Error.ShouldBe(CanonicalJsonError.LoneSurrogate);
        Should.Throw<ArgumentException>(() => Build(scope: new JsonObject { ["id"] = JsonValue.Create(Tenant) }));

        // The longest names and entity id the columns admit are accepted.
        Build(actor: Hr with { Kind = new string('K', 16), Role = new string('R', 32) }, action: new string('A', 64), entityType: new string('T', 64), entityId: new string('~', 64))
            .ShouldNotBeEmpty();
    }

    [Fact]
    public void The_genesis_names_the_specification_and_only_the_tenant_and_is_never_the_one_of_a_chain_of_a_worker()
    {
        var genesis = AuditV1.Genesis(Tenant);
        genesis.ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes("jornada-audit/v1|genesis|0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11")));
        AuditV1.Genesis(Employee).ShouldNotBe(genesis);
        LedgerV1.Genesis(Tenant, Employee).ShouldNotBe(genesis);
        AuditV1.Specification.ShouldNotBe(LedgerV1.Specification);
    }

    [Fact]
    public void An_entry_of_one_specification_is_never_an_entry_of_the_other()
    {
        var audit = Build();
        var ledger = LedgerEntryV1.Canonicalize(Tenant, Tenant, Employee, 1, LedgerEntryTypes.PunchRecorded, Employee, At, []);

        Should.Throw<LedgerFormatException>(() => LedgerEntryV1.Parse(audit));
        Should.Throw<AuditFormatException>(() => AuditEntryV1.Parse(ledger));
        Should.Throw<AuditFormatException>(() => AuditEntryV1.Parse(Encoding.UTF8.GetBytes("not json")));

        // Hashed from the genesis of the tenant, the entry of a worker breaks the audit log, and the entry of the audit log breaks the chain of a worker.
        var genesis = AuditV1.Genesis(Tenant);
        AuditChainVerifier.Verify(Tenant, [new StoredLedgerEntry(1, ledger, genesis, LedgerV1.EntryHash(genesis, ledger))]).Break
            .ShouldBe(ChainBreak.MalformedEntry);
        var workerGenesis = LedgerV1.Genesis(Tenant, Employee);
        ChainVerifier.Verify(Tenant, Employee, [new StoredLedgerEntry(1, audit, workerGenesis, LedgerV1.EntryHash(workerGenesis, audit))]).Break
            .ShouldBe(ChainBreak.MalformedEntry);
    }

    [Fact]
    public void An_empty_audit_log_holds_at_its_genesis_and_a_log_never_starts_before_1()
    {
        var genesis = AuditV1.Genesis(Tenant);
        var empty = AuditChainVerifier.Verify(Tenant, [], new ChainHeadDeclaration(0, genesis));
        empty.IsValid.ShouldBeTrue();
        empty.Count.ShouldBe(0);
        empty.LastEntryHash.ToArray().ShouldBe(genesis);

        AuditChainVerifier.Verify(Tenant, [], new ChainHeadDeclaration(1, genesis)).Break.ShouldBe(ChainBreak.SeqGap);
        Should.Throw<ArgumentOutOfRangeException>(() => AuditChainVerifier.Verify(Tenant, [], 0, genesis));
    }

    private static byte[] Build(
        long seq = 1,
        AuditActorV1? actor = null,
        string action = "GeofenceChanged",
        string entityType = "Geofence",
        string entityId = "0193a0b1-c2d3-7e4f-8a5b-6c7d8e9f0a1b",
        JsonObject? scope = null,
        JsonArray? changes = null,
        string? reason = null,
        byte[]? ipCommitment = null,
        DateTimeOffset? occurredAt = null) =>
        AuditEntryV1.Canonicalize(Tenant, seq, occurredAt ?? At, actor ?? Hr, action, entityType, entityId, scope, changes, reason, ipCommitment);
}
