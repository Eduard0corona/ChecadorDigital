using System.Buffers.Text;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Retention;
using Jornada.Modules.Attendance.Tests.Timesheets;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.Verifier;

namespace Jornada.Modules.Attendance.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>att</c> (BLK-F1-033 part 33i-1d-1; BLK-F1-028 part 28c; 08 §4.10): each record by the key of its
/// row and with exactly its fields, as stored, and never what is not the titular's (who wrote a row, who answered or took a case, the titular and the tenant
/// that the package names, the version of the row). A version of the weekly summary goes with the canonical text it showed, whole and only if it is what its
/// hash names. What each handler selects in SQL Server is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Attendance.cs</c> and
/// <c>ArcoAccessExportTests.Timesheets.cs</c>.
/// </summary>
public sealed class AttendanceAccessTests
{
    private static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e3"));
    private static readonly Guid Row = Guid.Parse("0199c000-0000-7000-8000-0000000000a8");
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000d2"));
    private static readonly UserId Writer = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f4"));
    private static readonly DateTime Calculated = new(2026, 9, 17, 6, 0, 0, 125, DateTimeKind.Utc);

    private static readonly string[] WorkdayFields =
    [
        "absenceMinutes", "actualWorkdayType", "agreementVersionId", "calculatedAt", "calculationVersion", "calendarSplit", "computableBreakMinutes",
        "dayKind", "departmentId", "disputedMinutes", "earlyArrivalExcludedMinutes", "earlyDepartureMinutes", "effectiveMinutes", "emergencyMinutes",
        "employerId", "excessOverAgreedMinutes", "excessOverLegalMinutes", "expectedEndOrdinary", "expectedStart", "firstClockIn", "grossMinutes",
        "hasNoAgreement", "holidayWorkMinutes", "isCorrected", "isDesignatedToWork", "isDisputed", "isExempt", "isHoliday", "isIncomplete", "isOpen",
        "isPostClose", "isProvisional", "isSundayWork", "lastClockOut", "lastRecalcReason", "lateArrivalNoticeId", "lateMinutes", "nonComputableBreakMinutes",
        "openUntil", "ordinal", "ordinaryMinutes", "payPeriodId", "permissionMinutes", "policyVersions", "provisionalMinutes", "referenceTimeZone",
        "restDayWorkMinutes", "revision", "ruleSetVersion", "scheduleVersionId", "scheduledMinutes", "segments", "workMode", "workSiteId", "workdayDate",
        "workdayType",
    ];

    [Fact]
    public void PRV_018_a_calculated_workday_goes_by_its_date_and_ordinal_with_every_column_as_stored_and_its_JSON_as_text()
    {
        var (employer, site, schedule) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        const string segments = """{"segments":[{"start":{"punchId":"0199c000-0000-7000-8000-0000000000c1","type":"ClockIn"}}],"nightMinutes":0}""";
        const string split = """[{"date":"2026-09-16","minutes":480}]""";
        const string policies = """{"policies":{"Attendance.early_arrival_counts":false},"legal":[]}""";
        var record = AttendanceAccess.Record(new WorkdayRecord
        {
            TenantId = Tenant,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2026, 9, 16),
            Ordinal = 2,
            EmployerId = employer,
            WorkSiteId = site,
            ReferenceTimeZone = "America/Mexico_City",
            WorkMode = "OnSite",
            DayKind = "Workday",
            WorkdayType = "Day",
            ActualWorkdayType = "Mixed",
            ScheduleVersionId = schedule,
            ExpectedStartUtc = new DateTime(2026, 9, 16, 15, 0, 0, DateTimeKind.Utc),
            FirstClockInUtc = new DateTime(2026, 9, 16, 15, 2, 30, 500, DateTimeKind.Utc),
            ScheduledMinutes = 480,
            GrossMinutes = 510,
            EffectiveMinutes = 480,
            IsCorrected = true,
            SegmentsJson = segments,
            CalendarSplitJson = split,
            PolicyVersionsJson = policies,
            CalculationVersion = 3,
            RuleSetVersion = "0123456789abcdef0123456789abcdef",
            Revision = 4,
            LastRecalcReason = "PunchCorrected",
            CalculatedAtUtc = Calculated,
            RowVersion = [1, 2, 3],
        });

