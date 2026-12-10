using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>
/// The daily fact of a worker from the attendance of its date (06 ENT-DailyEmployeeFact, 04 §2.2; BLK-F1-017 part 17f-2) and from the punches of the date
/// by their status (BLK-F1-032 part 32b-3): a pure projection that rewrites every measure and touches neither the key nor the versions of the row.
/// </summary>
/// <remarks>
/// <para>
/// The structure, the manager, the calendar, the schedule, the mode, <c>S_d</c> and the standing before the agreement are the ones of the date. The minutes
/// are the sum of its workdays and each flag of RN-031 is set when some workday has it (<c>NoAgreement</c> included). The classification and the versions
/// of the calculation are the ones of its first workday (<c>Ordinal</c> 1), the one that takes the shift of the date (RN-004); without workdays they are
/// null.
/// </para>
/// <para>
/// A value without a source is null, never 0 (S2): the expected start, its minute and the tolerance of a date that schedules no hours, the manager of a
/// worker without one, the version of an agreement never accepted, and the punches of a date that TimeTracking did not count.
/// </para>
/// </remarks>
internal static class DailyFactProjection
{
    /// <summary>Writes into <paramref name="fact"/> the measures of <paramref name="day"/> and <paramref name="punches"/>.</summary>
    /// <param name="fact">The row, new or the one of the date.</param>
    /// <param name="day">The attendance of the date of the row.</param>
    /// <param name="punches">The punches of the date by their status (<see cref="ITimeTrackingQueries.CountPunchesByDateAsync"/>); null without them.</param>
    public static void Apply(DailyEmployeeFact fact, AttendanceDay day, PunchCounts? punches)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentNullException.ThrowIfNull(day);

        var workdays = day.Workdays;
        var first = workdays.Count > 0 ? workdays[0] : null;
        var flags = workdays.Aggregate(WorkdayStates.None, static (all, workday) => all | workday.Flags);

        fact.EmployerId = day.EmployerId;
        fact.WorkSiteId = day.WorkSiteId;
        fact.DepartmentId = day.DepartmentId;
        fact.ManagerEmployeeId = day.Manager;
        fact.DayKind = day.DayKind;
        fact.IsHoliday = day.IsHoliday;
        fact.DesignatedToWork = day.DesignatedToWork;
        fact.ReferenceTimeZone = day.ReferenceTimeZone;
        fact.EffectiveWorkMode = day.WorkMode;
        fact.ScheduledMinutes = day.ScheduledMinutes;

        fact.ScheduleKind = day.ScheduleKind;
        fact.ScheduleTemplateId = day.ScheduleTemplateId;
        fact.ShiftStartLocalMinute = day.ShiftStartLocalMinute;
        fact.ExpectedStartUtc = day.ExpectedStart is { } start ? DailyFactWriter.Utc(start) : null;
        fact.ExpectedStartLocalMinute = day.ExpectedStart is { } expected ? LocalMinute(expected, day.ReferenceTimeZone) : null;
        fact.RegistrationGraceMinutes = day.RegistrationGraceMinutes;
        fact.AgreementStatus = day.AgreementStatus;
        fact.AgreementVersion = day.AgreementVersion;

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
        fact.NoAgreement = flags.HasFlag(WorkdayStates.NoAgreement);
        fact.WorkdayCount = workdays.Count;
        fact.MissingPunchOpenCount = day.OpenMissingPunches;

        fact.PunchCount = punches?.Total;
        fact.PunchValidCount = punches?.Valid;
        fact.PunchUnderReviewCount = punches?.UnderReview;
        fact.PunchInitialUnderReviewCount = punches?.InitialUnderReview;
        fact.PunchInvalidatedCount = punches?.Invalidated;
        fact.PunchByCorrectionCount = punches?.ByCorrection;
    }

    /// <summary>The ids of the punches the calculation put on the date (<see cref="CalculatedWorkday.Punches"/>), each once.</summary>
    /// <param name="day">The attendance of the date.</param>
    public static IReadOnlyCollection<Guid> PunchesOf(AttendanceDay day)
    {
        ArgumentNullException.ThrowIfNull(day);
        return [.. day.Workdays.SelectMany(static workday => workday.Punches).Distinct()];
    }

    /// <summary>
    /// The minute of the day of <paramref name="instant"/> in the zone named <paramref name="timeZone"/>, the one Attendance resolved the date with (so
    /// the database of zones knows it).
    /// </summary>
    private static int LocalMinute(Instant instant, string timeZone)
    {
        var time = instant.InZone(JornadaTzdb.Provider[timeZone]).TimeOfDay;
        return (time.Hour * 60) + time.Minute;
    }
}
