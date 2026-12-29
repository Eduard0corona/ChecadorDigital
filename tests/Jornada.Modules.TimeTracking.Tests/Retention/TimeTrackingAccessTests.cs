using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.Modules.TimeTracking.Retention;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>time</c> (BLK-F1-033 parts 33i-1b-1 and 33i-1b-2; 08 §4.10): each record by the key of its row
/// and with exactly its fields, as stored, the time of a punch or of a correction always with the evidence of that time (RN-007), and never what is not the
/// titular's (who recorded a punch, proposed a correction or made an event, the evidence of another actor, the text another person wrote that is not
/// addressed to the titular, the detail of a risk signal, the salt of a note, the titular and the tenant that the package names, the version of a row), each
/// withheld datum with its mark. What each handler selects in SQL Server is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.TimeTracking.cs</c>.
/// </summary>
public sealed class TimeTrackingAccessTests
{
    private static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e5"));
    private static readonly Guid Row = Guid.Parse("0199c000-0000-7000-8000-0000000000a9");
    private static readonly Guid PunchId = Guid.Parse("0199c000-0000-7000-8000-0000000000aa");
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000d5"));
    private static readonly UserId Actor = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f5"));
    private static readonly UserId Delegator = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f6"));
    private static readonly DateTime Received = new(2027, 1, 15, 15, 2, 30, 125, DateTimeKind.Utc);
    private static readonly byte[] Sha = [.. Enumerable.Range(0, 32).Select(static value => (byte)(value * 7))];

    private static readonly string[] PunchFields =
    [
        "allowedIpRangeId", "appVersion", "breakType", "captureTimeZone", "capturedOffline", "channel", "clientPunchId", "clockSkewSeconds",
        "commentCommitment", "correctionId", "deviceWallClock", "employerId", "envelopeSha256", "folio", "geofenceDistanceM", "geofenceResult",
        "geofenceVersionId", "initialStatus", "ipCommitment", "isCaptureTimeZoneInferred", "justificationRequired", "ledgerSeq",
        "locationCommitment", "methodResults", "municipalityCode", "punchType", "receivedAt", "recordedAt", "referenceTimeZone", "riskWithheld", "syncDelaySeconds",
        "timeEvidenceStatus", "trustedOccurredAt", "trustedTimeSource", "verificationOutcome", "workMode", "workSiteId",
    ];

    [Fact]
    public void PRV_018_a_punch_goes_by_its_id_with_every_column_as_stored_its_time_with_its_evidence_and_never_who_recorded_it()
    {
        var (employer, site, client, range, geofence) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        const string methods = """[{"method":"WebIp","result":"Pass"},{"method":"Geofence","result":"Outside"}]""";
        var record = TimeTrackingAccess.Record(new Punch
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            EmployerId = employer,
            WorkSiteId = site,
            ClientPunchId = client,
            PunchType = "BreakStart",
            BreakType = "Meal",
            Channel = "Web",
            TrustedOccurredAtUtc = Received,
            TrustedTimeSource = "ServerReceipt",
            ReceivedAtUtc = Received,
            DeviceWallClock = new DateTimeOffset(2027, 1, 15, 9, 2, 28, 7, TimeSpan.FromHours(-6)),
            TimeEvidenceStatus = "ServerObserved",
            CaptureTimeZone = "America/Mexico_City",
            RecordedByUserId = Actor,
            AppVersion = "web-1.4.0",
            RecordedAtUtc = Received.AddMilliseconds(3),
            Folio = "J-ABCDE-FGHIJ",
            ClockSkewSeconds = -2,
            SyncDelaySeconds = 0,
            IsCaptureTimeZoneInferred = false,
            ReferenceTimeZone = "America/Merida",
            WorkMode = "OnSite",
            VerificationOutcome = "Fail",
            MethodResultsJson = methods,
            InitialStatus = "UnderReview",
            InitialRiskScore = 30,
            JustificationRequired = true,
            LedgerSeq = 12,
            EnvelopeSha256 = Sha,
            CommentCommitment = [0xab, 0x01],
            AllowedIpRangeId = range,
            IpCommitment = [0x0f],
            LocationCommitment = [0x10, 0xff],
            MunicipalityCode = "31050",
            GeofenceResult = "Outside",
            GeofenceDistanceM = 300,
            GeofenceVersionId = geofence,
        });