        record.Id.ShouldBe("2026-09-16/2", "the key of the row (a second workday of the date, DoubleShift), the one that enters ItemsSha256");
        Names(record).ShouldBe(WorkdayFields);
        record.Fields.Count.ShouldBe(typeof(WorkdayRecord).GetProperties().Length - 3, "every column but the tenant, the titular and the version of the row");
        (Text(record, "workdayDate"), Number(record, "ordinal"), Text(record, "employerId"), Text(record, "workSiteId"), Text(record, "departmentId"))
            .ShouldBe(("2026-09-16", 2L, employer.ToString("D"), site.ToString("D"), null), "the structure by id only");
        (Text(record, "expectedStart"), Text(record, "firstClockIn"), Text(record, "lastClockOut"), Text(record, "calculatedAt"))
            .ShouldBe(("2026-09-16T15:00:00.000Z", "2026-09-16T15:02:30.500Z", null, "2026-09-17T06:00:00.125Z"));
        (Number(record, "scheduledMinutes"), Number(record, "grossMinutes"), Number(record, "effectiveMinutes"), Number(record, "lateMinutes"))
            .ShouldBe((480L, 510L, 480L, 0L));
        (record.Fields["isCorrected"].Written, record.Fields["isOpen"].Written).ShouldBe(((object)true, (object)false));
        (Text(record, "segments"), Text(record, "calendarSplit"), Text(record, "policyVersions")).ShouldBe((segments, split, policies), "the JSON text as stored");
        (Number(record, "calculationVersion"), Text(record, "ruleSetVersion"), Number(record, "revision"), Text(record, "lastRecalcReason"))
            .ShouldBe((3L, "0123456789abcdef0123456789abcdef", 4L, "PunchCorrected"), "what calculated it (RN-222)");
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void PRV_018_a_missing_punch_goes_by_its_id_with_its_status_and_escalation_never_with_who_wrote_it()
    {
        var occurrence = Guid.CreateVersion7();
        var record = AttendanceAccess.Record(new MissingPunchRecord
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2026, 9, 16),
            MissingType = "ClockOut",
            DetectedAtUtc = Calculated,
            Status = "Open",
            EscalatedAtUtc = new DateTime(2026, 9, 19, 6, 0, 0, DateTimeKind.Utc),
            OccurrenceId = occurrence,
            CreatedAtUtc = Calculated,
            CreatedByUserId = Writer,
            UpdatedAtUtc = new DateTime(2026, 9, 19, 6, 0, 0, 1, DateTimeKind.Utc),
            UpdatedByUserId = Writer,
            RowVersion = [4, 5, 6],
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["createdAt", "detectedAt", "escalatedAt", "missingType", "occurrenceId", "status", "updatedAt", "workdayDate"]);
        record.Fields.Count.ShouldBe(typeof(MissingPunchRecord).GetProperties().Length - 6, "every column but the id, the tenant, the titular, the authors and the version");
        (Text(record, "workdayDate"), Text(record, "missingType"), Text(record, "status"), Text(record, "occurrenceId"))
            .ShouldBe(("2026-09-16", "ClockOut", "Open", occurrence.ToString("D")));
        (Text(record, "detectedAt"), Text(record, "escalatedAt"), Text(record, "updatedAt"))
            .ShouldBe(("2026-09-17T06:00:00.125Z", "2026-09-19T06:00:00.000Z", "2026-09-19T06:00:00.001Z"));
        Values(record).ShouldNotContain(Writer.Value.ToString("D"), "who wrote the row is Audit (§2)");
        NeverTheTitularNorTheTenant(record);

