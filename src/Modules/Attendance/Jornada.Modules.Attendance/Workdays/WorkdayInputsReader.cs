using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// What the engine calculates the workdays of a date with (BLK-F1-017 part 17a-3): its inputs and the values in force on that date (RN-222); and what the
/// recalculation keeps with them (part 17c-1): where the worker is on the date and the values it used.
/// </summary>
/// <param name="Inputs">The punches of the worker around the date, the days around them and the instant of the calculation.</param>
/// <param name="RuleSet">The <c>Attendance</c> policies of the worker and the legal values, both in force on the date.</param>
/// <param name="Placement">The structure of the worker in force on the date (the dimensions of 06 ENT-WorkdayRecord).</param>
/// <param name="Sources">The values <paramref name="RuleSet"/> was made of, as they were read (RN-222: a result keeps the versions it used).</param>
internal sealed record WorkdayCalculationInputs(WorkdayInputs Inputs, WorkdayRuleSet RuleSet, WorkdayPlacement Placement, WorkdayRuleSetSources Sources);

/// <summary>The structure of a worker in force on a date: the dimensions of a calculated workday (06 ENT-WorkdayRecord).</summary>
/// <param name="EmployerId">The employer of their labour relation.</param>
/// <param name="WorkSiteId">The work site of their adscription.</param>
/// <param name="DepartmentId">The department of their adscription; null without one.</param>
internal sealed record WorkdayPlacement(Guid EmployerId, Guid WorkSiteId, Guid? DepartmentId);

/// <summary>The values a <see cref="WorkdayRuleSet"/> was made of, as they were read.</summary>
/// <param name="Policies">The <c>Attendance</c> policies of the worker on the date.</param>
/// <param name="Legal">The versions of the legal parameters in force on the date, in the order of their keys.</param>
internal sealed record WorkdayRuleSetSources(WorkdayPolicies Policies, IReadOnlyList<LegalParameterValue> Legal);

