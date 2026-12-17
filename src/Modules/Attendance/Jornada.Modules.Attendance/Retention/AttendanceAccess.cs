using System.Globalization;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using NodaTime;

namespace Jornada.Modules.Attendance.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>att</c> (BLK-F1-033 part 33i-1d-1; 08 §4.10: the access to the record of the workday
/// "Procede", with its folios and hashes): every column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: who created or changed a missing punch (<c>CreatedByUserId</c>, <c>UpdatedByUserId</c>: users of other people,
/// <see cref="DataCategory.Audit"/>, §2); the tenant and the id of the titular, which the package names; the version of the row (<c>RowVersion</c>). The
/// structure of the tenant around the titular (employer, work site, department, pay period, schedule, agreement) goes by its id only, as in part 33i-1c-1.
/// </para>
/// <para>
/// Each value is the stored one: the days as dates, the instants in UTC to the millisecond, the minutes and versions as whole numbers, the ids as ids,
/// and the segments, the split by date and the values of the calculation as their JSON text, which holds only the punches of the titular, by id, with
/// their type, instant and status, and the policies and legal parameters of the tenant (<c>WorkdayRecords</c>). Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class AttendanceAccess
{
    /// <summary>
    /// A calculated workday of the titular (06 ENT-WorkdayRecord), by its date and its place among the workdays of the date (<c>2027-07-15/1</c>; above 1,
    /// <c>DoubleShift</c>, RN-005): its classification, its expected and actual times, its minutes, its flags (RN-031) and what calculated it (RN-222).
    /// </summary>
    public static PersonalDataRecord Record(WorkdayRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord($"{DateId(row.WorkdayDate)}/{row.Ordinal.ToString(CultureInfo.InvariantCulture)}", Fields(
            ("workdayDate", Day(row.WorkdayDate)),
            ("ordinal", PersonalDataValue.WholeNumber(row.Ordinal)),
            ("employerId", PersonalDataValue.Id(row.EmployerId)),
            ("workSiteId", PersonalDataValue.Id(row.WorkSiteId)),
            ("departmentId", PersonalDataValue.Id(row.DepartmentId)),
            ("payPeriodId", PersonalDataValue.Id(row.PayPeriodId)),
            ("referenceTimeZone", PersonalDataValue.Text(row.ReferenceTimeZone)),
            ("workMode", PersonalDataValue.Text(row.WorkMode)),
            ("dayKind", PersonalDataValue.Text(row.DayKind)),
            ("isHoliday", PersonalDataValue.Boolean(row.IsHoliday)),
            ("isDesignatedToWork", PersonalDataValue.Boolean(row.IsDesignatedToWork)),
            ("workdayType", PersonalDataValue.Text(row.WorkdayType)),
            ("actualWorkdayType", PersonalDataValue.Text(row.ActualWorkdayType)),
            ("scheduleVersionId", PersonalDataValue.Id(row.ScheduleVersionId)),
            ("expectedStart", Utc(row.ExpectedStartUtc)),
            ("expectedEndOrdinary", Utc(row.ExpectedEndOrdinaryUtc)),
            ("firstClockIn", Utc(row.FirstClockInUtc)),
            ("lastClockOut", Utc(row.LastClockOutUtc)),
            ("scheduledMinutes", PersonalDataValue.WholeNumber(row.ScheduledMinutes)),
            ("grossMinutes", PersonalDataValue.WholeNumber(row.GrossMinutes)),
            ("computableBreakMinutes", PersonalDataValue.WholeNumber(row.ComputableBreakMinutes)),
            ("nonComputableBreakMinutes", PersonalDataValue.WholeNumber(row.NonComputableBreakMinutes)),
            ("earlyArrivalExcludedMinutes", PersonalDataValue.WholeNumber(row.EarlyArrivalExcludedMinutes)),
            ("effectiveMinutes", PersonalDataValue.WholeNumber(row.EffectiveMinutes)),
            ("provisionalMinutes", PersonalDataValue.WholeNumber(row.ProvisionalMinutes)),
            ("disputedMinutes", PersonalDataValue.WholeNumber(row.DisputedMinutes)),
            ("lateMinutes", PersonalDataValue.WholeNumber(row.LateMinutes)),
            ("earlyDepartureMinutes", PersonalDataValue.WholeNumber(row.EarlyDepartureMinutes)),
            ("permissionMinutes", PersonalDataValue.WholeNumber(row.PermissionMinutes)),
            ("absenceMinutes", PersonalDataValue.WholeNumber(row.AbsenceMinutes)),
            ("ordinaryMinutes", PersonalDataValue.WholeNumber(row.OrdinaryMinutes)),
            ("excessOverAgreedMinutes", PersonalDataValue.WholeNumber(row.ExcessOverAgreedMinutes)),
            ("excessOverLegalMinutes", PersonalDataValue.WholeNumber(row.ExcessOverLegalMinutes)),
            ("emergencyMinutes", PersonalDataValue.WholeNumber(row.EmergencyMinutes)),
            ("restDayWorkMinutes", PersonalDataValue.WholeNumber(row.RestDayWorkMinutes)),
            ("holidayWorkMinutes", PersonalDataValue.WholeNumber(row.HolidayWorkMinutes)),
            ("isSundayWork", PersonalDataValue.Boolean(row.IsSundayWork)),
            ("isOpen", PersonalDataValue.Boolean(row.IsOpen)),
            ("openUntil", Utc(row.OpenUntilUtc)),
            ("isIncomplete", PersonalDataValue.Boolean(row.IsIncomplete)),
            ("isProvisional", PersonalDataValue.Boolean(row.IsProvisional)),
            ("isCorrected", PersonalDataValue.Boolean(row.IsCorrected)),
            ("isDisputed", PersonalDataValue.Boolean(row.IsDisputed)),
            ("isPostClose", PersonalDataValue.Boolean(row.IsPostClose)),
            ("hasNoAgreement", PersonalDataValue.Boolean(row.HasNoAgreement)),
            ("isExempt", PersonalDataValue.Boolean(row.IsExempt)),
            ("agreementVersionId", PersonalDataValue.Id(row.AgreementVersionId)),
            ("lateArrivalNoticeId", PersonalDataValue.Id(row.LateArrivalNoticeId)),
            ("segments", PersonalDataValue.Text(row.SegmentsJson)),
            ("calendarSplit", PersonalDataValue.Text(row.CalendarSplitJson)),
            ("policyVersions", PersonalDataValue.Text(row.PolicyVersionsJson)),
            ("calculationVersion", PersonalDataValue.WholeNumber(row.CalculationVersion)),
            ("ruleSetVersion", PersonalDataValue.Text(row.RuleSetVersion)),
            ("revision", PersonalDataValue.WholeNumber(row.Revision)),
            ("lastRecalcReason", PersonalDataValue.Text(row.LastRecalcReason)),
            ("calculatedAt", Utc(row.CalculatedAtUtc))));
    }

    /// <summary>
    /// A missing punch of the titular (06 ENT-MissingPunch, RN-025): the date, the type that is missing, when it was detected and escalated, its status and
    /// its occurrence (the key of its escalation notice).
    /// </summary>
    public static PersonalDataRecord Record(MissingPunchRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("workdayDate", Day(row.WorkdayDate)),
            ("missingType", PersonalDataValue.Text(row.MissingType)),
            ("detectedAt", Utc(row.DetectedAtUtc)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("escalatedAt", Utc(row.EscalatedAtUtc)),
            ("occurrenceId", PersonalDataValue.Id(row.OccurrenceId)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    private static string DateId(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Day(DateOnly day) => PersonalDataValue.Date(LocalDate.FromDateOnly(day));
}
