using System.Globalization;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Retention;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>att</c> (BLK-F1-033 part 33i-1d-1; 08 §4.10): each record by the key of its row and with exactly
/// its fields, as stored, and never what is not the titular's (who wrote a missing punch, the titular and the tenant that the package names, the version of
/// the row). What each handler selects in SQL Server is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Attendance.cs</c>.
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