        var resolved = AttendanceAccess.Record(new MissingPunchRecord
        {
            Id = Row,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2026, 9, 16),
            MissingType = "ClockIn",
            DetectedAtUtc = Calculated,
            Status = "ResolvedByPunch",
        });
        (Text(resolved, "escalatedAt"), Text(resolved, "occurrenceId"), Text(resolved, "updatedAt")).ShouldBe((null, null, null), "never escalated, before its occurrence");
    }

    [Fact]
    public void PRV_018_a_version_of_the_summary_goes_with_the_exact_canonical_text_it_showed_which_hashes_to_its_contentSha256_never_with_who_wrote_it()
    {
        var shown = Shown(version: 2, new ChainCut(42, TimesheetFixtures.Hash(0x7f)));
        var next = Guid.CreateVersion7();
        var heads = $$"""{"seq":42,"entryHash":"{{Base64Url.EncodeToString(TimesheetFixtures.Hash(0x7f))}}"}""";
        var record = AttendanceAccess.Record(new TimesheetRecord
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            WeekStart = new DateOnly(2027, 1, 11),
            Version = 2,
            ContentJson = Gzip(shown),
            ContentSha256 = SHA256.HashData(shown),
            ChainHeadsJson = heads,
            Status = nameof(TimesheetStatus.Superseded),
            GeneratedAtUtc = new DateTime(2027, 1, 18, 6, 0, 0, DateTimeKind.Utc),
            DeliveredAtUtc = new DateTime(2027, 1, 19, 6, 0, 0, DateTimeKind.Utc),
            ResponseDueAtUtc = new DateTime(2027, 1, 25, 5, 59, 59, 999, DateTimeKind.Utc),
            SupersededById = next,
            CreatedAtUtc = new DateTime(2027, 1, 18, 6, 0, 0, 7, DateTimeKind.Utc),
            CreatedByUserId = Writer,
            UpdatedAtUtc = new DateTime(2027, 1, 20, 6, 0, 0, DateTimeKind.Utc),
            UpdatedByUserId = Writer,
            RowVersion = [7, 8, 9],
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(
        [
            "chainHeads", "content", "contentSha256", "createdAt", "deliveredAt", "generatedAt", "responseDueAt", "status", "supersededById", "updatedAt",
            "version", "weekStart",
        ]);
        record.Fields.Count.ShouldBe(typeof(TimesheetRecord).GetProperties().Length - 6, "every column but the id, the tenant, the titular, the authors and the version");
        var content = Text(record, "content").ShouldNotBeNull();
        content.ShouldBe(Encoding.UTF8.GetString(shown), "the canonical text shown, whole");
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ShouldBe(Text(record, "contentSha256"), "the titular hashes it again");
        Text(record, "contentSha256").ShouldBe(Convert.ToHexStringLower(SHA256.HashData(shown)), "the hash the titular answered, in lower-case hexadecimal");
        (Text(record, "weekStart"), Number(record, "version"), Text(record, "status"), Text(record, "supersededById"), Text(record, "chainHeads"))
            .ShouldBe(("2027-01-11", 2L, "Superseded", next.ToString("D"), heads));
        (Text(record, "generatedAt"), Text(record, "deliveredAt"), Text(record, "responseDueAt"), Text(record, "createdAt"), Text(record, "updatedAt"))
            .ShouldBe(("2027-01-18T06:00:00.000Z", "2027-01-19T06:00:00.000Z", "2027-01-25T05:59:59.999Z", "2027-01-18T06:00:00.007Z", "2027-01-20T06:00:00.000Z"));
        Values(record).ShouldNotContain(value => value.Contains(Writer.Value.ToString("D"), StringComparison.Ordinal), "who wrote the row is Audit (§2)");
        Values(record).ShouldNotContain(value => value.Contains(Tenant.Value.ToString("D"), StringComparison.Ordinal), "the package names the tenant once");
        record.Fields.Where(static field => field.Key != "content").Select(static field => Convert.ToString(field.Value.Written, CultureInfo.InvariantCulture) ?? string.Empty)
            .ShouldNotContain(value => value.Contains(Worker.Value.ToString("D"), StringComparison.Ordinal), "the titular only inside the document shown");
        content.ShouldContain($"\"employeeId\":\"{Worker.Value:D}\"", Case.Sensitive, "the document shown names its worker, as it did");
    }

    [Fact]
    public void PRV_018_a_version_whose_content_is_not_the_compressed_UTF_8_of_its_hash_is_never_delivered_as_what_was_shown_and_the_failure_names_no_content()
    {
        var shown = Shown(version: 1, chainHead: null);
        var otherShown = Shown(version: 3, chainHead: null);
        byte[] invalidUtf8 = [0x7b, 0xff, 0xfe, 0x7d];
        var cases = new (string Why, byte[] ContentJson, byte[] ContentSha256)[]
        {
            ("another document under the hash", Gzip(otherShown), SHA256.HashData(shown)),
            ("the bytes, not compressed", shown, SHA256.HashData(shown)),
            ("a compressed nothing", Gzip([]), SHA256.HashData([])),
            ("bytes that are no UTF-8, with their own hash", Gzip(invalidUtf8), SHA256.HashData(invalidUtf8)),
            ("a truncated gzip", Gzip(shown)[..12], SHA256.HashData(shown)),
        };

        foreach (var (why, contentJson, contentSha256) in cases)
        {
            var refused = Should.Throw<InvalidOperationException>(
                () => AttendanceAccess.Record(new TimesheetRecord
                {
                    Id = Row,
                    TenantId = Tenant,
                    EmployeeId = Worker,
                    WeekStart = new DateOnly(2027, 1, 11),
                    Version = 1,
                    ContentJson = contentJson,
                    ContentSha256 = contentSha256,
                    ChainHeadsJson = "{}",
                    Status = nameof(TimesheetStatus.Pending),
                }),
                why);

            refused.Message.ShouldContain("CK_Timesheet_ContentJson", Case.Sensitive, why);
            foreach (var secret in new[] { Row.ToString("D"), Worker.Value.ToString("D"), Tenant.Value.ToString("D"), "2027-01-11", "employeeId" })
            {
                refused.Message.ShouldNotContain(secret, Case.Sensitive, $"{why}: the failure names the store, never the row or its content");
            }
        }
    }

    [Fact]
    public void PRV_018_an_answer_of_the_titular_goes_with_the_hash_answered_and_the_evidence_of_their_act_never_with_their_user()
    {
        var (version, note, device) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var commitment = TimesheetFixtures.Hash(0xa5);
        var answered = TimesheetFixtures.Hash(0x3c);
        var actor = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f5"));
        var record = AttendanceAccess.Record(new TimesheetAcknowledgementRecord
        {
            Id = Row,
            TenantId = Tenant,
            TimesheetId = version,
            EmployeeId = Worker,
            Response = nameof(TimesheetResponse.Objected),
            ContentSha256 = answered,
            ObjectedDatesJson = """["2027-01-11","2027-01-12"]""",
            NoteId = note,
            DeviceId = device,
            IpCommitment = commitment,
            LedgerSeq = 43,
            RecordedAtUtc = new DateTime(2027, 1, 20, 15, 4, 5, 6, DateTimeKind.Utc),
            ActorUserId = actor,
            ActorKind = AttendanceVocabulary.UserActor,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["actorKind", "contentSha256", "deviceId", "ipCommitment", "ledgerSeq", "noteId", "objectedDates", "recordedAt", "response", "timesheetId"]);
        record.Fields.Count.ShouldBe(
            typeof(TimesheetAcknowledgementRecord).GetProperties().Length - 5, "every column but the id, the tenant, the titular and the users of the act");
        (Text(record, "timesheetId"), Text(record, "response"), Text(record, "objectedDates"), Text(record, "noteId"))
            .ShouldBe((version.ToString("D"), "Objected", """["2027-01-11","2027-01-12"]""", note.ToString("D")), "the comment by its note, by id");
        (Text(record, "contentSha256"), Text(record, "deviceId"), Text(record, "ipCommitment"))
            .ShouldBe((Convert.ToHexStringLower(answered), device.ToString("D"), Convert.ToHexStringLower(commitment)), "the evidence of their own act");
        (Number(record, "ledgerSeq"), Text(record, "recordedAt"), Text(record, "actorKind")).ShouldBe((43L, "2027-01-20T15:04:05.006Z", "User"));
        Values(record).ShouldNotContain(actor.Value.ToString("D"), "the user of the act is not delivered: actorKind says who acted");
        NeverTheTitularNorTheTenant(record);

        var noResponse = AttendanceAccess.Record(new TimesheetAcknowledgementRecord
        {
            Id = Row,
            TimesheetId = version,
            EmployeeId = Worker,
            Response = nameof(TimesheetResponse.NoResponse),
            ContentSha256 = answered,
            LedgerSeq = 44,
            RecordedAtUtc = new DateTime(2027, 1, 25, 6, 0, 0, DateTimeKind.Utc),
            ActorKind = AttendanceVocabulary.SystemActor,
        });
        (Text(noResponse, "response"), Text(noResponse, "actorKind"), Text(noResponse, "objectedDates"), Text(noResponse, "deviceId"), Text(noResponse, "ipCommitment"))
            .ShouldBe(("NoResponse", "System", null, null, null), "the term that ended, written by the system (D14)");
    }

    [Fact]
    public void PRV_018_a_case_of_an_objection_goes_with_its_dates_status_and_resolution_and_withholds_who_of_HR_took_it()
    {
        var version = Guid.CreateVersion7();
        var hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f6"));
        var record = AttendanceAccess.Record(new TimesheetObjectionCaseRecord
        {
            Id = Row,
            TenantId = Tenant,
            TimesheetId = version,
            EmployeeId = Worker,
            WeekStart = new DateOnly(2027, 1, 11),
            ObjectedDatesJson = """["2027-01-12"]""",
            Status = nameof(TimesheetObjectionCaseStatus.Resolved),
            AssignedToUserId = hr,
            ResolvedAtUtc = new DateTime(2027, 1, 22, 17, 0, 0, DateTimeKind.Utc),
            ResolutionCode = nameof(TimesheetCaseResolution.NoChangeNeeded),
            CreatedAtUtc = new DateTime(2027, 1, 20, 15, 4, 5, 6, DateTimeKind.Utc),
            CreatedByUserId = Writer,
            UpdatedAtUtc = new DateTime(2027, 1, 22, 17, 0, 0, DateTimeKind.Utc),
            UpdatedByUserId = hr,
            RowVersion = [1],
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["assigneeWithheld", "createdAt", "objectedDates", "resolutionCode", "resolvedAt", "status", "timesheetId", "updatedAt", "weekStart"]);
        record.Fields.Count.ShouldBe(
            typeof(TimesheetObjectionCaseRecord).GetProperties().Length - 7,
            "every column but the id, the tenant, the titular, the authors, the version and the end of the scan of references (a mark of a job, part 28f-2a-1)");
        (Text(record, "timesheetId"), Text(record, "weekStart"), Text(record, "objectedDates"), Text(record, "status"), Text(record, "resolutionCode"))
            .ShouldBe((version.ToString("D"), "2027-01-11", """["2027-01-12"]""", "Resolved", "NoChangeNeeded"));
        (Text(record, "resolvedAt"), Text(record, "createdAt"), Text(record, "updatedAt"))
            .ShouldBe(("2027-01-22T17:00:00.000Z", "2027-01-20T15:04:05.006Z", "2027-01-22T17:00:00.000Z"));
        record.Fields["assigneeWithheld"].Written.ShouldBe(true, "someone of HR took it, and who is withheld: another person (Audit, §2)");
        Values(record).ShouldNotContain(hr.Value.ToString("D"));
        Values(record).ShouldNotContain(Writer.Value.ToString("D"));
        NeverTheTitularNorTheTenant(record);

        var open = AttendanceAccess.Record(new TimesheetObjectionCaseRecord
        {
            Id = Row,
            TimesheetId = version,
            EmployeeId = Worker,
            WeekStart = new DateOnly(2027, 1, 11),
            ObjectedDatesJson = """["2027-01-12"]""",
            Status = nameof(TimesheetObjectionCaseStatus.Open),
            CreatedAtUtc = new DateTime(2027, 1, 20, 15, 4, 5, 6, DateTimeKind.Utc),
        });
        (open.Fields["assigneeWithheld"].Written, Text(open, "resolvedAt"), Text(open, "resolutionCode"))
            .ShouldBe(((object)false, (string?)null, (string?)null), "nobody took it yet: nothing to withhold");
    }

    [Fact]
    public void PRV_018_an_event_of_a_case_goes_with_its_transition_and_its_note_by_id_and_withholds_who_of_HR_made_it()
    {
        var subject = Guid.CreateVersion7();
        var note = Guid.CreateVersion7();
        var hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f6"));
        var record = AttendanceAccess.Record(new AttendanceEventRecord
        {
            Id = Row,
            TenantId = Tenant,
            SubjectType = AttendanceVocabulary.TimesheetObjectionCaseSubject,
            SubjectId = subject,
            EmployeeId = Worker,
            EventType = nameof(TimesheetCaseResolution.NoChangeNeeded),
            FromStatus = nameof(TimesheetObjectionCaseStatus.InProgress),
            ToStatus = nameof(TimesheetObjectionCaseStatus.Resolved),
            NoteId = note,
            RecordedAtUtc = new DateTime(2027, 1, 22, 17, 0, 0, 7, DateTimeKind.Utc),
            ActorUserId = hr,
            ActorKind = AttendanceVocabulary.UserActor,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["actorKind", "actorWithheld", "eventType", "fromStatus", "noteId", "recordedAt", "subjectId", "subjectType", "toStatus"]);
        record.Fields.Count.ShouldBe(
            typeof(AttendanceEventRecord).GetProperties().Length - 4, "every column but the id, the tenant, the titular and the two users of the block [E], with a mark for who acted");
        (Text(record, "subjectType"), Text(record, "subjectId"), Text(record, "eventType"), Text(record, "fromStatus"), Text(record, "toStatus"))
            .ShouldBe(("TimesheetObjectionCase", subject.ToString("D"), "NoChangeNeeded", "InProgress", "Resolved"));
        (Text(record, "noteId"), Text(record, "recordedAt"), Text(record, "actorKind")).ShouldBe((note.ToString("D"), "2027-01-22T17:00:00.007Z", "User"));
        record.Fields["actorWithheld"].Written.ShouldBe(true, "someone of HR made it, and who is withheld: another person (Audit, §2)");
        Values(record).ShouldNotContain(hr.Value.ToString("D"));
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void PRV_018_a_note_of_a_case_goes_with_its_text_and_commitment_and_never_its_salt_nor_who_wrote_it_and_a_suppressed_one_without_text()
    {
        var subject = Guid.CreateVersion7();
        var salt = Enumerable.Repeat((byte)0x5a, 32).ToArray();
        var commitment = Enumerable.Repeat((byte)0xc3, 32).ToArray();
        var note = new AttendanceNoteRecord
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            Kind = AttendanceVocabulary.CaseResolutionNote,
            SubjectId = subject,
            Text = "Los marcajes del martes coinciden con el registro.",
            Salt = salt,
            Commitment = commitment,
            AuthorUserId = Writer,
            CreatedAtUtc = new DateTime(2027, 1, 22, 17, 0, 0, 7, DateTimeKind.Utc),
            RetainUntilUtc = new DateTime(2032, 1, 22, 0, 0, 0, DateTimeKind.Utc),
        };
        var record = AttendanceAccess.Record(note);

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["commitment", "createdAt", "kind", "retainUntil", "subjectId", "suppressedAt", "text", "textWithheld"]);
        (Text(record, "kind"), Text(record, "subjectId"), Text(record, "text"), Text(record, "commitment"))
            .ShouldBe(("CaseResolution", subject.ToString("D"), note.Text, Convert.ToHexStringLower(commitment)));
        (Text(record, "createdAt"), Text(record, "retainUntil"), Text(record, "suppressedAt"))
            .ShouldBe(("2027-01-22T17:00:00.007Z", "2032-01-22T00:00:00.000Z", null));
        record.Fields["textWithheld"].Written.ShouldBe(false, "the explanation answers the objection of the titular: it is addressed to them");
        Values(record).ShouldNotContain(Convert.ToHexStringLower(salt), "the salt is the secret of the commitment");
        Values(record).ShouldNotContain(Writer.Value.ToString("D"), "who wrote it is another person (Audit, §2)");
        NeverTheTitularNorTheTenant(record);

        var suppressed = AttendanceAccess.Record(new AttendanceNoteRecord
        {
            Id = Row,
            EmployeeId = Worker,
            Kind = AttendanceVocabulary.CaseResolutionNote,
            SubjectId = subject,
            Commitment = commitment,
            AuthorUserId = Writer,
            CreatedAtUtc = note.CreatedAtUtc,
            SuppressedAtUtc = new DateTime(2032, 1, 23, 0, 0, 0, DateTimeKind.Utc),
        });
        (Text(suppressed, "text"), suppressed.Fields["textWithheld"].Written, Text(suppressed, "commitment"), Text(suppressed, "suppressedAt"))
            .ShouldBe(((string?)null, (object)false, Convert.ToHexStringLower(commitment), "2032-01-23T00:00:00.000Z"), "the commitment stays, and the event");
    }

    [Fact]
    public void PA_028_47_the_reason_of_an_operation_of_a_case_goes_with_its_text_whatever_the_status_of_its_operation()
    {
        var record = AttendanceAccess.Record(new AttendanceNoteRecord
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            Kind = AttendanceVocabulary.OperationReasonNote,
            SubjectId = Guid.CreateVersion7(),
            Text = "La salida del martes se registró a las 18:00.",
            Salt = new byte[32],
            Commitment = Enumerable.Repeat((byte)0xc3, 32).ToArray(),
            AuthorUserId = Writer,
            CreatedAtUtc = new DateTime(2027, 1, 21, 9, 0, 0, DateTimeKind.Utc),
        });

        (Text(record, "kind"), Text(record, "text"), record.Fields["textWithheld"].Written)
            .ShouldBe(("OperationReason", "La salida del martes se registró a las 18:00.", (object)false), "D30, PA-028-47: the status alone never withholds the text");
        Values(record).ShouldNotContain(Writer.Value.ToString("D"));
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void PRV_018_an_operation_of_a_case_goes_as_its_semantic_projection_never_its_stored_proposal_its_hashes_its_propagation_nor_who_asked_it()
    {
        var (objectionCase, note, correction) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f6"));
        var key = Enumerable.Repeat((byte)0x1d, 32).ToArray();
        var request = Enumerable.Repeat((byte)0x2e, 32).ToArray();
        var record = AttendanceAccess.Record(new TimesheetObjectionCaseOperationRecord
        {
            Id = Row,
            TenantId = Tenant,
            CaseId = objectionCase,
            EmployeeId = Worker,
            IdempotencyKeySha256 = key,
            RequestSha256 = request,
            RequestJson = """{"type":"Invalidate","reasonCode":"WrongPunch","sentinel":"SENTINEL-28f2a2"}""",
            ReasonNoteId = note,
            WorkdayDate = new DateOnly(2027, 1, 12),
            Status = AttendanceVocabulary.OperationConfirmed,
            CorrectionId = correction,
            CompletedAtUtc = new DateTime(2027, 1, 21, 9, 0, 1, DateTimeKind.Utc),
            ReferencePropagatedAtUtc = new DateTime(2027, 1, 21, 9, 5, 0, DateTimeKind.Utc),
            CreatedAtUtc = new DateTime(2027, 1, 21, 9, 0, 0, DateTimeKind.Utc),
            CreatedByUserId = hr,
            UpdatedAtUtc = new DateTime(2027, 1, 21, 9, 0, 1, DateTimeKind.Utc),
            UpdatedByUserId = hr,
            RowVersion = [1],
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(
            ["caseId", "completedAt", "correctionId", "createdAt", "outcomeCode", "reasonNoteId", "status", "updatedAt", "workdayDate"]);
        record.Fields.Count.ShouldBe(
            typeof(TimesheetObjectionCaseOperationRecord).GetProperties().Length - 10,
            "every column but the id, the tenant, the titular, the stored proposal, the two hashes, the end of the propagation, the authors and the version");
        (Text(record, "caseId"), Text(record, "reasonNoteId"), Text(record, "workdayDate"), Text(record, "status"))
            .ShouldBe((objectionCase.ToString("D"), note.ToString("D"), "2027-01-12", "Confirmed"));
        Values(record).ShouldAllBe(
            static value => !value.Contains("SENTINEL-28f2a2", StringComparison.Ordinal) && !value.Contains("WrongPunch", StringComparison.Ordinal),
            "review 8200161085: the stored proposal is not delivered until it is a versioned schema with an allowlist");
        (Text(record, "correctionId"), Text(record, "outcomeCode"), Text(record, "completedAt"))
            .ShouldBe((correction.ToString("D"), (string?)null, "2027-01-21T09:00:01.000Z"));
        Values(record).ShouldNotContain(Convert.ToHexStringLower(key), "an internal value of the idempotency");
        Values(record).ShouldNotContain(Convert.ToHexStringLower(request));
        Values(record).ShouldNotContain(hr.Value.ToString("D"), "who asked it is another person (Audit, §2)");
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void PRV_018_a_link_of_a_case_goes_with_its_kind_role_and_provenance_and_never_with_who_wrote_it()
    {
        var (objectionCase, correction, source) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f6"));
        var record = AttendanceAccess.Record(new TimesheetObjectionCaseLinkRecord
        {
            Id = Row,
            TenantId = Tenant,
            CaseId = objectionCase,
            EmployeeId = Worker,
            LinkKind = AttendanceVocabulary.ReferenceReviewLink,
            CorrectionId = correction,
            WorkdayDate = new DateOnly(2027, 1, 12),
            SourceCaseId = source,
            Provenance = AttendanceVocabulary.AutoOnOriginConfirmed,
            ReviewReasonCode = "WorkdayChanged",
            RecordedAtUtc = new DateTime(2027, 1, 21, 9, 5, 0, 7, DateTimeKind.Utc),
            ActorUserId = hr,
            ActorKind = AttendanceVocabulary.UserActor,
            OnBehalfOfUserId = Writer,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(
        [
            "actorKind", "caseId", "correctionId", "linkKind", "operationId", "priorCaseId", "provenance", "recordedAt", "reviewReasonCode", "role",
            "sourceCaseId", "workdayDate",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(TimesheetObjectionCaseLinkRecord).GetProperties().Length - 5, "every column but the id, the tenant, the titular and the two users of [E]");
        (Text(record, "caseId"), Text(record, "linkKind"), Text(record, "correctionId"), Text(record, "workdayDate"), Text(record, "sourceCaseId"))
            .ShouldBe((objectionCase.ToString("D"), "ReferenceReview", correction.ToString("D"), "2027-01-12", source.ToString("D")));
        (Text(record, "provenance"), Text(record, "reviewReasonCode"), Text(record, "role"), Text(record, "recordedAt"), Text(record, "actorKind"))
            .ShouldBe(("AutoOnOriginConfirmed", "WorkdayChanged", (string?)null, "2027-01-21T09:05:00.007Z", "User"));
        Values(record).ShouldNotContain(hr.Value.ToString("D"));
        Values(record).ShouldNotContain(Writer.Value.ToString("D"));
        NeverTheTitularNorTheTenant(record);
    }

    // The canonical UTF-8 of a document of part 28a of the week of 11 January 2027 of the titular, as a version keeps it before compressing it.
    private static byte[] Shown(int version, ChainCut? chainHead)
    {
        var week = TimesheetFixtures.TwoDays();
        return Jcs.Canonicalize(TimesheetCanonical.Document(new TimesheetContent(Worker, week.Week, week.Days), version, chainHead));
    }

    // The gzip that SQL Server's COMPRESS writes.
    private static byte[] Gzip(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
        {
            gzip.Write(bytes);
        }

        return output.ToArray();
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
