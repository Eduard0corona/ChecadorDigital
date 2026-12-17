using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Scheduling.Schedules;

/// <summary>
/// The refusal of a change of schedule that programs for a worker under 18 what art. 177 and 178 forbid (BLK-F2-003 part 3i; RN-047, last row; RN-051;
/// TST-015, the part of programming): an assignment, a version of a template and a change of shift. The workers come from Organization
/// (<see cref="IMinorWorkers"/>), their days from the effective schedule with the change (<see cref="EffectiveSchedules"/>), and the decision from
/// <see cref="MinorProgramming.Decide"/>, which always blocks: <c>acceptWarnings</c> never lets it through (level F). The refusal is a 422
/// <c>ScheduleViolatesLaw</c> (07 §1.3) that names the rules, never the worker, their dates or the days (08 §3: whether a worker is a minor is personal
/// data).
/// <list type="bullet">
/// <item><c>SUPUESTO</c> 77 of the block: the days evaluated are those of RN-047, from the first day the change governs to 60 days after the later of today
/// and that day (<see cref="ScheduleRules.Horizon"/>), before the end of an assignment and only while the worker is under 18, widened to whole weeks of
/// <c>week_start_day</c> (and the day after, which a night shift may reach) so that the weekly maximum adds every day of them; at most a year back from
/// the last one (<see cref="EffectiveSchedules.MaxDays"/>), and from the first day the catalogue covers.</item>
/// <item><c>SUPUESTO</c> 78: an assignment to a group, a team, a work site, an employer or the whole tenant reaches each minor who belongs to it on a day
/// evaluated (<see cref="IMinorWorkers.ListAsync"/>); a version reaches the minors of every assignment of its template in force on a day evaluated. The
/// effective days then say on which days the change wins (RN-040: a more specific assignment, or a change of shift, keeps its days).</item>
/// <item>The changes are checked after they are written, in the transaction of the command, so that the effective schedule reads them as it will once
/// saved; a refusal rolls the transaction back (05 §3.5) and nothing is kept.</item>
/// </list>
/// </summary>
internal sealed class MinorChecks(SchedulingDbContext context, EffectiveSchedules schedules, IMinorWorkers minors, ILegalParameters legal)
{
    /// <summary>The legal values read for each range of days, so that the minors of one change read them once.</summary>
    private readonly Dictionary<(LocalDate First, LocalDate Last), IReadOnlyList<MinorLimits>?> _periods = [];

