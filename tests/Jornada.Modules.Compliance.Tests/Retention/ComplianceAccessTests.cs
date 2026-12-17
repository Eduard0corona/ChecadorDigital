using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>compl</c> (BLK-F1-033 part 33i-1e-1; 08 §4.10): each record by the key of its row and with
/// exactly its fields, as stored; never who acted, decided or ran a measure, the titular or the tenant that the package names, or the version of the row;
/// and what someone else wrote about an act of the titular withheld, with a field that says so. What each handler selects in SQL Server is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Compliance.cs</c>.
/// </summary>
public sealed class ComplianceAccessTests
{
    private static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e5"));
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000d5"));
    private static readonly UserId Other = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f5"));
    private static readonly Guid Row = Guid.Parse("0199c000-0000-7000-8000-0000000000a5");
    private static readonly Guid Request = Guid.Parse("0199c000-0000-7000-8000-0000000000b5");
    private static readonly DateTime Recorded = new(2027, 3, 2, 15, 30, 0, 125, DateTimeKind.Utc);
    private static readonly byte[] Content = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];
    private static readonly byte[] Commitment = [.. Enumerable.Repeat((byte)0xab, 32)];

    [Fact]
    public void PRV_018_an_act_before_the_agreement_goes_by_its_id_with_its_evidence_and_what_HR_left_on_it_is_withheld()
    {
        var device = Guid.CreateVersion7();
        var own = ComplianceAccess.Record(Acceptance("App", device, reference: null));

        own.Id.ShouldBe(Row.ToString("D"));
        Names(own).ShouldBe(
        [
            "action", "actorKind", "agreementVersionId", "channel", "contentSha256", "deviceId", "evidenceAttachmentId", "externalReferenceWithheld",
            "ipCommitment", "ipCommitmentWithheld", "ledgerSeq", "reauthAt", "recordedAt",
        ]);
        own.Fields.Count.ShouldBe(typeof(AgreementAcceptance).GetProperties().Length - 6 + 2, "every column but the id, the tenant, the titular, the reference and the actors, and two marks");
        (Text(own, "channel"), Text(own, "deviceId"), Text(own, "contentSha256"), Text(own, "ipCommitment"))
            .ShouldBe(("App", device.ToString("D"), Convert.ToHexStringLower(Content), Convert.ToHexStringLower(Commitment)), "the commitment of her own address");
        (Flag(own, "ipCommitmentWithheld"), Flag(own, "externalReferenceWithheld"), Number(own, "ledgerSeq"), Text(own, "recordedAt"), Text(own, "actorKind"))
            .ShouldBe((false, false, 41L, "2027-03-02T15:30:00.125Z", "User"));
        NeverTheTitularTheTenantNorTheActor(own);

        // Registered by HR on paper: the commitment is of the address of the person of HR, and the reference is their free text.
        var paper = ComplianceAccess.Record(Acceptance("Paper", null, reference: "Firmado ante Bruno Díaz, archivo 7"));
        (Text(paper, "ipCommitment"), Flag(paper, "ipCommitmentWithheld"), Flag(paper, "externalReferenceWithheld")).ShouldBe((null, true, true));
        Values(paper).ShouldNotContain(static value => value.Contains("Bruno", StringComparison.Ordinal) || value == Convert.ToHexStringLower(Commitment));
        NeverTheTitularTheTenantNorTheActor(paper);
    }

    [Fact]
    public void PRV_018_the_standing_goes_by_its_employer_and_a_consent_by_its_id_never_with_who_recorded_them()
    {
        var (employer, version) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var standing = ComplianceAccess.Record(new EmployeeAgreementProjection
        {
            TenantId = Tenant,
            EmployeeId = Worker,
            EmployerId = employer,
            Status = "PendingReacceptance",
            AcceptedVersionId = version,
            PendingVersionId = Request,
            UpdatedAtUtc = Recorded,
        });
        standing.Id.ShouldBe(employer.ToString("D"));
        Names(standing).ShouldBe(["acceptedVersionId", "employerId", "pendingVersionId", "status", "updatedAt"]);
        standing.Fields.Count.ShouldBe(typeof(EmployeeAgreementProjection).GetProperties().Length - 2);
        NeverTheTitularTheTenantNorTheActor(standing);

        var consent = ComplianceAccess.Record(new ConsentEvent
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            Purpose = "Location",
            Action = "Granted",
            PrivacyNoticeVersionId = version,
            ContentSha256 = Content,
            LedgerSeq = 42,
            RecordedAtUtc = Recorded,
            ActorUserId = Other,
            ActorKind = "User",
            OnBehalfOfUserId = Other,
        });
        Names(consent).ShouldBe(["action", "actorKind", "contentSha256", "deviceId", "ledgerSeq", "privacyNoticeVersionId", "purpose", "recordedAt"]);
        consent.Fields.Count.ShouldBe(typeof(ConsentEvent).GetProperties().Length - 5);
        (Text(consent, "purpose"), Text(consent, "action"), Text(consent, "privacyNoticeVersionId"), Text(consent, "deviceId"))
            .ShouldBe(("Location", "Granted", version.ToString("D"), null));
        NeverTheTitularTheTenantNorTheActor(consent);
    }

    [Fact]
    public void PRV_018_a_DPA_goes_with_the_name_and_role_the_titular_signed_with_never_with_their_user()
    {
        var dpa = ComplianceAccess.Record(new DpaAcceptance
        {
            Id = Row,
            TenantId = Tenant,
            DpaVersion = "2026-12",
            ContentSha256 = Content,
            AcceptedByUserId = Other,
            SignatoryName = "Ana Pérez",
            SignatoryRole = "Dirección general",
            RecordedAtUtc = Recorded,
            ActorUserId = Other,
            ActorKind = "User",
        });

        Names(dpa).ShouldBe(["actorKind", "contentSha256", "dpaVersion", "recordedAt", "signatoryName", "signatoryRole"]);
        dpa.Fields.Count.ShouldBe(typeof(DpaAcceptance).GetProperties().Length - 5);
        (Text(dpa, "dpaVersion"), Text(dpa, "signatoryName"), Text(dpa, "signatoryRole")).ShouldBe(("2026-12", "Ana Pérez", "Dirección general"));
        NeverTheTitularTheTenantNorTheActor(dpa);
    }

    [Fact]
    public void PRV_018_an_ARCO_request_goes_by_its_id_with_its_terms_and_its_note_only_when_the_titular_filed_it_in_the_portal()
    {
        var export = Guid.CreateVersion7();
        var portal = ComplianceAccess.Record(ArcoRequest("SubjectPortal", "Web", "Quiero ver mis registros"));

        portal.Id.ShouldBe(Request.ToString("D"));
        Names(portal).ShouldBe(
        [
            "answeredAt", "channel", "closedAt", "controller", "createdAt", "effectDueDate", "extendedAt", "extensionReasonWithheld", "folio", "folioNumber",
            "forwardDueDate", "forwardedAt", "intake", "kind", "outcomeCode", "preventiveAlertDate", "receivedAt", "receivedDate", "rejectionReasonCode",
            "requestNote", "requestNoteWithheld", "requesterIsSubject", "responseDueDate", "responseExportJobId", "status", "updatedAt",
        ]);
        portal.Fields.Count.ShouldBe(typeof(ArcoRequestRecord).GetProperties().Length - 7 + 2, "every column but the id, the tenant, the titular, the reason, the authors and the version, and two marks");
        (Text(portal, "folio"), Number(portal, "folioNumber"), Text(portal, "receivedDate"), Text(portal, "responseDueDate"), Text(portal, "extendedAt"))
            .ShouldBe(("A-0007", 7L, "2027-03-01", "2027-03-29", "2027-03-22T17:00:00.000Z"));
        (Text(portal, "requestNote"), Flag(portal, "requestNoteWithheld"), Flag(portal, "extensionReasonWithheld"))
            .ShouldBe(("Quiero ver mis registros", false, true), "her own words; the reason of the extension is the responsible's");
        Values(portal).ShouldNotContain("Revisión con Bruno Díaz");
        NeverTheTitularTheTenantNorTheActor(portal);

        // Received by HR (a mail, transcribed): the note is not hers as written, so it is withheld; nothing else changes.
        var mail = ComplianceAccess.Record(ArcoRequest("HumanResources", "Email", "Llamó Bruno Díaz para pedirlo", export));
        (Text(mail, "requestNote"), Flag(mail, "requestNoteWithheld"), Text(mail, "responseExportJobId")).ShouldBe((null, true, export.ToString("D")));
        Values(mail).ShouldNotContain(static value => value.Contains("Bruno", StringComparison.Ordinal));
    }

    [Fact]
    public void PRV_018_the_acts_the_resolution_and_the_runs_of_a_request_go_without_who_acted_decided_or_ran_them()
    {
        var act = ComplianceAccess.Record(new ArcoRequestEventRecord
        {
            Id = Row,
            TenantId = Tenant,
            ArcoRequestId = Request,
            Act = "Extend",
            FromStatus = "InProgress",
            ToStatus = "Extended",
            ActedAs = "EmployerResponsible",
            RecordedAtUtc = Recorded,
            ActorUserId = Other,
            ActorKind = "Support",
            OnBehalfOfUserId = Other,
        });
        Names(act).ShouldBe(["act", "actedAs", "actorKind", "arcoRequestId", "fromStatus", "recordedAt", "toStatus"]);
        act.Fields.Count.ShouldBe(typeof(ArcoRequestEventRecord).GetProperties().Length - 4);
        NeverTheTitularTheTenantNorTheActor(act);

        const string decisions = """[{"admissibility":"Admissible","category":"Location","grounds":[],"measure":"Suppress"}]""";
        var canonical = $$"""{"controller":"Employer","decidedAt":"2027-04-12T18:00:00.000Z","decidedBy":"{{Other.Value:D}}","decisions":{{decisions}},"folio":"A-0007","requestId":"{{Request:D}}","right":"Cancellation","v":1}""";
        var resolution = ComplianceAccess.Record(Resolution(canonical));
        resolution.Id.ShouldBe(Request.ToString("D"), "one per request, by its request");
        Names(resolution).ShouldBe(["canonicalVersion", "decidedAt", "decidedByWithheld", "decisions", "outcomeCode", "resolutionSha256"]);
        (Text(resolution, "decisions"), Flag(resolution, "decidedByWithheld"), Text(resolution, "resolutionSha256"))
            .ShouldBe((decisions, true, Convert.ToHexStringLower(Content)), "the decisions as stored; who decided is the responsible's (Audit)");
        NeverTheTitularTheTenantNorTheActor(resolution);
        foreach (var unreadable in new[] { "{}", "no es JSON", """{"decisions":{}}""" })
        {
            Should.Throw<InvalidOperationException>(() => ComplianceAccess.Record(Resolution(unreadable)), unreadable).Message.ShouldContain("nothing is delivered");
        }

        var run = ComplianceAccess.Record(new ArcoCommandRun
        {
            Id = Row,
            TenantId = Tenant,
            ArcoRequestId = Request,
            ResolutionSha256 = Content,
            Measure = "Suppress",
            DataCategory = "Location",
            IsDryRun = true,
            OperatorUserId = Other,
            StartedAtUtc = Recorded,
            CompletedAtUtc = Recorded.AddSeconds(5),
            ItemCount = 12,
            HeldCount = 3,
            OutputSha256 = Commitment,
        });
        Names(run).ShouldBe(["arcoRequestId", "completedAt", "dataCategory", "heldCount", "isDryRun", "itemCount", "measure", "outputSha256", "resolutionSha256", "startedAt"]);
        run.Fields.Count.ShouldBe(typeof(ArcoCommandRun).GetProperties().Length - 3);
        (Flag(run, "isDryRun"), Number(run, "itemCount"), Number(run, "heldCount"), Text(run, "outputSha256"))
            .ShouldBe((true, 12L, 3L, Convert.ToHexStringLower(Commitment)), "the evidence of the run (08 §4.10 step 5)");
        NeverTheTitularTheTenantNorTheActor(run);
    }

    private static AgreementAcceptance Acceptance(string channel, Guid? device, string? reference) => new()
    {
        Id = Row,
        TenantId = Tenant,
        EmployeeId = Worker,
        AgreementVersionId = Request,
        Action = "Accepted",
        Channel = channel,
        ContentSha256 = Content,
        DeviceId = device,
        IpCommitment = Commitment,
        ExternalReference = reference,
        LedgerSeq = 41,
        RecordedAtUtc = Recorded,
        ActorUserId = Other,
        ActorKind = "User",
    };

    private static ArcoRequestRecord ArcoRequest(string intake, string channel, string note, Guid? export = null) => new()
    {
        Id = Request,
        TenantId = Tenant,
        FolioNumber = 7,
        Folio = "A-0007",
        Kind = "Access",
        Controller = "Employer",
        Intake = intake,
        Channel = channel,
        SubjectEmployeeId = Worker,
        RequesterIsSubject = true,
        ReceivedAtUtc = Recorded,
        ReceivedDate = new DateOnly(2027, 3, 1),
        Status = "Extended",
        PreventiveAlertDate = new DateOnly(2027, 3, 22),
        ResponseDueDate = new DateOnly(2027, 3, 29),
        ExtendedAtUtc = new DateTime(2027, 3, 22, 17, 0, 0, DateTimeKind.Utc),
        ExtensionReason = "Revisión con Bruno Díaz",
        RequestNoteText = note,
        ResponseExportJobId = export,
        CreatedAtUtc = Recorded,
        CreatedByUserId = Other,
        UpdatedAtUtc = Recorded,
        UpdatedByUserId = Other,
        RowVersion = [1, 2, 3],
    };

    private static ArcoResolutionRecord Resolution(string canonical) => new()
    {
        TenantId = Tenant,
        ArcoRequestId = Request,
        CanonicalVersion = 1,
        DecidedByUserId = Other,
        DecidedAtUtc = Recorded,
        OutcomeCode = "Granted",
        CanonicalJson = canonical,
        ResolutionSha256 = Content,
    };

    private static void NeverTheTitularTheTenantNorTheActor(PersonalDataRecord record)
    {
        Values(record).ShouldNotContain(Worker.Value.ToString("D"), "the package names the titular once");
        Values(record).ShouldNotContain(Tenant.Value.ToString("D"), "the package names the tenant once");
        Values(record).ShouldNotContain(static value => value.Contains(Other.Value.ToString("D"), StringComparison.Ordinal), "who acted is Audit (§2)");
    }

    private static List<string> Names(PersonalDataRecord record) => [.. record.Fields.Keys.Order(StringComparer.Ordinal)];

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    private static long? Number(PersonalDataRecord record, string field) => (long?)record.Fields[field].Written;

    private static bool? Flag(PersonalDataRecord record, string field) => (bool?)record.Fields[field].Written;

    private static List<string> Values(PersonalDataRecord record) =>
        [.. record.Fields.Values.Select(static value => Convert.ToString(value.Written, CultureInfo.InvariantCulture) ?? string.Empty)];
}
