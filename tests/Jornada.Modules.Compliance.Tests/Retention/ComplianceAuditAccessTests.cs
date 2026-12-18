using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of the audit log, its network, the legal holds and the purge log (BLK-F1-033 part 33i-1e-2a; 08 §4.10: "la parte
/// que identifica al titular"): each record by the key of its row and with exactly its fields; who acted only when it was the titular, what an entry was
/// about only when it is about them, and of a hold neither its case, its reason nor who placed or released it, each withheld with a field that says so.
/// What each handler selects in SQL Server is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Audit.cs</c>.
/// </summary>
public sealed class ComplianceAuditAccessTests
{
    private const string Changes = """[{"field":"Email","changed":true,"digest":"9f1c"}]""";

    private static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001e5"));
    private static readonly EmployeeId Bruno = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002e5"));
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001d5"));
    private static readonly Guid Titular = Guid.Parse("0199c000-0000-7000-8000-0000000001c5");
    private static readonly UserId Other = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000001f5"));
    private static readonly Guid Grant = Guid.Parse("0199c000-0000-7000-8000-0000000001b5");
    private static readonly Guid Row = Guid.Parse("0199c000-0000-7000-8000-0000000001a5");
    private static readonly DateTime Occurred = new(2027, 3, 2, 15, 30, 0, 125, DateTimeKind.Utc);
    private static readonly byte[] Commitment = [.. Enumerable.Repeat((byte)0xab, 32)];
    private static readonly byte[] Previous = [.. Enumerable.Repeat((byte)0xc1, 32)];
    private static readonly byte[] Hash = [.. Enumerable.Repeat((byte)0xd2, 32)];
    private static readonly byte[] Salt = [.. Enumerable.Repeat((byte)0xe3, 32)];

    private static readonly string[] EntryFields =
    [
        "aboutTitular", "action", "actorKind", "actorRole", "actorUserId", "actorWithheld", "changes", "contentWithheld", "entityType", "ipCommitment",
        "occurredAt", "reason", "scope", "seq", "supportGrantId", "titularActed",
    ];

    [Fact]
    public void PRV_018_an_entry_where_the_titular_changed_their_own_data_goes_whole_but_the_chain_and_the_entity_which_is_them()
    {
        var own = ComplianceAccess.Record(Entry("User", Titular, "Employee", Worker.Value.ToString("D")), titularActed: true, aboutTitular: true);

        own.Id.ShouldBe("4242");
        Names(own).ShouldBe(EntryFields);
        own.Fields.Count.ShouldBe(typeof(AuditEntry).GetProperties().Length - 5 + 4, "every column but the id, the tenant, the entity and the two hashes, and four marks");
        (Number(own, "seq"), Text(own, "occurredAt"), Text(own, "actorKind"), Text(own, "action"), Text(own, "entityType"))
            .ShouldBe((77L, "2027-03-02T15:30:00.125Z", "User", "EmployeeContactChanged", "Employee"));
        (Text(own, "actorUserId"), Text(own, "actorRole"), Text(own, "supportGrantId"), Text(own, "ipCommitment"))
            .ShouldBe((Titular.ToString("D"), "Employee", null, Convert.ToHexStringLower(Commitment)), "who acted is her");
        (Text(own, "scope"), Text(own, "changes"), Text(own, "reason")).ShouldBe(("""{"period":"2027-03"}""", Changes, "CorrectionOfData"));
        (Flag(own, "titularActed"), Flag(own, "aboutTitular"), Flag(own, "actorWithheld"), Flag(own, "contentWithheld")).ShouldBe((true, true, false, false));
        NeverTheChainTheTenantNorTheWorker(own);
    }

    [Fact]
    public void PRV_018_an_entry_where_someone_else_acted_on_the_titular_goes_without_who_acted()
    {
        var byHumanResources = ComplianceAccess.Record(Entry("User", Other.Value, "Employee", Worker.Value.ToString("D")), titularActed: false, aboutTitular: true);

        Names(byHumanResources).ShouldBe(EntryFields);
        (Text(byHumanResources, "actorUserId"), Text(byHumanResources, "actorRole"), Text(byHumanResources, "supportGrantId"), Text(byHumanResources, "ipCommitment"))
            .ShouldBe((null, null, null, null));
        (Flag(byHumanResources, "actorWithheld"), Flag(byHumanResources, "contentWithheld"), Text(byHumanResources, "changes")).ShouldBe((true, false, Changes));
        Values(byHumanResources).ShouldNotContain(static value => value.Contains(Other.Value.ToString("D"), StringComparison.Ordinal), "the user of the person of HR");
        Values(byHumanResources).ShouldNotContain(Convert.ToHexStringLower(Commitment), "the commitment of the address of the person of HR");
        NeverTheChainTheTenantNorTheWorker(byHumanResources);

        // Support, under its grant: the grant names who supported, so it goes with the actor.
        var bySupport = ComplianceAccess.Record(Entry("Support", Other.Value, "Employee", Worker.Value.ToString("D"), Grant), titularActed: false, aboutTitular: true);
        (Text(bySupport, "actorKind"), Text(bySupport, "supportGrantId"), Flag(bySupport, "actorWithheld")).ShouldBe(("Support", null, true));
        Values(bySupport).ShouldNotContain(Grant.ToString("D"));

        // The system: nobody to withhold.
        var bySystem = ComplianceAccess.Record(
            Entry("System", null, "Employee", Worker.Value.ToString("D"), role: null, commitment: null), titularActed: false, aboutTitular: true);
        (Text(bySystem, "actorKind"), Flag(bySystem, "actorWithheld")).ShouldBe(("System", false));
    }

    [Fact]
    public void PRV_018_an_entry_where_the_titular_acted_on_someone_else_goes_without_what_it_was_about()
    {
        var onBruno = ComplianceAccess.Record(Entry("User", Titular, "Employee", Bruno.Value.ToString("D")), titularActed: true, aboutTitular: false);

        Names(onBruno).ShouldBe(EntryFields);
        (Text(onBruno, "actorUserId"), Text(onBruno, "entityType"), Text(onBruno, "action")).ShouldBe((Titular.ToString("D"), "Employee", "EmployeeContactChanged"));
        (Text(onBruno, "scope"), Text(onBruno, "changes"), Text(onBruno, "reason")).ShouldBe((null, null, null));
        (Flag(onBruno, "contentWithheld"), Flag(onBruno, "actorWithheld")).ShouldBe((true, false));
        Values(onBruno).ShouldNotContain(static value => value.Contains(Bruno.Value.ToString("D"), StringComparison.Ordinal), "the worker she acted on");
        Values(onBruno).ShouldNotContain(Changes, "what she changed of him");
        NeverTheChainTheTenantNorTheWorker(onBruno);
    }

    [Fact]
    public void PRV_018_the_network_of_an_entry_goes_by_the_entry_with_the_canonical_IP_and_never_its_salt()
    {
        var v4 = ComplianceAccess.Record(Network([0xcb, 0x00, 0x71, 0x07], "Mozilla/5.0"));

        v4.Id.ShouldBe("4242", "the id of its entry");
        Names(v4).ShouldBe(["ipAddress", "retainUntil", "userAgent"]);
        v4.Fields.Count.ShouldBe(typeof(AuditEntryNetwork).GetProperties().Length - 3, "every column but the tenant, the entry and the salt");
        (Text(v4, "ipAddress"), Text(v4, "userAgent"), Text(v4, "retainUntil")).ShouldBe(("203.0.113.7", "Mozilla/5.0", "2028-03-02T15:30:00.125Z"));
        Values(v4).ShouldNotContain(Convert.ToHexStringLower(Salt), "the salt keeps the commitment; it is no datum of hers");

        byte[] mapped = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xff, 0xff, 0xcb, 0x00, 0x71, 0x07];
        Text(ComplianceAccess.Record(Network(mapped, null)), "ipAddress").ShouldBe("203.0.113.7", "an IPv4 mapped in IPv6 is its IPv4 (ADR-004)");
        byte[] v6 = [0x20, 0x01, 0x0d, 0xb8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x01];
        var six = ComplianceAccess.Record(Network(v6, null));
        (Text(six, "ipAddress"), Text(six, "userAgent")).ShouldBe(("2001:db8::1", null));
    }

    [Fact]
    public void PRV_018_a_legal_hold_goes_with_what_and_when_it_freezes_never_its_case_its_reason_or_who_placed_or_released_it()
    {
        var active = ComplianceAccess.Record(Hold(released: false), ["TimeRecord", "Location"]);

        active.Id.ShouldBe(Row.ToString("D"));
        Names(active).ShouldBe(
        [
            "caseReferenceWithheld", "categories", "createdAt", "periodFrom", "periodTo", "placedAt", "placedByWithheld", "reasonWithheld", "releaseReasonWithheld",
            "releasedAt", "releasedByWithheld", "scopeType", "status", "updatedAt",
        ]);
        active.Fields.Count.ShouldBe(
            typeof(LegalHoldRecord).GetProperties().Length - 11 + 6,
            "every column but the id, the tenant, the titular, the case, the reasons, the four users and the version; the categories and five marks");
        (Text(active, "scopeType"), Text(active, "periodFrom"), Text(active, "periodTo"), Text(active, "categories"), Text(active, "status"))
            .ShouldBe(("Employee", "2027-01-01", "2027-12-31", """["Location","TimeRecord"]""", "Active"));
        (Flag(active, "caseReferenceWithheld"), Flag(active, "reasonWithheld"), Flag(active, "placedByWithheld"), Flag(active, "releasedByWithheld"),
            Flag(active, "releaseReasonWithheld"), Text(active, "releasedAt")).ShouldBe((true, true, true, false, false, null));
        NeverTheHoldOfHumanResources(active);

        var released = ComplianceAccess.Record(Hold(released: true), ["TimeRecord"]);
        (Text(released, "status"), Text(released, "releasedAt"), Flag(released, "releasedByWithheld"), Flag(released, "releaseReasonWithheld"), Text(released, "categories"))
            .ShouldBe(("Released", "2027-09-01T16:00:00.000Z", true, true, """["TimeRecord"]"""));
        NeverTheHoldOfHumanResources(released);
    }

    [Fact]
    public void PRV_018_an_entry_of_the_purge_log_goes_by_its_id_with_its_origin_and_its_digest_never_with_the_titular()
    {
        var entry = ComplianceAccess.Record(new PurgeLogEntry
        {
            Id = 4242,
            TenantId = Tenant,
            ArcoRequestId = Row,
            DataCategory = "Location",
            Store = "Sql",
            Action = "Deleted",
            SubjectRef = Worker.Value,
            ItemCount = 12,
            ItemsSha256 = Hash,
            RecordedAtUtc = Occurred,
        });

        entry.Id.ShouldBe("4242");
        Names(entry).ShouldBe(["action", "arcoRequestId", "dataCategory", "itemCount", "itemsSha256", "recordedAt", "retentionRunId", "store"]);
        entry.Fields.Count.ShouldBe(typeof(PurgeLogEntry).GetProperties().Length - 3, "every column but the id, the tenant and the titular");
        (Text(entry, "retentionRunId"), Text(entry, "arcoRequestId"), Text(entry, "action"), Number(entry, "itemCount"), Text(entry, "itemsSha256"))
            .ShouldBe((null, Row.ToString("D"), "Deleted", 12L, Convert.ToHexStringLower(Hash)), "the evidence of the purge (08 §4.10 step 5)");
        Values(entry).ShouldNotContain(Worker.Value.ToString("D"), "the package names the titular once");
        Values(entry).ShouldNotContain(Tenant.Value.ToString("D"));
    }

    private static AuditEntry Entry(
        string kind, Guid? actor, string entityType, string entityId, Guid? grant = null, string? role = "Employee", byte[]? commitment = null) => new()
        {
            Id = 4242,
            TenantId = Tenant,
            Seq = 77,
            OccurredAtUtc = Occurred,
            ActorUserId = actor,
            ActorKind = kind,
            ActorRole = kind == "System" ? null : role,
            SupportGrantId = grant,
            Action = "EmployeeContactChanged",
            EntityType = entityType,
            EntityId = entityId,
            ScopeJson = """{"period":"2027-03"}""",
            ChangesJson = Changes,
            Reason = "CorrectionOfData",
            IpCommitment = kind == "System" ? commitment : commitment ?? Commitment,
            PrevHash = Previous,
            EntryHash = Hash,
        };

    private static AuditEntryNetwork Network(byte[] address, string? userAgent) => new()
    {
        TenantId = Tenant,
        AuditEntryId = 4242,
        IpAddress = address,
        IpSalt = Salt,
        UserAgent = userAgent,
        RetainUntilUtc = Occurred.AddYears(1),
    };

    private static LegalHoldRecord Hold(bool released) => new()
    {
        Id = Row,
        TenantId = Tenant,
        ScopeType = "Employee",
        ScopeId = Worker.Value,
        PeriodFrom = new DateOnly(2027, 1, 1),
        PeriodTo = new DateOnly(2027, 12, 31),
        CaseReference = "JL-123/2027 Pérez contra Bruno Díaz",
        Reason = "Demanda laboral de Bruno Díaz",
        Status = released ? "Released" : "Active",
        PlacedByUserId = Other,
        PlacedAtUtc = Occurred,
        ReleasedByUserId = released ? Other : null,
        ReleasedAtUtc = released ? new DateTime(2027, 9, 1, 16, 0, 0, DateTimeKind.Utc) : null,
        ReleaseReason = released ? "Laudo de Bruno Díaz firme" : null,
        CreatedAtUtc = Occurred,
        CreatedByUserId = Other,
        UpdatedAtUtc = released ? Occurred.AddMonths(6) : null,
        UpdatedByUserId = released ? Other : null,
        RowVersion = [1, 2, 3],
    };

    private static void NeverTheChainTheTenantNorTheWorker(PersonalDataRecord record)
    {
        Values(record).ShouldNotContain(Convert.ToHexStringLower(Previous), "the chain keeps the log; it is no datum of hers");
        Values(record).ShouldNotContain(Convert.ToHexStringLower(Hash));
        Values(record).ShouldNotContain(Worker.Value.ToString("D"), "the package names the titular once");
        Values(record).ShouldNotContain(Tenant.Value.ToString("D"), "the package names the tenant once");
    }

    private static void NeverTheHoldOfHumanResources(PersonalDataRecord record)
    {
        Values(record).ShouldNotContain(static value => value.Contains("Bruno", StringComparison.Ordinal), "the case and the reasons are of HR");
        Values(record).ShouldNotContain(static value => value.Contains(Other.Value.ToString("D"), StringComparison.Ordinal), "who placed or released it");
        Values(record).ShouldNotContain(Worker.Value.ToString("D"), "the package names the titular once");
        Values(record).ShouldNotContain(Tenant.Value.ToString("D"));
    }

    private static List<string> Names(PersonalDataRecord record) => [.. record.Fields.Keys.Order(StringComparer.Ordinal)];

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    private static long? Number(PersonalDataRecord record, string field) => (long?)record.Fields[field].Written;

    private static bool? Flag(PersonalDataRecord record, string field) => (bool?)record.Fields[field].Written;

    private static List<string> Values(PersonalDataRecord record) =>
        [.. record.Fields.Values.Select(static value => Convert.ToString(value.Written, CultureInfo.InvariantCulture) ?? string.Empty)];
}
