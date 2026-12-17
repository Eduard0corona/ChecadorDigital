using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Retention;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of the punch (BLK-F1-033 part 33i-1b-1; 08 §4.10): each record by the key of its row and with exactly
/// its fields, as stored, the time of a punch always with the evidence of that time (RN-007), and never what is not the titular's (who recorded a punch or
/// made an event, the titular and the tenant that the package names, the version of a row). What each handler selects in SQL Server is in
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
