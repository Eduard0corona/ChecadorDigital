using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Persistence;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>
/// The daily fact of a worker from the attendance of its date (06 ENT-DailyEmployeeFact, 04 §2.2; BLK-F1-017 part 17f-2): a pure projection that rewrites
/// every measure of the core and touches neither the key nor the versions of the row.
/// </summary>
/// <remarks>
/// The structure, the calendar, the mode and <c>S_d</c> are the ones of the date. The minutes are the sum of its workdays and each flag of RN-031 is set when
/// some workday has it. The classification and the versions of the calculation are the ones of its first workday (<c>Ordinal</c> 1), the one that takes the
/// shift of the date (RN-004); without workdays they are null.
/// </remarks>
internal static class DailyFactProjection
{
    /// <summary>Writes into <paramref name="fact"/> the measures of <paramref name="day"/>.</summary>
    /// <param name="fact">The row, new or the one of the date.</param>
    /// <param name="day">The attendance of the date of the row.</param>
    public static void Apply(DailyEmployeeFact fact, AttendanceDay day)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentNullException.ThrowIfNull(day);

        var workdays = day.Workdays;
        var first = workdays.Count > 0 ? workdays[0] : null;
        var flags = workdays.Aggregate(WorkdayStates.None, static (all, workday) => all | workday.Flags);

        fact.EmployerId = day.EmployerId;
        fact.WorkSiteId = day.WorkSiteId;
        fact.DepartmentId = day.DepartmentId;
        fact.DayKind = day.DayKind;
        fact.IsHoliday = day.IsHoliday;
        fact.DesignatedToWork = day.DesignatedToWork;
        fact.ReferenceTimeZone = day.ReferenceTimeZone;
        fact.EffectiveWorkMode = day.WorkMode;
        fact.ScheduledMinutes = day.ScheduledMinutes;

        fact.CalculationVersion = first?.CalculationVersion;
        fact.RuleSetVersion = first?.RuleSetVersion;
        fact.WorkdayType = first?.WorkdayType;
        fact.ActualWorkdayType = first?.ActualWorkdayType;

        fact.GrossMinutes = workdays.Sum(static workday => workday.GrossMinutes);
        fact.ComputableBreakMinutes = workdays.Sum(static workday => workday.ComputableBreakMinutes);
        fact.NonComputableBreakMinutes = workdays.Sum(static workday => workday.NonComputableBreakMinutes);
        fact.EarlyArrivalExcludedMinutes = workdays.Sum(static workday => workday.EarlyArrivalExcludedMinutes);
        fact.EffectiveMinutes = workdays.Sum(static workday => workday.EffectiveMinutes);
        fact.ProvisionalMinutes = workdays.Sum(static workday => workday.ProvisionalMinutes);
        fact.DisputedMinutes = workdays.Sum(static workday => workday.DisputedMinutes);

        fact.IsOpen = flags.HasFlag(WorkdayStates.Open);
        fact.IsIncomplete = flags.HasFlag(WorkdayStates.Incomplete);
        fact.IsProvisional = flags.HasFlag(WorkdayStates.Provisional);
        fact.IsCorrected = flags.HasFlag(WorkdayStates.Corrected);
        fact.IsDisputed = flags.HasFlag(WorkdayStates.Disputed);
        fact.IsPostClose = flags.HasFlag(WorkdayStates.PostClose);
        fact.WorkdayCount = workdays.Count;
        fact.MissingPunchOpenCount = day.OpenMissingPunches;
    }
}
