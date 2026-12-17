using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Persistence;
using NodaTime;

namespace Jornada.Modules.Reporting.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>rep.DailyEmployeeFact</c> (BLK-F1-033 part 33i-1d-1; 08 §4.10: the aggregates of the reports,
/// "Procede (como parte del acceso)"): every column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: the tenant and the id of the titular, which the package names. The structure of the tenant around the titular (employer, work site,
/// department, template) goes by its id only, as in part 33i-1c-1, and so does the direct manager of the date (<c>managerEmployeeId</c>): the worker the
/// titular reports to, whose name or data never come with it (as <c>ManagerEmployeeId</c> of <c>org.EmployeeAssignment</c>, §17).
/// </para>
/// <para>
/// Each value is the stored one: the day as a date, the instants in UTC to the millisecond, the minutes, counts and versions as whole numbers, the flags as
/// booleans, the ids as ids, and null where the row says "sin dato" (a column of a later block, S18). The fact holds no name, coordinates, IP, photo, free
/// text, diagnosis or folio (04 §2.2, §8.1). Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class ReportingAccess
{
    /// <summary>The day of the titular on a date (06 ENT-DailyEmployeeFact), by its date (<c>2027-07-15</c>).</summary>
    public static PersonalDataRecord Record(DailyEmployeeFact row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.WorkdayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Fields(
            ("workdayDate", PersonalDataValue.Date(LocalDate.FromDateOnly(row.WorkdayDate))),
            ("factVersion", PersonalDataValue.WholeNumber(row.FactVersion)),
            ("calculationVersion", Number(row.CalculationVersion)),
            ("ruleSetVersion", PersonalDataValue.Text(row.RuleSetVersion)),
            ("updatedAt", Utc(row.UpdatedAtUtc)),
            ("employerId", PersonalDataValue.Id(row.EmployerId)),
            ("workSiteId", PersonalDataValue.Id(row.WorkSiteId)),
            ("departmentId", PersonalDataValue.Id(row.DepartmentId)),
            ("managerEmployeeId", PersonalDataValue.Id(row.ManagerEmployeeId?.Value)),
            ("dayKind", PersonalDataValue.Text(row.DayKind)),
            ("isHoliday", PersonalDataValue.Boolean(row.IsHoliday)),
            ("designatedToWork", PersonalDataValue.Boolean(row.DesignatedToWork)),
            ("scheduleKind", PersonalDataValue.Text(row.ScheduleKind)),
            ("scheduleTemplateId", PersonalDataValue.Id(row.ScheduleTemplateId)),
            ("shiftStartLocalMinute", Number(row.ShiftStartLocalMinute)),
            ("expectedStart", Utc(row.ExpectedStartUtc)),
            ("expectedStartLocalMinute", Number(row.ExpectedStartLocalMinute)),
            ("registrationGraceMinutes", Number(row.RegistrationGraceMinutes)),
            ("agreementStatus", PersonalDataValue.Text(row.AgreementStatus)),
            ("agreementVersion", Number(row.AgreementVersion)),
            ("workdayType", PersonalDataValue.Text(row.WorkdayType)),
            ("actualWorkdayType", PersonalDataValue.Text(row.ActualWorkdayType)),
            ("referenceTimeZone", PersonalDataValue.Text(row.ReferenceTimeZone)),
            ("effectiveWorkMode", PersonalDataValue.Text(row.EffectiveWorkMode)),
            ("scheduledMinutes", PersonalDataValue.WholeNumber(row.ScheduledMinutes)),
            ("grossMinutes", PersonalDataValue.WholeNumber(row.GrossMinutes)),
            ("computableBreakMinutes", PersonalDataValue.WholeNumber(row.ComputableBreakMinutes)),
            ("nonComputableBreakMinutes", PersonalDataValue.WholeNumber(row.NonComputableBreakMinutes)),
            ("earlyArrivalExcludedMinutes", PersonalDataValue.WholeNumber(row.EarlyArrivalExcludedMinutes)),
            ("effectiveMinutes", PersonalDataValue.WholeNumber(row.EffectiveMinutes)),
            ("provisionalMinutes", PersonalDataValue.WholeNumber(row.ProvisionalMinutes)),
            ("disputedMinutes", PersonalDataValue.WholeNumber(row.DisputedMinutes)),
            ("isOpen", PersonalDataValue.Boolean(row.IsOpen)),
            ("isIncomplete", PersonalDataValue.Boolean(row.IsIncomplete)),
            ("isProvisional", PersonalDataValue.Boolean(row.IsProvisional)),
            ("isCorrected", PersonalDataValue.Boolean(row.IsCorrected)),
            ("isDisputed", PersonalDataValue.Boolean(row.IsDisputed)),
            ("isPostClose", PersonalDataValue.Boolean(row.IsPostClose)),
            ("noAgreement", row.NoAgreement is { } noAgreement ? PersonalDataValue.Boolean(noAgreement) : PersonalDataValue.Null),
            ("workdayCount", PersonalDataValue.WholeNumber(row.WorkdayCount)),
            ("missingPunchOpenCount", PersonalDataValue.WholeNumber(row.MissingPunchOpenCount)),
            ("punchCount", Number(row.PunchCount)),
            ("punchValidCount", Number(row.PunchValidCount)),
            ("punchUnderReviewCount", Number(row.PunchUnderReviewCount)),
            ("punchInitialUnderReviewCount", Number(row.PunchInitialUnderReviewCount)),
            ("punchInvalidatedCount", Number(row.PunchInvalidatedCount)),
            ("punchByCorrectionCount", Number(row.PunchByCorrectionCount))));
    }

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Number(int? value) => value is { } number ? PersonalDataValue.WholeNumber(number) : PersonalDataValue.Null;

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);
}