    /// <summary>The refusal of an assignment already written in the transaction, or null when it programs nothing forbidden for a minor it reaches.</summary>
    /// <param name="assignment">The assignment.</param>
    /// <param name="today">Today (<see cref="ScheduleRules.Today"/>).</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public async Task<Error?> AssignmentAsync(ScheduleAssignment assignment, LocalDate today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        var from = LocalDate.FromDateOnly(assignment.ValidFrom);
        var until = Until(from, today, assignment.ValidTo);
        var reached = await minors.ListAsync(Reach(assignment.TargetType), assignment.TargetId, new DateInterval(from, until), cancellationToken)
            .ConfigureAwait(false);
        return await RefusalAsync(reached, from, until, day => day.Override is null && day.Schedule?.AssignmentId == assignment.Id, "validFrom", cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The refusal of a version already written in the transaction, or null when it programs nothing forbidden for a minor that an assignment of its template
    /// reaches on the days it governs.
    /// </summary>
    /// <param name="scheduleId">The template.</param>
    /// <param name="versionId">The new version.</param>
    /// <param name="validFrom">Its first day.</param>
    /// <param name="today">Today (<see cref="ScheduleRules.Today"/>).</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public async Task<Error?> VersionAsync(Guid scheduleId, Guid versionId, LocalDate validFrom, LocalDate today, CancellationToken cancellationToken)
    {
        var until = Until(validFrom, today, null);
        var (from, to) = (validFrom.ToDateOnly(), until.ToDateOnly());
        var assignments = await context.ScheduleAssignments.AsNoTracking()
            .Where(row => row.WorkScheduleId == scheduleId && row.ValidFrom <= to && (row.ValidTo == null || row.ValidTo > from))
            .OrderBy(static row => row.Id)
            .Select(static row => new { row.TargetType, row.TargetId, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<EmployeeId, MinorWorker> reached = [];
        foreach (var assignment in assignments)
        {
            var first = LocalDate.Max(validFrom, LocalDate.FromDateOnly(assignment.ValidFrom));
            var last = assignment.ValidTo is { } end ? LocalDate.Min(until, LocalDate.FromDateOnly(end).PlusDays(-1)) : until;
            foreach (var minor in await minors.ListAsync(Reach(assignment.TargetType), assignment.TargetId, new DateInterval(first, last), cancellationToken)
                         .ConfigureAwait(false))
            {
                // The day a worker turns 16 comes only while it is ahead of the first date asked: an answer that has it wins.
                reached[minor.Employee] = reached.TryGetValue(minor.Employee, out var known) && known.Age16Date is not null ? known : minor;
            }
        }

        return await RefusalAsync(
                [.. reached.Values.OrderBy(static minor => minor.Employee.Value)],
                validFrom,
                until,
                day => day.Override is null && day.Schedule?.VersionId == versionId,
                "validFrom",
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The refusal of a change of shift of a minor on <paramref name="changed"/>'s date, or null: the days around it with the change (<see cref="EffectiveDays.Override"/>,
    /// not yet written), the week of the day whole within them.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="first">The first day read around the change.</param>
    /// <param name="last">The last day read around it.</param>
    /// <param name="days">The effective days of the worker from <paramref name="first"/> to <paramref name="last"/>, without the change.</param>
    /// <param name="changed">The day with the change.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public async Task<Error?> OverrideAsync(
        EmployeeId employee, LocalDate first, LocalDate last, IReadOnlyList<EffectiveDay> days, EffectiveDay changed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(changed);
        if ((await minors.ListAsync(WorkerReach.Employee, employee.Value, new DateInterval(first, last), cancellationToken).ConfigureAwait(false))
            .SingleOrDefault() is not { } minor)
        {
            return null;
        }

        if (await PeriodsAsync(legal, first, last, cancellationToken).ConfigureAwait(false) is not { } periods)
        {
            return ScheduleRules.CatalogueGap("workdayDate");
        }

        List<EffectiveDay> after = [.. days.Select(day => day.Date == changed.Date ? changed : day)];
        var decision = MinorProgramming.Decide(Dates(minor), after, new HashSet<LocalDate> { changed.Date }, periods);
        return decision.IsBlocked ? Refusal(decision.Blocking) : null;
    }

    /// <summary>
    /// The legal values the rules of minors read (<see cref="MinorLimits"/>), one set per version of the catalogue in force from <paramref name="from"/> to
    /// <paramref name="until"/>, each from its first day: those of a schedule (<see cref="ScheduleRules.LimitsAsync"/>) and <see cref="LegalValues.MinorKeys"/>.
    /// Null when the catalogue lacks one of them on some day.
    /// </summary>
    /// <param name="legal">The catalogue.</param>
    /// <param name="from">The first day.</param>
    /// <param name="until">The last day.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public static async Task<IReadOnlyList<MinorLimits>?> PeriodsAsync(ILegalParameters legal, LocalDate from, LocalDate until, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(legal);
        List<MinorLimits> periods = [];
        for (var day = from; day <= until;)
        {
            if (await ScheduleRules.LimitsAsync(legal, day, cancellationToken).ConfigureAwait(false) is not { } limits)
            {
                return null;
            }

            var values = new Dictionary<string, LegalParameterValue>(StringComparer.Ordinal);
            foreach (var key in LegalValues.MinorKeys)
            {
                if (await legal.GetAsync(key, day, cancellationToken).ConfigureAwait(false) is not { } value)
                {
                    return null;
                }

                values[key] = value;
            }

            periods.Add(LegalValues.Minors(limits, values));

            // As ScheduleRules.PeriodsAsync: a set published later that opens inside them wins from its first day (RN-222).
            LocalDate? next = null;
            foreach (var key in ScheduleRules.LimitKeys.Concat(LegalValues.MinorKeys))
            {
                if (await legal.GetNextChangeAsync(key, day, cancellationToken).ConfigureAwait(false) is { } change && (next is not { } earliest || change < earliest))
                {
                    next = change;
                }
            }

            if (next is not { } following)
            {
                break;
            }

            day = following;
        }

        return periods;
    }

    /// <summary>
    /// The 422 of a change refused by the rules of minors (07 §1.3 <c>ScheduleViolatesLaw</c>): the rules it breaks, each once, in the order of the findings,
    /// without the worker, their dates or the days (08 §3).
    /// </summary>
    /// <param name="blocking">The findings that block (<see cref="ScheduleDecision.Blocking"/>).</param>
    public static Error Refusal(IReadOnlyList<ScheduleWarning> blocking)
    {
        ArgumentNullException.ThrowIfNull(blocking);
        var rules = blocking.Select(static finding => Rule(finding.Code)).Distinct(StringComparer.Ordinal);
        return Error.BusinessRule(
            ScheduleVocabulary.ScheduleViolatesLaw,
            $"El horario programa a un trabajador menor de edad lo que la LFT le prohíbe: {string.Join("; ", rules)}. No se guardó: cambia el horario, sus fechas o "
            + "a quién se asigna.");
    }

    /// <summary>The last day evaluated (<see cref="ScheduleRules.Horizon"/>), before the end of an assignment (<c>[ValidFrom, ValidTo)</c>).</summary>
    private static LocalDate Until(LocalDate from, LocalDate today, DateOnly? validTo)
    {
        var until = ScheduleRules.Horizon(from, today);
        return validTo is { } end ? LocalDate.Max(from, LocalDate.Min(until, LocalDate.FromDateOnly(end).PlusDays(-1))) : until;
    }

    /// <summary>
    /// The refusal for the first of <paramref name="reached"/> for whom the change programs what the rules of minors forbid on a day it governs from
    /// <paramref name="from"/> to <paramref name="until"/> while they are under 18; null when it programs nothing of that for any.
    /// </summary>
    private async Task<Error?> RefusalAsync(
        IReadOnlyList<MinorWorker> reached, LocalDate from, LocalDate until, Func<EffectiveDay, bool> governs, string field, CancellationToken cancellationToken)
    {
        foreach (var minor in reached)
        {
            var end = Adult(minor) is { } adult ? LocalDate.Min(until, adult.PlusDays(-1)) : until;
            if (end < from)
            {
                continue;
            }

            if (await RangeAsync(from, end, cancellationToken).ConfigureAwait(false) is not { } range)
            {
                return ScheduleRules.CatalogueGap(field);
            }

            var days = await schedules.GetDaysAsync(minor.Employee, range.First, range.Last, null, cancellationToken).ConfigureAwait(false);
            var governed = days.Where(day => day.Date >= from && day.Date <= end && governs(day)).Select(static day => day.Date).ToHashSet();
            if (governed.Count == 0)
            {
                continue;
            }

            var decision = MinorProgramming.Decide(Dates(minor), days, governed, range.Periods);
            if (decision.IsBlocked)
            {
                return Refusal(decision.Blocking);
            }
        }

        return null;
    }

    /// <summary>
    /// The days read for the days from <paramref name="from"/> to <paramref name="until"/> (<c>SUPUESTO</c> 77): whole weeks of <c>week_start_day</c> and the
    /// day after the last one, at most <see cref="EffectiveSchedules.MaxDays"/> back from it; the first week from <paramref name="from"/> when the catalogue
    /// does not cover its first days. With the legal values over them, read once per range. Null when the catalogue lacks them.
    /// </summary>
    private async Task<(LocalDate First, LocalDate Last, IReadOnlyList<MinorLimits> Periods)?> RangeAsync(
        LocalDate from, LocalDate until, CancellationToken cancellationToken)
    {
        if (await legal.GetAsync(LegalParameterKeys.WeekStartDay, until, cancellationToken).ConfigureAwait(false) is not { } weekStartDay)
        {
            return null;
        }

        var weekStart = LegalValues.DayOfWeek(weekStartDay);
        var last = until.With(DateAdjusters.PreviousOrSame(weekStart)).PlusDays(7);
        var first = LocalDate.Max(from, last.PlusDays(-(EffectiveSchedules.MaxDays - 8))).With(DateAdjusters.PreviousOrSame(weekStart));
        foreach (var candidate in first < from ? [first, from] : new[] { first })
        {
            if (!_periods.TryGetValue((candidate, last), out var periods))
            {
                periods = await PeriodsAsync(legal, candidate, last, cancellationToken).ConfigureAwait(false);
                _periods[(candidate, last)] = periods;
            }

            if (periods is not null)
            {
                return (candidate, last, periods);
            }
        }

        return null;
    }

    /// <summary>The first day the worker is no longer under 18 (<see cref="MinorWorker.IsUnder18"/>), or null when the row lacks both dates.</summary>
    private static LocalDate? Adult(MinorWorker minor) =>
        minor.MajorityDate is { } eighteen && minor.Age16Date is { } sixteen ? LocalDate.Max(eighteen, sixteen) : minor.MajorityDate ?? minor.Age16Date;

    private static MinorDates Dates(MinorWorker minor) => new(minor.Age16Date, minor.MajorityDate);

    /// <summary>The level of Organization of a target of an assignment (the same names, 06 <c>CK_ScheduleAssignment_TargetType</c>).</summary>
    private static WorkerReach Reach(string targetType) =>
        Enum.TryParse<WorkerReach>(targetType, ignoreCase: false, out var reach) && Enum.IsDefined(reach)
            ? reach
            : throw new InvalidOperationException($"An assignment has the level {targetType}, which Organization does not reach.");

    /// <summary>The phrase of a rule of minors in the message of a refusal.</summary>
    private static string Rule(string code) => code switch
    {
        MinorScheduleRules.MinorSundayScheduled => "trabajo en domingo (art. 178)",
        MinorScheduleRules.MinorHolidayScheduled => "trabajo en un día de descanso obligatorio (art. 178)",
        MinorScheduleRules.MinorDailyOvertimeScheduled or MinorScheduleRules.MinorWeeklyOvertimeScheduled => "horas extra (art. 178)",
        MinorScheduleRules.MinorDailyMaxExceeded => "una jornada más larga que la máxima de su edad (art. 177)",
        MinorScheduleRules.MinorPeriodWithoutRest => "periodos de trabajo sin el reposo que exige su edad (art. 177)",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "A finding that is not of the rules of minors does not refuse a change of schedule here."),
    };
}
