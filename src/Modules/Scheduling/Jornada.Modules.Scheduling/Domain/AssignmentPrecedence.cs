using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>An assignment of a template (06 ENT-ScheduleAssignment) as the effective schedule reads it.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="Level">The level it applies to.</param>
/// <param name="TargetId">The worker, team, work site or employer; null for the whole tenant.</param>
/// <param name="WorkScheduleId">The template.</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers; null while it has no end.</param>
internal sealed record AssignmentCandidate(Guid Id, ScheduleAssignmentTarget Level, Guid? TargetId, Guid WorkScheduleId, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether it covers <paramref name="date"/> (half-open period, as 4d-1 stores it).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>Where a worker is on a date, as far as RN-040 needs it: the levels an assignment can name.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="TeamIds">The teams they are a member of that day (D38: several at once).</param>
/// <param name="WorkSiteId">The work site of their adscription that day.</param>
/// <param name="EmployerId">The employer of their labour relation that day.</param>
internal sealed record WorkerOnDate(Guid EmployeeId, IReadOnlyCollection<Guid> TeamIds, Guid WorkSiteId, Guid EmployerId);

/// <summary>The assignment that governs a day (<see cref="AssignmentPrecedence.Choose"/>).</summary>
/// <param name="Assignment">The assignment.</param>
/// <param name="AmbiguousTeams">
/// Whether it won among the assignments of several teams of the worker, by the tie-break of the <c>SUPUESTO</c> and not by a level: a configuration to
/// review, as RN-220 flags two policy groups with the same priority.
/// </param>
internal sealed record ChosenAssignment(AssignmentCandidate Assignment, bool AmbiguousTeams);

/// <summary>Step 2 of RN-040: the assignment in force on a date that is the most specific for the worker.</summary>
internal static class AssignmentPrecedence
{
    /// <summary>
    /// The assignment in force on <paramref name="date"/> of the most specific level that names the worker that day:
    /// <c>Employee &gt; PolicyGroup &gt; Team &gt; WorkSite &gt; Employer &gt; Tenant</c> (the order of <see cref="ScheduleAssignmentTarget"/>). Null when
    /// none does: the day is "sin horario" (RN-040 step 3, RN-044).
    /// <list type="bullet">
    /// <item>A level and a target have at most one assignment in force on a day (part 4d-1 refuses overlaps), so only the teams can bring several.</item>
    /// <item><c>SUPUESTO:</c> among the assignments of several teams of the worker, the one that started last wins and, on the same day, the one with the
    /// lowest id (in its text order), as RN-220 breaks a tie between policy groups by their id. The result says so (<see cref="ChosenAssignment.AmbiguousTeams"/>).</item>
    /// <item>Policy groups do not exist yet (BLK-F1-005): no assignment names one.</item>
    /// </list>
    /// </summary>
    /// <param name="candidates">The assignments to consider; those of other targets or not in force on the date are ignored.</param>
    /// <param name="worker">Where the worker is on the date.</param>
    /// <param name="date">The day.</param>
    public static ChosenAssignment? Choose(IEnumerable<AssignmentCandidate> candidates, WorkerOnDate worker, LocalDate date)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(worker);
        var applicable = candidates.Where(candidate => candidate.Covers(date) && Names(candidate, worker)).ToList();
        if (applicable.Count == 0)
        {
            return null;
        }

        var level = applicable.Min(static candidate => candidate.Level);
        var tied = applicable.Where(candidate => candidate.Level == level)
            .OrderByDescending(static candidate => candidate.ValidFrom)
            .ThenBy(static candidate => candidate.Id)
            .ToList();
        return new ChosenAssignment(tied[0], tied.Count > 1);
    }

    private static bool Names(AssignmentCandidate candidate, WorkerOnDate worker) => candidate.Level switch
    {
        ScheduleAssignmentTarget.Employee => candidate.TargetId == worker.EmployeeId,
        ScheduleAssignmentTarget.Team => candidate.TargetId is { } team && worker.TeamIds.Contains(team),
        ScheduleAssignmentTarget.WorkSite => candidate.TargetId == worker.WorkSiteId,
        ScheduleAssignmentTarget.Employer => candidate.TargetId == worker.EmployerId,
        ScheduleAssignmentTarget.Tenant => candidate.TargetId is null,
        _ => false,
    };
}
