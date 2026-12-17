using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Reporting.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>rep.DailyEmployeeFact</c> (BLK-F1-033 part 33i-1d-1; 08 §4.10: the aggregates "como parte del
/// acceso"): each day by its date and with exactly its fields, as stored, and never the titular and the tenant that the package names. What the handler
/// selects in SQL Server is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Attendance.cs</c>.
/// </summary>
public sealed class ReportingAccessTests
{
    private static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e4"));
    private static readonly EmployeeId Manager = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e5"));
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000d3"));

    private static readonly string[] FactFields =
    [
        "actualWorkdayType", "agreementStatus", "agreementVersion", "calculationVersion", "computableBreakMinutes", "dayKind", "departmentId",
        "designatedToWork", "disputedMinutes", "earlyArrivalExcludedMinutes", "effectiveMinutes", "effectiveWorkMode", "employerId", "expectedStart",
        "expectedStartLocalMinute", "factVersion", "grossMinutes", "isCorrected", "isDisputed", "isHoliday", "isIncomplete", "isOpen", "isPostClose",
        "isProvisional", "managerEmployeeId", "missingPunchOpenCount", "noAgreement", "nonComputableBreakMinutes", "provisionalMinutes", "punchByCorrectionCount",
        "punchCount", "punchInitialUnderReviewCount", "punchInvalidatedCount", "punchUnderReviewCount", "punchValidCount", "referenceTimeZone",
        "registrationGraceMinutes", "ruleSetVersion", "scheduleKind", "scheduleTemplateId", "scheduledMinutes", "shiftStartLocalMinute", "updatedAt",
        "workSiteId", "workdayCount", "workdayDate", "workdayType",
    ];

    [Fact]
    public void PRV_018_a_day_of_the_titular_goes_by_its_date_with_every_column_as_stored_and_the_manager_by_id_only()
    {
        var (employer, site, template) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var record = ReportingAccess.Record(new DailyEmployeeFact
        {
            TenantId = Tenant,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2026, 9, 16),
            FactVersion = 3,
            CalculationVersion = 2,
            RuleSetVersion = "0123456789abcdef0123456789abcdef",
            UpdatedAtUtc = new DateTime(2026, 9, 17, 6, 0, 0, 125, DateTimeKind.Utc),
            EmployerId = employer,
            WorkSiteId = site,
            ManagerEmployeeId = Manager,
            DayKind = "Workday",
            ScheduleKind = "Fixed",
            ScheduleTemplateId = template,
            ShiftStartLocalMinute = 540,
            ExpectedStartUtc = new DateTime(2026, 9, 16, 15, 0, 0, DateTimeKind.Utc),
            ExpectedStartLocalMinute = 540,
            RegistrationGraceMinutes = 10,
            AgreementStatus = "Accepted",
            AgreementVersion = 1,
            WorkdayType = "Day",
            ActualWorkdayType = "Day",
            ReferenceTimeZone = "America/Mexico_City",
            EffectiveWorkMode = "OnSite",
            ScheduledMinutes = 480,
            GrossMinutes = 500,
            EffectiveMinutes = 480,
            IsCorrected = true,
            NoAgreement = false,
            WorkdayCount = 1,
            MissingPunchOpenCount = 1,
            PunchCount = 3,
            PunchValidCount = 2,
            PunchUnderReviewCount = 1,
            PunchInitialUnderReviewCount = 1,
            PunchInvalidatedCount = 0,
            PunchByCorrectionCount = 1,
        });

        record.Id.ShouldBe("2026-09-16", "the date of the row, the one that enters ItemsSha256 (one row per worker and date)");
        Names(record).ShouldBe(FactFields);
        record.Fields.Count.ShouldBe(typeof(DailyEmployeeFact).GetProperties().Length - 2, "every column but the tenant and the titular");
        (Text(record, "workdayDate"), Number(record, "factVersion"), Number(record, "calculationVersion"), Text(record, "updatedAt"))
            .ShouldBe(("2026-09-16", 3L, 2L, "2026-09-17T06:00:00.125Z"));
        (Text(record, "employerId"), Text(record, "workSiteId"), Text(record, "departmentId"), Text(record, "scheduleTemplateId"))
            .ShouldBe((employer.ToString("D"), site.ToString("D"), null, template.ToString("D")), "the structure by id only");
        Text(record, "managerEmployeeId").ShouldBe(Manager.Value.ToString("D"), "the manager of the date by id only, never their data (D38)");
        (Text(record, "expectedStart"), Number(record, "shiftStartLocalMinute"), Number(record, "registrationGraceMinutes"))
            .ShouldBe(("2026-09-16T15:00:00.000Z", 540L, 10L));
        (Number(record, "scheduledMinutes"), Number(record, "effectiveMinutes"), Number(record, "missingPunchOpenCount"), Number(record, "punchByCorrectionCount"))
            .ShouldBe((480L, 480L, 1L, 1L));
        (record.Fields["isCorrected"].Written, record.Fields["noAgreement"].Written, record.Fields["isOpen"].Written)
            .ShouldBe(((object)true, (object)false, (object)false));
        NeverTheTitularNorTheTenant(record);
    }

    [Fact]
    public void PRV_018_a_day_without_workdays_or_written_before_the_later_columns_says_sin_dato_with_nulls()
    {
        var record = ReportingAccess.Record(new DailyEmployeeFact
        {
            TenantId = Tenant,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2026, 9, 20),
            FactVersion = 1,
            UpdatedAtUtc = new DateTime(2026, 9, 21, 6, 0, 0, DateTimeKind.Utc),
            EmployerId = Guid.CreateVersion7(),
            WorkSiteId = Guid.CreateVersion7(),
            DayKind = "RestDay",
            ReferenceTimeZone = "America/Mexico_City",
            EffectiveWorkMode = "OnSite",
        });

        record.Id.ShouldBe("2026-09-20");
        Names(record).ShouldBe(FactFields, ignoreOrder: false, "the same fields, whatever the row holds");
        foreach (var field in new[]
        {
            "calculationVersion", "ruleSetVersion", "managerEmployeeId", "scheduleKind", "expectedStart", "agreementStatus", "agreementVersion", "workdayType",
            "noAgreement", "punchCount", "punchValidCount",
        })
        {
            record.Fields[field].Kind.ShouldBe(PersonalDataValueKind.Null, field);
        }

        (Number(record, "workdayCount"), Number(record, "effectiveMinutes")).ShouldBe((0L, 0L));
        NeverTheTitularNorTheTenant(record);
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
