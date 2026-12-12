using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Scheduling.WorkModes.WorkModeVocabulary;

namespace Jornada.Modules.Scheduling.WorkModes;

/// <summary>
/// The effective work mode of a worker (RN-140 without trips or exceptions of a day), read from their base modes and the hybrid calendars in the tenant of
/// the scope, and from the teams Organization places them in each day. Internal to the module: <see cref="ISchedulingQueries.GetDayContextAsync"/> gives it
/// to the other modules with the schedule and the reference zone of the day.
/// </summary>
internal sealed class EffectiveWorkModes(SchedulingDbContext context, IOrganizationQueries organization)
{
    /// <summary>The most days one call resolves: a leap year, as the effective schedule.</summary>
    public const int MaxDays = 366;

    /// <summary>The mode of <paramref name="employee"/> on <paramref name="date"/>, or null when they have no labour relation that day (<see cref="GetDaysAsync"/>).</summary>
    /// <param name="employee">The worker.</param>
    /// <param name="date">The day.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public async Task<EffectiveWorkMode?> GetDayAsync(EmployeeId employee, LocalDate date, CancellationToken cancellationToken) =>
        (await GetDaysAsync(employee, date, date, cancellationToken).ConfigureAwait(false)).SingleOrDefault();

    /// <summary>
    /// The modes of <paramref name="employee"/> from <paramref name="first"/> to <paramref name="last"/>, both included, on the days of a labour relation
    /// (<see cref="WorkModePrecedence.Resolve"/>). The days before the hire date, after the termination date or of a worker of another tenant are left out
    /// (an id of another tenant is not a worker here: row-level security). <c>SUPUESTO:</c> the adscription does not matter, unlike the effective
    /// schedule: the mode is of the worker, not of the work site.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day; at most <see cref="MaxDays"/> days in all.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="InvalidOperationException">The stored data breaks a rule of the module: a calendar that no longer reads, or two base modes on a day.</exception>
    public async Task<IReadOnlyList<EffectiveWorkMode>> GetDaysAsync(EmployeeId employee, LocalDate first, LocalDate last, CancellationToken cancellationToken)
    {
        CheckRange(first, last);
        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
        return placements is null ? [] : await GetDaysAsync(employee, placements, first, last, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <see cref="GetDaysAsync(EmployeeId, LocalDate, LocalDate, CancellationToken)"/> with the placements of the worker already read from Organization, so
    /// that <see cref="SchedulingQueries"/> reads them once for the mode and the schedule of a day.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="placements">Their placements (<c>IOrganizationQueries.GetEmployeePlacementsAsync</c>).</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day; at most <see cref="MaxDays"/> days in all.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public async Task<IReadOnlyList<EffectiveWorkMode>> GetDaysAsync(
        EmployeeId employee, EmployeePlacements placements, LocalDate first, LocalDate last, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(placements);
        CheckRange(first, last);
        var days = Days(first, last)
            .Where(date => placements.EmploymentOn(date) is not null)
            .Select(date => (Date: date, Teams: (IReadOnlyCollection<Guid>)[.. placements.TeamsOn(date).Select(static team => team.TeamId)]))
            .ToList();
        if (days.Count == 0)
        {
            return [];
        }

        var from = first.ToDateOnly();
        var to = last.ToDateOnly();
        var assignments = (await context.WorkModeAssignments.AsNoTracking()
                .Where(row => row.EmployeeId == employee.Value && row.ValidFrom <= to && (row.ValidTo == null || row.ValidTo > from))
                .Select(static row => new { row.Id, row.WorkMode, row.HybridPatternId, row.ValidFrom, row.ValidTo })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Select(static row => new WorkModeCandidate(row.Id, row.WorkMode, row.HybridPatternId, LocalDate.FromDateOnly(row.ValidFrom), Day(row.ValidTo)))
            .ToList();
        var patterns = await PatternsAsync(employee.Value, days.SelectMany(static day => day.Teams), assignments, from, to, cancellationToken).ConfigureAwait(false);
        return [.. days.Select(day => WorkModePrecedence.Resolve(day.Date, employee.Value, day.Teams, assignments, patterns))];
    }

    private static void CheckRange(LocalDate first, LocalDate last)
    {
        if (last < first || Period.DaysBetween(first, last) + 1 > MaxDays)
        {
            throw new ArgumentOutOfRangeException(nameof(last), last, $"The range goes from the first day to a later one, {MaxDays} days at most.");
        }
    }

    private static IEnumerable<LocalDate> Days(LocalDate first, LocalDate last)
    {
        for (var date = first; date <= last; date = date.PlusDays(1))
        {
            yield return date;
        }
    }

    private static LocalDate? Day(DateOnly? day) => day is { } value ? LocalDate.FromDateOnly(value) : null;

    /// <summary>
    /// The calendars that overlap the range and are of the worker, of one of their teams in the range, or named by one of their hybrid base modes; none
    /// when no base mode in the range is hybrid (a calendar applies only to a hybrid mode).
    /// </summary>
    private async Task<List<PatternCandidate>> PatternsAsync(
        Guid employee, IEnumerable<Guid> teamIds, List<WorkModeCandidate> assignments, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var hybrid = assignments.Where(static assignment => assignment.WorkMode == Hybrid).ToList();
        if (hybrid.Count == 0)
        {
            return [];
        }

        List<Guid> teams = [.. teamIds.Distinct()];
        List<Guid> named = [.. hybrid.Select(static assignment => assignment.HybridPatternId).OfType<Guid>().Distinct()];
        var rows = await context.HybridPatterns.AsNoTracking()
            .Where(row => row.ValidFrom <= to && (row.ValidTo == null || row.ValidTo > from)
                && ((row.OwnerType == EmployeeOwner && row.OwnerId == employee) || (row.OwnerType == TeamOwner && teams.Contains(row.OwnerId)) || named.Contains(row.Id)))
            .Select(static row => new { row.Id, row.OwnerType, row.OwnerId, row.WeekPatternJson, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. rows.Select(static row => new PatternCandidate(
                row.Id,
                row.OwnerType,
                row.OwnerId,
                WeekPatternJson.Parse(row.WeekPatternJson).Pattern
                    ?? throw new InvalidOperationException($"The hybrid calendar {row.Id} no longer reads as a pattern: part 4e-1 stores only patterns it read."),
                LocalDate.FromDateOnly(row.ValidFrom),
                Day(row.ValidTo))),
        ];
    }
}
