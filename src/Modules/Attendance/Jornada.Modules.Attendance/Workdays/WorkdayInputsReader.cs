using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>What the engine calculates the workdays of a date with (BLK-F1-017 part 17a-3): its inputs and the values in force on that date (RN-222).</summary>
/// <param name="Inputs">The punches of the worker around the date, the days around them and the instant of the calculation.</param>
/// <param name="RuleSet">The <c>Attendance</c> policies of the worker and the legal values, both in force on the date.</param>
internal sealed record WorkdayCalculationInputs(WorkdayInputs Inputs, WorkdayRuleSet RuleSet);

/// <summary>
/// Reads what the engine of BLK-F1-016 needs to calculate the workdays of a worker on a date, only through the contracts of the other modules (05 §3.4):
/// the days from Scheduling (<see cref="ISchedulingQueries"/>), the punches in force from TimeTracking (<see cref="ITimeTrackingQueries"/>), the policies
/// from Organization (<see cref="IOrganizationQueries.GetWorkdayPoliciesAsync"/>) and the legal values from the catalogue (<see cref="ILegalParameters"/>).
/// Reads only: the recalculation (17c) calculates and keeps the workdays of the date.
/// </summary>
internal sealed class WorkdayInputsReader(
    ISchedulingQueries scheduling, ITimeTrackingQueries timeTracking, IOrganizationQueries organization, ILegalParameters legal)
{
    /// <summary>
    /// The days read on each side of the date: the punches of <c>d−1..d+1</c>, where a workday of <c>d</c> can start and end (RN-024), and one more day on
    /// each side of them, which RN-004 looks at.
    /// </summary>
    private const int Reach = 2;

    /// <summary>
    /// The inputs and the values to calculate the workdays of <paramref name="employee"/> on <paramref name="date"/>; null when the worker is not placed on
    /// that date (no labour relation or no adscription in force), so the date has no workday of theirs to calculate.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="date">The date of the workdays (<c>WorkdayDate</c>).</param>
    /// <param name="asOf">The instant of the calculation (the engine has no clock).</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <exception cref="InvalidOperationException">The catalogue has no legal value the calculation needs in force on the date, or it is not a number.</exception>
    public async ValueTask<WorkdayCalculationInputs?> ReadAsync(EmployeeId employee, LocalDate date, Instant asOf, CancellationToken cancellationToken)
    {
        var policies = await organization.GetWorkdayPoliciesAsync(employee, date, cancellationToken).ConfigureAwait(false);
        if (policies is null)
        {
            return null;
        }

        var contexts = new List<DayContext?>(2 * Reach + 1);
        for (var offset = -Reach; offset <= Reach; offset++)
        {
            contexts.Add(await scheduling.GetDayContextAsync(employee, date.PlusDays(offset), cancellationToken).ConfigureAwait(false));
        }

        if (contexts[Reach] is null)
        {
            return null;
        }

        var days = Days(contexts);
        var punches = await timeTracking.GetPunchesInForceAsync(employee, PunchInterval(days), cancellationToken).ConfigureAwait(false);
        var ruleSet = await RuleSetAsync(policies, date, cancellationToken).ConfigureAwait(false);
        return new WorkdayCalculationInputs(new WorkdayInputs([.. punches.Select(Punch)], days, asOf), ruleSet);
    }

    /// <summary>
    /// The days of the engine. A day on which the worker is not placed (before their hire or after their termination) only borders the others: it takes
    /// the zone of the nearest day of the date and has no schedule.
    /// </summary>
    private static WorkdayDay[] Days(List<DayContext?> contexts)
    {
        var days = new WorkdayDay[contexts.Count];
        days[Reach] = Day(contexts[Reach]!);
        for (var index = Reach - 1; index >= 0; index--)
        {
            days[index] = contexts[index] is { } context ? Day(context) : Bordering(days[index + 1].Date.PlusDays(-1), days[index + 1].Zone);
        }

        for (var index = Reach + 1; index < contexts.Count; index++)
        {
            days[index] = contexts[index] is { } context ? Day(context) : Bordering(days[index - 1].Date.PlusDays(1), days[index - 1].Zone);
        }

        return days;
    }

    /// <summary>
    /// A day of the context of Scheduling. <c>SUPUESTO:</c> until their blocks exist, nobody is under 16 (BLK-F2-003), exempt (RN-241: subject by default;
    /// the exemptions of the tenant are not kept yet) or has an accepted agreement (BLK-F1-020, so every workday carries <c>NoAgreement</c>, RN-168), and no
    /// overtime is authorized beforehand (BLK-F2-011).
    /// </summary>
    private static WorkdayDay Day(DayContext context)
    {
        var scheduled = context.Schedule.Scheduled;
        return new WorkdayDay(
            context.Date,
            JornadaTzdb.Provider[context.ReferenceZone.TimeZone],
            scheduled,
            [.. (scheduled?.Breaks ?? []).Select(Break)],
            context.Schedule.Kind,
            context.Schedule.IsHoliday,
            context.Schedule.DesignatedToWork,
            context.Schedule.Assignment?.VersionId,
            context.WorkMode.Mode,
            UnderSixteen: false,
            Exempt: false,
            HasAgreement: false,
            PreauthorizedOvertime: []);
    }

    private static WorkdayDay Bordering(LocalDate date, DateTimeZone zone) =>
        new(date, zone, null, [], DayKind.NonWorkingDay, false, false, null, DayMode.OnSite, false, false, false, []);

    /// <summary>
    /// The instants of the punches to read: from the start of <c>d−1</c> to the end of <c>d+1</c>, each in the zone of its day, narrowed where a change of
    /// zone makes a day overlap the next one, so that every punch read falls on <c>d−1..d+1</c> and the days read cover the day before and the day after
    /// it (RN-004, <see cref="WorkdayCalendar.DayOf"/>).
    /// </summary>
    private static Interval PunchInterval(WorkdayDay[] days)
    {
        static Instant StartOf(WorkdayDay day) => day.Date.AtStartOfDayInZone(day.Zone).ToInstant();
        static Instant EndOf(WorkdayDay day) => day.Date.PlusDays(1).AtStartOfDayInZone(day.Zone).ToInstant();
        return new Interval(Instant.Max(StartOf(days[1]), EndOf(days[0])), Instant.Min(EndOf(days[^2]), StartOf(days[^1])));
    }

    /// <summary>
    /// The values in force on the date (RN-222): the policies of the worker and the legal values of the catalogue. <c>SUPUESTO:</c> no lower daily limit of
    /// the company (RN-046, level M), because 03 §12.3 has no key for it.
    /// </summary>
    private async Task<WorkdayRuleSet> RuleSetAsync(WorkdayPolicies policies, LocalDate date, CancellationToken cancellationToken)
    {
        async Task<LegalParameterValue> Value(string key) =>
            await legal.GetAsync(key, date, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The catalogue has no {key} in force on {date:yyyy-MM-dd}: the workdays of that date cannot be calculated.");

        return new WorkdayRuleSet(
            new WorkdayGroupingRules(policies.AssociationWindow, policies.MergeGap, policies.MissingClockOutGrace, policies.OpenWorkdayMax, policies.DuplicateWindow),
            new WorkedTimeRules(policies.BreakOverrunGrace, policies.EarlyArrivalCounts),
            NightWindow.FromParameter((await Value(LegalParameterKeys.ShiftWindowNight).ConfigureAwait(false)).Value),
            Hours(await Value(LegalParameterKeys.MixedNightThresholdHours).ConfigureAwait(false)),
            Hours(await Value(LegalParameterKeys.DailyMaxHoursDay).ConfigureAwait(false)),
            Hours(await Value(LegalParameterKeys.DailyMaxHoursNight).ConfigureAwait(false)),
            Hours(await Value(LegalParameterKeys.DailyMaxHoursMixed).ConfigureAwait(false)),
            Hours(await Value(LegalParameterKeys.MinorsUnder16DailyMaxHours).ConfigureAwait(false)),
            CompanyDailyMax: null);
    }

    /// <summary>A number of hours of the catalogue (7.5 for a mixed workday) as a duration to the second, as Scheduling reads it.</summary>
    private static Duration Hours(LegalParameterValue value) =>
        Duration.FromSeconds((long)decimal.Round(
            (value.AsDecimal() ?? throw new InvalidOperationException($"The legal parameter {value.Key} has no value: the catalogue is wrong.")) * 3_600m));

    private static PlannedBreak Break(ScheduledBreakOfDay scheduled) =>
        new(Kind(scheduled.Type), scheduled.Window, scheduled.Expected, scheduled.PunchRequired, scheduled.Computable);

    private static WorkdayPunch Punch(PunchInForce punch) =>
        new(punch.PunchId, punch.Type, punch.At, punch.ReceivedAt, punch.Status, punch.Corrected, punch.Disputed, punch.BreakType is { } type ? Kind(type) : null);

    private static BreakKind Kind(BreakTypeCode type) => type switch
    {
        BreakTypeCode.Meal => BreakKind.Meal,
        BreakTypeCode.Rest => BreakKind.Rest,
        BreakTypeCode.Personal => BreakKind.Personal,
        BreakTypeCode.Lactation => BreakKind.Lactation,
        BreakTypeCode.UncountedTravel => BreakKind.UncountedTravel,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "A type of break of a schedule without a kind in the engine."),
    };

    private static BreakKind Kind(PunchBreakTypeCode type) => type switch
    {
        PunchBreakTypeCode.Meal => BreakKind.Meal,
        PunchBreakTypeCode.Rest => BreakKind.Rest,
        PunchBreakTypeCode.Personal => BreakKind.Personal,
        PunchBreakTypeCode.Lactation => BreakKind.Lactation,
        PunchBreakTypeCode.UncountedTravel => BreakKind.UncountedTravel,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "A type of break of a punch without a kind in the engine."),
    };
}