        record.Id.ShouldBe(Row.ToString("D"), "the id of the punch, the one that enters ItemsSha256");
        Names(record).ShouldBe(PunchFields);
        record.Fields.Count.ShouldBe(typeof(Punch).GetProperties().Length - 4, "every column but the id, the tenant, the titular and who recorded it");
        (Text(record, "employerId"), Text(record, "workSiteId"), Text(record, "allowedIpRangeId"), Text(record, "geofenceVersionId"))
            .ShouldBe((employer.ToString("D"), site.ToString("D"), range.ToString("D"), geofence.ToString("D")), "the structure by id only");
        (Text(record, "clientPunchId"), Text(record, "punchType"), Text(record, "breakType"), Text(record, "channel"), Text(record, "folio"))
            .ShouldBe((client.ToString("D"), "BreakStart", "Meal", "Web", "J-ABCDE-FGHIJ"));

        // RN-007: the time with its source and the status of its evidence, the receipt, and the clock of the device as it came, with its offset.
        (Text(record, "trustedOccurredAt"), Text(record, "trustedTimeSource"), Text(record, "timeEvidenceStatus"), Text(record, "receivedAt"))
            .ShouldBe(("2027-01-15T15:02:30.125Z", "ServerReceipt", "ServerObserved", "2027-01-15T15:02:30.125Z"));
        (Text(record, "deviceWallClock"), Number(record, "clockSkewSeconds"), Number(record, "syncDelaySeconds"), record.Fields["capturedOffline"].Written)
            .ShouldBe(("2027-01-15T09:02:28.007-06:00", -2L, 0L, (object)false));
        (Text(record, "captureTimeZone"), record.Fields["isCaptureTimeZoneInferred"].Written, Text(record, "referenceTimeZone"), Text(record, "recordedAt"))
            .ShouldBe(("America/Mexico_City", (object)false, "America/Merida", "2027-01-15T15:02:30.128Z"));

        // Its verification and initial status, its score withheld (08 §4.6: no detail of the heuristic), its place in the chain with its hashes, and what
        // the location left: never a coordinate.
        (Text(record, "verificationOutcome"), Text(record, "methodResults"), Text(record, "initialStatus"), record.Fields["riskWithheld"].Written)
            .ShouldBe(("Fail", methods, "UnderReview", (object)true));
        Values(record).ShouldNotContain("30", "the score of the punch is withheld (08 §4.6)");
        (record.Fields["justificationRequired"].Written, Number(record, "ledgerSeq"), Text(record, "envelopeSha256"))
            .ShouldBe(((object)true, 12L, Convert.ToHexStringLower(Sha)));
        (Text(record, "commentCommitment"), Text(record, "ipCommitment"), Text(record, "locationCommitment"))
            .ShouldBe(("ab01", "0f", "10ff"), "the commitments as lower-case hexadecimal");
        (Text(record, "municipalityCode"), Text(record, "geofenceResult"), Number(record, "geofenceDistanceM"), Text(record, "correctionId"))
            .ShouldBe(("31050", "Outside", 300L, null));
        Values(record).ShouldNotContain(Actor.Value.ToString("D"), "who recorded it is Audit (§2, part 33i-1e)");
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void D50_the_punch_of_a_correction_goes_with_its_time_as_an_unanchored_estimate_never_as_certified()
    {
        var correction = Guid.CreateVersion7();
        var record = TimeTrackingAccess.Record(new Punch
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            ClientPunchId = Guid.CreateVersion7(),
            PunchType = "ClockOut",
            Channel = "Correction",
            TrustedOccurredAtUtc = new DateTime(2027, 1, 15, 23, 0, 0, DateTimeKind.Utc),
            TrustedTimeSource = "Unverifiable",
            ReceivedAtUtc = Received,
            TimeEvidenceStatus = "UnanchoredEstimate",
            CaptureTimeZone = "America/Mexico_City",
            RecordedAtUtc = Received,
            CorrectionId = correction,
        });