/// <summary>
/// Reads what the engine of BLK-F1-016 needs to calculate the workdays of a worker on a date, only through the contracts of the other modules (05 §3.4):
/// the days from Scheduling (<see cref="ISchedulingQueries"/>), the punches in force from TimeTracking (<see cref="ITimeTrackingQueries"/>), the policies
/// and the structure of the worker from Organization (<see cref="IOrganizationQueries.GetWorkdayPoliciesAsync"/>,
/// <see cref="IOrganizationQueries.GetEmployeePlacementsAsync"/>) with whether they are under 16 or 18 on each day (<see cref="IMinorWorkers"/>, BLK-F2-003
/// part 3i), the legal values from the catalogue (<see cref="ILegalParameters"/>) and the acceptances of the agreement of register from Compliance
/// (<see cref="IComplianceQueries"/>, BLK-F1-020 part 20h).
/// Reads only: the recalculation (<see cref="RecalculateWorkdayHandler"/>) calculates and keeps the workdays of the date.
/// </summary>
internal sealed class WorkdayInputsReader(
    ISchedulingQueries scheduling,
    ITimeTrackingQueries timeTracking,
    IOrganizationQueries organization,
    IMinorWorkers minors,
    ILegalParameters legal,
    IComplianceQueries compliance)
{
    /// <summary>
    /// The days read on each side of the date: the punches of <c>d−2..d+2</c> (those of <c>d−1..d+1</c>, where a workday of <c>d</c> can start and end,
    /// RN-024, and one more day on each side, so that the workday of each of them is read whole and a workday that a correction moves to a date it leaves
    /// is seen as such, BLK-F1-019 part 19e-3), and one more day on each side of them, which RN-004 looks at.
    /// </summary>
    private const int Reach = 3;

    /// <summary>The keys of the legal values the calculation reads, in order.</summary>
    private static readonly string[] LegalKeys =
    [
        LegalParameterKeys.DailyMaxHoursDay, LegalParameterKeys.DailyMaxHoursMixed, LegalParameterKeys.DailyMaxHoursNight,
        LegalParameterKeys.MinorsUnder16DailyMaxHours, LegalParameterKeys.MixedNightThresholdHours, LegalParameterKeys.ShiftWindowNight,
    ];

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

        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
        if (placements?.EmploymentOn(date) is not { } employment || placements.AdscriptionOn(date) is not { } adscription)
        {
            return null;
        }

        var agreements = await AgreementsAsync(employee, contexts, placements, cancellationToken).ConfigureAwait(false);
        var minor = (await minors.ListAsync(WorkerReach.Employee, employee.Value, new DateInterval(date.PlusDays(-Reach), date.PlusDays(Reach)), cancellationToken)
                .ConfigureAwait(false))
            .SingleOrDefault();
        var days = Days(contexts, agreements, minor);
        var punches = await timeTracking.GetPunchesInForceAsync(employee, PunchInterval(days), cancellationToken).ConfigureAwait(false);
        var legalValues = new List<LegalParameterValue>(LegalKeys.Length);
        foreach (var key in LegalKeys)
        {
            legalValues.Add(await legal.GetAsync(key, date, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The catalogue has no {key} in force on {date:yyyy-MM-dd}: the workdays of that date cannot be calculated."));
        }

        return new WorkdayCalculationInputs(
            new WorkdayInputs([.. punches.Select(Punch)], days, asOf),
            RuleSet(policies, legalValues.ToDictionary(static value => value.Key, StringComparer.Ordinal)),
            new WorkdayPlacement(employment.EmployerId, adscription.WorkSiteId, adscription.DepartmentId),
            new WorkdayRuleSetSources(policies, legalValues));
    }

    /// <summary>
    /// The days of the engine. A day on which the worker is not placed (before their hire or after their termination) only borders the others: it takes
    /// the zone of the nearest day of the date and has no schedule.
    /// </summary>
    private static WorkdayDay[] Days(List<DayContext?> contexts, AgreementAcceptanceHistory[] agreements, MinorWorker? minor)
    {
        var days = new WorkdayDay[contexts.Count];
        days[Reach] = Day(contexts[Reach]!, agreements[Reach], minor);
        for (var index = Reach - 1; index >= 0; index--)
        {
            days[index] = contexts[index] is { } context
                ? Day(context, agreements[index], minor)
                : Bordering(days[index + 1].Date.PlusDays(-1), days[index + 1].Zone);
        }

        for (var index = Reach + 1; index < contexts.Count; index++)
        {
            days[index] = contexts[index] is { } context
                ? Day(context, agreements[index], minor)
                : Bordering(days[index - 1].Date.PlusDays(1), days[index - 1].Zone);
        }

        return days;
    }

    /// <summary>
    /// The acceptances of the agreement of register of each day read (RN-168): those of the agreement of the employer of the labour relation in force on
    /// it, read once per employer (a worker who changes employer within the days read has two); none on a day where the worker is not placed.
    /// </summary>
    private async ValueTask<AgreementAcceptanceHistory[]> AgreementsAsync(
        EmployeeId employee, List<DayContext?> contexts, EmployeePlacements placements, CancellationToken cancellationToken)
    {
        var byEmployer = new Dictionary<Guid, AgreementAcceptanceHistory>();
        var agreements = new AgreementAcceptanceHistory[contexts.Count];
        for (var index = 0; index < contexts.Count; index++)
        {
            if (contexts[index] is not { } context || placements.EmploymentOn(context.Date) is not { } employment)
            {
                agreements[index] = AgreementAcceptanceHistory.None;
                continue;
            }

            if (!byEmployer.TryGetValue(employment.EmployerId, out var history))
            {
                history = await compliance.GetAgreementAcceptancesAsync(employee, employment.EmployerId, cancellationToken).ConfigureAwait(false);
                byEmployer.Add(employment.EmployerId, history);
            }

            agreements[index] = history;
        }

        return agreements;
    }

    /// <summary>
    /// A day of the context of Scheduling, with the acceptances of the agreement of its employer and whether the worker is under 16 or 18 on its date (RN-051,
    /// from Organization; BLK-F2-003 part 3i). <c>SUPUESTO:</c> until their blocks exist, nobody is exempt (RN-241: subject by default; the exemptions of the
    /// tenant are not kept yet), and no overtime is authorized beforehand (BLK-F2-011).
    /// </summary>
    private static WorkdayDay Day(DayContext context, AgreementAcceptanceHistory agreement, MinorWorker? minor)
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
            context.Schedule.VersionId,
            context.WorkMode.Mode,
            UnderSixteen: minor?.IsUnder16(context.Date) == true,
            UnderEighteen: minor?.IsUnder18(context.Date) == true,
            Exempt: false,
            Agreement: agreement,
            PreauthorizedOvertime: []);
    }

    private static WorkdayDay Bordering(LocalDate date, DateTimeZone zone) =>
        new(date, zone, null, [], DayKind.NonWorkingDay, false, false, null, DayMode.OnSite, false, false, false, AgreementAcceptanceHistory.None, []);

    /// <summary>
    /// The instants of the punches to read: from the start of <c>d−2</c> to the end of <c>d+2</c>, each in the zone of its day, narrowed where a change of
    /// zone makes a day overlap the next one, so that every punch read falls on <c>d−2..d+2</c> and the days read cover the day before and the day after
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
    private static WorkdayRuleSet RuleSet(WorkdayPolicies policies, Dictionary<string, LegalParameterValue> legal) =>
        new(
            new WorkdayGroupingRules(policies.AssociationWindow, policies.MergeGap, policies.MissingClockOutGrace, policies.OpenWorkdayMax, policies.DuplicateWindow),
            new WorkedTimeRules(policies.BreakOverrunGrace, policies.EarlyArrivalCounts),
            NightWindow.FromParameter(legal[LegalParameterKeys.ShiftWindowNight].Value),
            Hours(legal[LegalParameterKeys.MixedNightThresholdHours]),
            Hours(legal[LegalParameterKeys.DailyMaxHoursDay]),
            Hours(legal[LegalParameterKeys.DailyMaxHoursNight]),
            Hours(legal[LegalParameterKeys.DailyMaxHoursMixed]),
            Hours(legal[LegalParameterKeys.MinorsUnder16DailyMaxHours]),
            CompanyDailyMax: null);

    /// <summary>A number of hours of the catalogue (7.5 for a mixed workday) as a duration to the second, as Scheduling reads it.</summary>
    private static Duration Hours(LegalParameterValue value) =>
        Duration.FromSeconds((long)decimal.Round(
            (value.AsDecimal() ?? throw new InvalidOperationException($"The legal parameter {value.Key} has no value: the catalogue is wrong.")) * 3_600m));

    private static PlannedBreak Break(ScheduledBreakOfDay scheduled) =>
        new(Kind(scheduled.Type), scheduled.Window, scheduled.Expected, scheduled.PunchRequired, scheduled.Computable);

    private static WorkdayPunch Punch(PunchInForce punch) =>
        new(
            punch.PunchId,
            punch.Type,
            punch.At,
            punch.ReceivedAt,
            punch.Status,
            punch.Corrected,
            punch.Disputed,
            punch.BreakType is { } type ? Kind(type) : null,
            punch.WorkdayDate);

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