        (Text(record, "trustedOccurredAt"), Text(record, "trustedTimeSource"), Text(record, "timeEvidenceStatus"), Text(record, "correctionId"))
            .ShouldBe(("2027-01-15T23:00:00.000Z", "Unverifiable", "UnanchoredEstimate", correction.ToString("D")), "the agreed time, with what it is");
        Names(record).ShouldBe(PunchFields, ignoreOrder: false, "every field, null where the row has none");
        record.Fields["riskWithheld"].Written.ShouldBe(false, "a punch with no score has nothing withheld");
        (Text(record, "deviceWallClock"), Number(record, "clockSkewSeconds"), Text(record, "envelopeSha256"), record.Fields["isCaptureTimeZoneInferred"].Written)
            .ShouldBe((null, null, null, null));
        record.Fields.Keys.ShouldNotContain(static name => name.Contains("certif", StringComparison.OrdinalIgnoreCase), "nothing presents the time as certified");
    }

    [Fact]
    public void PRV_018_an_attempt_goes_by_its_id_with_its_reason_and_hash_and_only_the_kind_of_its_actor()
    {
        var client = Guid.CreateVersion7();
        var record = TimeTrackingAccess.Record(new PunchAttempt
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            ClientPunchId = client,
            PunchType = "ClockIn",
            Channel = "Web",
            TrustedOccurredAtUtc = Received,
            Reason = "InactiveEmployment",
            EnvelopeSha256 = Sha,
            LedgerSeq = 4,
            RecordedAtUtc = Received,
            ActorUserId = Actor,
            ActorKind = "User",
            OnBehalfOfUserId = Delegator,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["actorKind", "channel", "clientPunchId", "envelopeSha256", "ledgerSeq", "punchType", "reason", "recordedAt", "trustedOccurredAt"]);
        record.Fields.Count.ShouldBe(typeof(PunchAttempt).GetProperties().Length - 5, "every column but the id, the tenant, the titular and the users of the act");
        (Text(record, "clientPunchId"), Text(record, "reason"), Text(record, "envelopeSha256"), Number(record, "ledgerSeq"), Text(record, "actorKind"))
            .ShouldBe((client.ToString("D"), "InactiveEmployment", Convert.ToHexStringLower(Sha), 4L, "User"));
        NeverTheActors(record);
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void D30_an_annotation_goes_by_its_id_with_its_punch_and_the_commitment_of_its_note_never_its_text()
    {
        var note = Guid.CreateVersion7();
        var record = TimeTrackingAccess.Record(new PunchAnnotation
        {
            Id = Row,
            TenantId = Tenant,
            PunchId = PunchId,
            EmployeeId = Worker,
            NoteId = note,
            Commitment = Sha,
            LedgerSeq = 7,
            RecordedAtUtc = Received,
            ActorUserId = Actor,
            ActorKind = "User",
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["actorKind", "commitment", "ledgerSeq", "noteId", "punchId", "recordedAt"]);
        record.Fields.Count.ShouldBe(typeof(PunchAnnotation).GetProperties().Length - 5);
        (Text(record, "punchId"), Text(record, "noteId"), Text(record, "commitment"), Number(record, "ledgerSeq"), Text(record, "recordedAt"))
            .ShouldBe((PunchId.ToString("D"), note.ToString("D"), Convert.ToHexStringLower(Sha), 7L, "2027-01-15T15:02:30.125Z"));
        NeverTheActors(record);
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void D18_a_change_of_status_goes_by_its_id_with_both_statuses_and_its_reason_and_says_a_person_made_it_never_who()
    {
        var (reference, note) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var record = TimeTrackingAccess.Record(new PunchStatusChange
        {
            Id = Row,
            TenantId = Tenant,
            PunchId = PunchId,
            EmployeeId = Worker,
            FromStatus = "UnderReview",
            ToStatus = "Invalidated",
            Reason = "InvalidatedByCorrection",
            ReferenceId = reference,
            NoteId = note,
            LedgerSeq = 9,
            RecordedAtUtc = Received,
            ActorUserId = Actor,
            ActorKind = "User",
            OnBehalfOfUserId = Delegator,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["actorKind", "fromStatus", "ledgerSeq", "noteId", "punchId", "reason", "recordedAt", "referenceId", "toStatus"]);
        record.Fields.Count.ShouldBe(typeof(PunchStatusChange).GetProperties().Length - 5);
        (Text(record, "punchId"), Text(record, "fromStatus"), Text(record, "toStatus"), Text(record, "reason"), Text(record, "referenceId"), Text(record, "noteId"))
            .ShouldBe((PunchId.ToString("D"), "UnderReview", "Invalidated", "InvalidatedByCorrection", reference.ToString("D"), note.ToString("D")));
        (Number(record, "ledgerSeq"), Text(record, "actorKind")).ShouldBe((9L, "User"), "a person reviewed it (08 §4.6), not who");
        NeverTheActors(record);
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void PRV_018_the_state_of_the_sequence_goes_by_the_worker_with_their_last_punch_and_the_open_workday()
    {
        var last = Guid.CreateVersion7();
        var record = TimeTrackingAccess.Record(new EmployeePunchState
        {
            TenantId = Tenant,
            EmployeeId = Worker,
            LastPunchId = last,
            LastPunchType = "ClockIn",
            LastTrustedOccurredAtUtc = Received,
            WorkState = "Working",
            OpenWorkdayExpiresAtUtc = new DateTime(2027, 1, 16, 3, 0, 0, DateTimeKind.Utc),
            UpdatedAtUtc = Received,
        });

        record.Id.ShouldBe(Worker.Value.ToString("D"), "one row per worker, by the worker, as org.Employee (part 33i-1c-1)");
        Names(record).ShouldBe(["lastPunchId", "lastPunchType", "lastTrustedOccurredAt", "openWorkdayExpiresAt", "updatedAt", "workState"]);
        record.Fields.Count.ShouldBe(typeof(EmployeePunchState).GetProperties().Length - 2, "every column but the tenant and the titular");
        (Text(record, "lastPunchId"), Text(record, "lastPunchType"), Text(record, "workState"), Text(record, "openWorkdayExpiresAt"))
            .ShouldBe((last.ToString("D"), "ClockIn", "Working", "2027-01-16T03:00:00.000Z"));
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void D18_the_status_in_force_goes_by_the_punch_invalidated_or_under_review_with_its_reason_category_and_never_the_version_of_the_row()
    {
        var correction = Guid.CreateVersion7();
        var record = TimeTrackingAccess.Record(new PunchView
        {
            PunchId = PunchId,
            TenantId = Tenant,
            EmployeeId = Worker,
            OriginalOccurredAtUtc = Received,
            EffectiveOccurredAtUtc = Received.AddMinutes(-5),
            EffectivePunchType = "ClockIn",
            WorkdayDate = new DateOnly(2027, 1, 15),
            CurrentStatus = "UnderReview",
            StatusReasonCode = "LocationUnverifiable",
            RiskScore = 30,
            MaxSeverity = "Medium",
            IsCorrected = true,
            IsDisputed = true,
            OpenCorrectionId = correction,
            HasEvidence = false,
            UpdatedAtUtc = Received,
            RowVersion = [1, 2, 3, 4, 5, 6, 7, 8],
        });

        record.Id.ShouldBe(PunchId.ToString("D"), "the punch it projects");
        Names(record).ShouldBe(
        [
            "currentStatus", "effectiveOccurredAt", "effectivePunchType", "hasEvidence", "isCorrected", "isDisputed", "openCorrectionId",
            "originalOccurredAt", "riskWithheld", "statusReasonCode", "updatedAt", "workdayDate",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(PunchView).GetProperties().Length - 5,
            "every column but the punch (its id), the tenant, the titular and the version, with one mark for the score and the severity");
        (Text(record, "originalOccurredAt"), Text(record, "effectiveOccurredAt"), Text(record, "effectivePunchType"), Text(record, "workdayDate"))
            .ShouldBe(("2027-01-15T15:02:30.125Z", "2027-01-15T14:57:30.125Z", "ClockIn", "2027-01-15"));
        (Text(record, "currentStatus"), Text(record, "statusReasonCode"), record.Fields["riskWithheld"].Written)
            .ShouldBe(("UnderReview", "LocationUnverifiable", (object)true), "the category of its reason, never the detail of the heuristic (08 §4.6)");
        Values(record).ShouldNotContain("Medium", "the greatest severity is withheld");
        Values(record).ShouldNotContain("30", "and so is the score");
        (record.Fields["isCorrected"].Written, record.Fields["isDisputed"].Written, Text(record, "openCorrectionId"), record.Fields["hasEvidence"].Written)
            .ShouldBe(((object)true, (object)true, correction.ToString("D"), (object)false));
        Values(record).ShouldNotContain("0102030405060708", "the version of the row");
        NeverTheTitularNorTheTenant(record);

        var invalidated = TimeTrackingAccess.Record(new PunchView
        {
            PunchId = PunchId,
            EmployeeId = Worker,
            OriginalOccurredAtUtc = Received,
            EffectiveOccurredAtUtc = Received,
            EffectivePunchType = "ClockIn",
            CurrentStatus = "Invalidated",
        });
        (Text(invalidated, "currentStatus"), Text(invalidated, "workdayDate"), invalidated.Fields["riskWithheld"].Written)
            .ShouldBe(("Invalidated", null, (object)true), "an invalidated punch is delivered as any other (D18)");
    }

    [Fact]
    public void D50_a_correction_goes_by_its_id_with_what_it_changes_its_proposed_time_as_an_unanchored_estimate_its_status_and_deadline_never_who_proposed_it()
    {
        var (target, note, parent) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var record = TimeTrackingAccess.Record(new PunchCorrection
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2027, 1, 15),
            Kind = "ChangeTime",
            TargetPunchId = target,
            ProposedOccurredAtUtc = new DateTime(2027, 1, 15, 23, 30, 0, DateTimeKind.Utc),
            ReasonCode = "ForgotToPunch",
            ReasonNoteId = note,
            Origin = "Hr",
            ProposedByUserId = Actor,
            ProposedAtUtc = Received,
            ParentCorrectionId = parent,
            IsExtemporaneous = true,
            ContentSha256 = Sha,
            Status = "EmployerResolved",
            StatusChangedAtUtc = Received.AddDays(6),
            ResponseDueAtUtc = Received.AddDays(5),
            AppliedAtUtc = Received.AddDays(6),
            RowVersion = [1, 2, 3, 4, 5, 6, 7, 8],
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(
        [
            "appliedAt", "batchId", "contentSha256", "createdPunchId", "isExtemporaneous", "kind", "objectionCaseId", "objectionOperationId", "origin",
            "parentCorrectionId", "proposedAt", "proposedOccurredAt", "proposedPunchType", "proposedTimeEvidenceStatus", "proposedTimeSource", "proposedWorkdayDate", "reasonCode",
            "reasonNoteId", "responseDueAt", "status", "statusChangedAt", "targetPunchId", "workdayDate",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(PunchCorrection).GetProperties().Length - 3,
            "every column but the id, the tenant, the titular, who proposed it and the version, with the evidence of the proposed time");
        (Text(record, "workdayDate"), Text(record, "kind"), Text(record, "targetPunchId"), Text(record, "proposedPunchType"))
            .ShouldBe(("2027-01-15", "ChangeTime", target.ToString("D"), null), "what it changes; the original is the punch it targets");

        // RN-007 and D50: a time a person declares is an estimate without an anchor, never certified, as the punch the correction creates records it.
        (Text(record, "proposedOccurredAt"), Text(record, "proposedTimeSource"), Text(record, "proposedTimeEvidenceStatus"))
            .ShouldBe(("2027-01-15T23:30:00.000Z", "Unverifiable", "UnanchoredEstimate"));
        record.Fields.Keys.ShouldNotContain(static name => name.Contains("certif", StringComparison.OrdinalIgnoreCase));
        (Text(record, "reasonCode"), Text(record, "reasonNoteId"), Text(record, "origin"), Text(record, "parentCorrectionId"), record.Fields["isExtemporaneous"].Written)
            .ShouldBe(("ForgotToPunch", note.ToString("D"), "Hr", parent.ToString("D"), (object)true));
        (Text(record, "contentSha256"), Text(record, "status"), Text(record, "responseDueAt"), Text(record, "appliedAt"), Text(record, "statusChangedAt"))
            .ShouldBe((Convert.ToHexStringLower(Sha), "EmployerResolved", "2027-01-20T15:02:30.125Z", "2027-01-21T15:02:30.125Z", "2027-01-21T15:02:30.125Z"));
        Values(record).ShouldNotContain(Actor.Value.ToString("D"), "who proposed it is Audit (part 33i-1e)");
        Values(record).ShouldNotContain("0102030405060708", "the version of the row");
        NeverTheTitularNorTheTenant(record);

        // A counterproposal of the titular that invalidates a punch: no time proposed, so no evidence of one.
        var invalidation = TimeTrackingAccess.Record(new PunchCorrection
        {
            Id = Row,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2027, 1, 15),
            Kind = "InvalidatePunch",
            TargetPunchId = target,
            ReasonCode = "DuplicatePunch",
            ReasonNoteId = note,
            Origin = "Employee",
            ProposedAtUtc = Received,
            ParentCorrectionId = parent,
            ContentSha256 = Sha,
            Status = "PendingApproval",
            StatusChangedAtUtc = Received,
        });
        (Text(invalidation, "proposedOccurredAt"), Text(invalidation, "proposedTimeSource"), Text(invalidation, "proposedTimeEvidenceStatus"), Text(invalidation, "appliedAt"))
            .ShouldBe((null, null, null, null));
        (Text(invalidation, "origin"), Text(invalidation, "status")).ShouldBe(("Employee", "PendingApproval"));
    }

    [Fact]
    public void RN_161_an_event_of_a_correction_goes_with_the_evidence_of_the_acceptance_of_the_titular_and_withholds_that_of_another_actor()
    {
        var (correction, device, note, evidence) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        PunchCorrectionEvent Event(string type, string role, Guid? deviceId, byte[]? ip, DateTime? reauth, Guid? noteId = null, Guid? evidenceNote = null) => new()
        {
            Id = Row,
            TenantId = Tenant,
            CorrectionId = correction,
            EmployeeId = Worker,
            EventType = type,
            FromStatus = "PendingEmployee",
            ToStatus = type,
            ActorRole = role,
            ContentSha256 = Sha,
            DeviceId = deviceId,
            IpCommitment = ip,
            ReauthAtUtc = reauth,
            NoteId = noteId,
            EvidenceNoteId = evidenceNote,
            LedgerSeq = 11,
            RecordedAtUtc = Received,
            ActorUserId = Actor,
            ActorKind = "User",
            OnBehalfOfUserId = Delegator,
        };

        // Her acceptance: the evidence of RN-161 is hers.
        var accepted = TimeTrackingAccess.Record(Event("Accepted", "AffectedEmployee", device, [0x0a, 0x0b], Received.AddMinutes(-1)));
        accepted.Id.ShouldBe(Row.ToString("D"));
        Names(accepted).ShouldBe(
        [
            "actorEvidenceWithheld", "actorKind", "actorRole", "contentSha256", "correctionId", "deviceId", "eventType", "evidenceAttachmentId",
            "evidenceNoteId", "fromStatus", "ipCommitment", "ledgerSeq", "noteId", "reauthAt", "recordedAt", "toStatus",
        ]);
        accepted.Fields.Count.ShouldBe(
            typeof(PunchCorrectionEvent).GetProperties().Length - 4, "every column but the id, the tenant, the titular and the users of the act, with one mark");
        (Text(accepted, "correctionId"), Text(accepted, "eventType"), Text(accepted, "fromStatus"), Text(accepted, "actorRole"), Text(accepted, "contentSha256"))
            .ShouldBe((correction.ToString("D"), "Accepted", "PendingEmployee", "AffectedEmployee", Convert.ToHexStringLower(Sha)));
        (Text(accepted, "deviceId"), Text(accepted, "ipCommitment"), Text(accepted, "reauthAt"), accepted.Fields["actorEvidenceWithheld"].Written)
            .ShouldBe((device.ToString("D"), "0a0b", "2027-01-15T15:01:30.125Z", (object)false));
        (Number(accepted, "ledgerSeq"), Text(accepted, "actorKind")).ShouldBe((11L, "User"));
        NeverTheActors(accepted);
        NeverTheTitularNorTheTenant(accepted);

        // The resolution of HR (RN-164): its justification and its evidence by id, the evidence of the act of HR withheld and marked.
        var resolved = TimeTrackingAccess.Record(Event("EmployerResolved", "Hr", null, [0x0c], Received.AddMinutes(-2), note, evidence));
        (Text(resolved, "deviceId"), Text(resolved, "ipCommitment"), Text(resolved, "reauthAt"), resolved.Fields["actorEvidenceWithheld"].Written)
            .ShouldBe((null, null, null, (object)true), "the address and the reauthentication of HR are not the titular's");
        (Text(resolved, "noteId"), Text(resolved, "evidenceNoteId"), Text(resolved, "actorRole")).ShouldBe((note.ToString("D"), evidence.ToString("D"), "Hr"));
        NeverTheActors(resolved);

        // A proposal carries no evidence of its act: nothing to withhold.
        var proposed = TimeTrackingAccess.Record(Event("Proposed", "Proposer", null, null, null));
        (Text(proposed, "deviceId"), proposed.Fields["actorEvidenceWithheld"].Written).ShouldBe((null, (object)false));
    }

    [Fact]
    public void D56_the_outcome_of_an_operation_of_the_port_goes_by_its_id_with_the_operation_and_what_was_decided_never_who_nor_the_hash_of_the_request()
    {
        var (operation, correction) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        PunchCorrectionOperationOutcome Outcome(string outcome, Guid? correctionId, string? code, UserId? actor, string kind) => new()
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            ObjectionOperationId = operation,
            RequestSha256 = Sha,
            Outcome = outcome,
            CorrectionId = correctionId,
            RejectionCode = code,
            DecidedAtUtc = Received,
            RecordedAtUtc = Received,
            ActorUserId = actor,
            ActorKind = kind,
            OnBehalfOfUserId = actor is null ? null : Delegator,
        };

        // ADR-IMP-014 step 6.2: the correction the port created at the call of a person.
        var created = TimeTrackingAccess.Record(Outcome("Created", correction, null, Actor, "User"));
        created.Id.ShouldBe(Row.ToString("D"));
        Names(created).ShouldBe(["actorKind", "correctionId", "decidedAt", "objectionOperationId", "outcome", "recordedAt", "rejectionCode"]);
        created.Fields.Count.ShouldBe(
            typeof(PunchCorrectionOperationOutcome).GetProperties().Length - 6,
            "every column but the id, the tenant, the titular, the users of the act and the hash of the request");
        (Text(created, "objectionOperationId"), Text(created, "outcome"), Text(created, "correctionId"), Text(created, "rejectionCode"))
            .ShouldBe((operation.ToString("D"), "Created", correction.ToString("D"), null));

        // The hash of what the port received is an internal value of the idempotency: a SHA-256 without a key links, so it is never delivered (D56).
        Values(created).ShouldNotContain(Convert.ToHexStringLower(Sha));
        Values(created).ShouldNotContain(Convert.ToHexString(Sha));
        (Text(created, "decidedAt"), Text(created, "recordedAt"), Text(created, "actorKind"))
            .ShouldBe(("2027-01-15T15:02:30.125Z", "2027-01-15T15:02:30.125Z", "User"));
        NeverTheActors(created);
        NeverTheTitularNorTheTenant(created);

        // A rejection by a reconciliation of the system: its code, no correction.
        var rejected = TimeTrackingAccess.Record(Outcome("Rejected", null, "CorrectionAlreadyOpen", null, "System"));
        (Text(rejected, "outcome"), Text(rejected, "correctionId"), Text(rejected, "rejectionCode"), Text(rejected, "actorKind"))
            .ShouldBe(("Rejected", null, "CorrectionAlreadyOpen", "System"));
    }

    // Whether the text of each kind is delivered: the titular's (D30) and what the norm addresses to them (RN-160, RN-161, RN-164, RN-187); not what a
    // reviewer or HR wrote for themselves, nor a kind no one decided.
    private static readonly (string Kind, bool Delivered)[] NoteDecisions =
    [
        ("PunchComment", true), ("PunchAnnotation", true), ("CorrectionReason", true), ("CorrectionResponse", true), ("EmployerResolution", true),
        ("ReviewComment", false), ("ResolutionEvidence", false), ("SomethingNew", false),
    ];

    public static TheoryData<string, bool> NoteKinds
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var (kind, delivered) in NoteDecisions)
            {
                data.Add(kind, delivered);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(NoteKinds))]
    public void D30_a_note_goes_with_its_text_when_it_is_the_titulars_or_addressed_to_them_and_withheld_with_its_mark_otherwise_never_its_salt(
        string kind, bool delivered)
    {
        var subject = Guid.CreateVersion7();
        var record = TimeTrackingAccess.Record(new PunchNote
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            Kind = kind,
            SubjectId = subject,
            Text = "Texto de la nota",
            Salt = [0x5a, 0x17, 0x5a, 0x17],
            Commitment = Sha,
            AuthorUserId = Actor,
            CreatedAtUtc = Received,
            RetainUntilUtc = new DateTime(2030, 1, 15, 0, 0, 0, DateTimeKind.Utc),
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["commitment", "createdAt", "kind", "retainUntil", "subjectId", "suppressedAt", "text", "textWithheld"]);
        record.Fields.Count.ShouldBe(
            typeof(PunchNote).GetProperties().Length - 4, "every column but the id, the tenant, the titular, the salt and its author, with one mark");
        (Text(record, "kind"), Text(record, "subjectId"), Text(record, "commitment"), Text(record, "createdAt"), Text(record, "retainUntil"))
            .ShouldBe((kind, subject.ToString("D"), Convert.ToHexStringLower(Sha), "2027-01-15T15:02:30.125Z", "2030-01-15T00:00:00.000Z"));
        (Text(record, "text"), record.Fields["textWithheld"].Written).ShouldBe(delivered ? ("Texto de la nota", (object)false) : (null, (object)true), kind);
        Values(record).ShouldNotContain("5a175a17", "the salt is the secret of the commitment");
        Values(record).ShouldNotContain(Actor.Value.ToString("D"), "who wrote it is Audit (part 33i-1e)");
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void D30_every_kind_of_note_is_decided_and_a_suppressed_note_has_no_text_to_deliver_or_withhold()
    {
        NoteDecisions.Select(static row => row.Kind).Where(PunchNoteKinds.All.Contains).ShouldBe(PunchNoteKinds.All, ignoreOrder: true, "each kind of 06 has its decision");
        foreach (var kind in PunchNoteKinds.All)
        {
            var suppressed = TimeTrackingAccess.Record(new PunchNote
            {
                Id = Row,
                EmployeeId = Worker,
                Kind = kind,
                SubjectId = PunchId,
                Commitment = Sha,
                CreatedAtUtc = Received,
                SuppressedAtUtc = Received.AddYears(3),
            });
            (Text(suppressed, "text"), suppressed.Fields["textWithheld"].Written, Text(suppressed, "suppressedAt"))
                .ShouldBe((null, (object)false, "2030-01-15T15:02:30.125Z"), kind);
        }
    }

    [Fact]
    public void D35_a_risk_signal_goes_with_the_category_of_its_reason_and_withholds_the_signal_its_severity_weight_and_detail_with_its_mark()
    {
        var record = TimeTrackingAccess.Record(new PunchRiskSignal
        {
            Id = Row,
            TenantId = Tenant,
            PunchId = PunchId,
            EmployeeId = Worker,
            SignalCode = "ClockSkewExceeded",
            Severity = "High",
            Weight = 60,
            DetectedBy = "Async",
            DetailJson = """{"skewSeconds":1800}""",
            LedgerSeq = 14,
            RecordedAtUtc = Received,
            ActorKind = "System",
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["actorKind", "detectedBy", "ledgerSeq", "punchId", "reasonCategory", "recordedAt", "riskWithheld"]);
        (Text(record, "punchId"), Text(record, "reasonCategory"), Text(record, "detectedBy"), Number(record, "ledgerSeq"), Text(record, "actorKind"))
            .ShouldBe((PunchId.ToString("D"), "TimeNotVerified", "Async", 14L, "System"), "that it exists on the punch and the category of its reason (08 §4.6)");
        record.Fields["riskWithheld"].Written.ShouldBe(true);
        foreach (var withheld in new[] { "ClockSkewExceeded", "High", "60", "1800", "skewSeconds" })
        {
            Values(record).ShouldNotContain(value => value.Contains(withheld, StringComparison.Ordinal), $"{withheld}: no detail of the heuristic (08 §4.6)");
        }

        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void D35_every_signal_of_the_catalogue_has_the_category_the_worker_sees_and_a_name_outside_it_has_none()
    {
        foreach (var code in RiskSignalVocabulary.Codes)
        {
            var record = TimeTrackingAccess.Record(new PunchRiskSignal { Id = Row, PunchId = PunchId, SignalCode = code, Severity = "Low", DetectedBy = "Sync", ActorKind = "System" });
            Enum.GetNames<StatusReasonCategory>().ShouldContain(Text(record, "reasonCategory"), code);
            Number(record, "ledgerSeq").ShouldBeNull(code);
        }

        var unknown = TimeTrackingAccess.Record(new PunchRiskSignal { Id = Row, PunchId = PunchId, SignalCode = "3", Severity = "Low", DetectedBy = "Sync", ActorKind = "System" });
        (Text(unknown, "reasonCategory"), unknown.Fields["riskWithheld"].Written).ShouldBe((null, (object)true), "never a category made up, never the name");
    }

    private static void NeverTheActors(PersonalDataRecord record)
    {
        Values(record).ShouldNotContain(Actor.Value.ToString("D"), "who made the act is Audit (§2, part 33i-1e)");
        Values(record).ShouldNotContain(Delegator.Value.ToString("D"), "nor whom they acted for");
    }

    private static void NeverTheTitularNorTheTenant(PersonalDataRecord record)
    {
        Values(record).ShouldNotContain(Worker.Value.ToString("D"), "the package names the titular once");
        Values(record).ShouldNotContain(Tenant.Value.ToString("D"), "the package names the tenant once");
    }

    private static List<string> Names(PersonalDataRecord record) => [.. record.Fields.Keys.Order(StringComparer.Ordinal)];

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    private static long? Number(PersonalDataRecord record, string field) => (long?)record.Fields[field].Written;

    private static List<string> Values(PersonalDataRecord record) =>
        [.. record.Fields.Values.Select(static value => Convert.ToString(value.Written, CultureInfo.InvariantCulture) ?? string.Empty)];
}
