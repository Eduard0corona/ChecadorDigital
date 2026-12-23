using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>An assignment of a template or of a rotation (06 ENT-ScheduleAssignment) as the effective schedule reads it.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="Level">The level it applies to.</param>
/// <param name="TargetId">The worker, group of policies, team, work site or employer; null for the whole tenant.</param>
/// <param name="WorkScheduleId">The template; null for an assignment of a rotation.</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers; null while it has no end.</param>
/// <param name="ShiftRotationId">The rotation (BLK-F2-003 part 3e); null for an assignment of a template.</param>
/// <param name="CrewCode">The crew of the rotation the target follows; null for an assignment of a template.</param>
internal sealed record AssignmentCandidate(
    Guid Id,
    ScheduleAssignmentTarget Level,
    Guid? TargetId,
    Guid? WorkScheduleId,
    LocalDate ValidFrom,
    LocalDate? ValidTo,
    Guid? ShiftRotationId = null,
    string? CrewCode = null)
{
    /// <summary>Whether it covers <paramref name="date"/> (half-open period, as 4d-1 stores it).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>Where a worker is on a date, as far as RN-040 needs it: the levels an assignment can name.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="TeamIds">The teams they are a member of that day (D38: several at once).</param>
/// <param name="WorkSiteId">The work site of their adscription that day.</param>
/// <param name="EmployerId">The employer of their labour relation that day.</param>
/// <param name="PolicyGroups">The groups of policies they are a member of that day, with their priority (RN-220: several at once).</param>
internal sealed record WorkerOnDate(
    Guid EmployeeId, IReadOnlyCollection<Guid> TeamIds, Guid WorkSiteId, Guid EmployerId, IReadOnlyCollection<PolicyGroupOnDate> PolicyGroups);

/// <summary>A group of policies of a worker on a date.</summary>
/// <param name="GroupId">The group.</param>
/// <param name="Priority">Its priority: the highest wins (RN-040, RN-220).</param>
internal sealed record PolicyGroupOnDate(Guid GroupId, int Priority);

/// <summary>The assignment that governs a day (<see cref="AssignmentPrecedence.Choose"/>).</summary>
/// <param name="Assignment">The assignment.</param>
/// <param name="Ambiguous">
/// Whether it won by a tie-break and not by a level or a priority: among the assignments of several teams of the worker (the <c>SUPUESTO</c> of the
/// teams), or of several of their groups of policies with the same priority (RN-220). A configuration to review.
/// </param>
internal sealed record ChosenAssignment(AssignmentCandidate Assignment, bool Ambiguous);

/// <summary>Step 2 of RN-040: the assignment in force on a date that is the most specific for the worker.</summary>
internal static class AssignmentPrecedence
{
    /// <summary>
    /// The assignment in force on <paramref name="date"/> of the most specific level that names the worker that day:
    /// <c>Employee &gt; PolicyGroup &gt; Team &gt; WorkSite &gt; Employer &gt; Tenant</c> (the order of <see cref="ScheduleAssignmentTarget"/>). Null when
    /// none does: the day is "sin horario" (RN-040 step 3, RN-044).
    /// <list type="bullet">
    /// <item>A level and a target have at most one assignment in force on a day (part 4d-1 refuses overlaps), so only the teams and the groups of
    /// policies can bring several.</item>
    /// <item>Among the assignments of several groups of the worker, the group with the highest priority wins ("<c>PolicyGroup</c> (mayor prioridad)");
    /// on the same priority, the group with the lowest id (in its text order), flagged as ambiguous (RN-220, <see cref="ChosenAssignment.Ambiguous"/>).</item>
    /// <item><c>SUPUESTO:</c> among the assignments of several teams of the worker, the one that started last wins and, on the same day, the one with the
    /// lowest id (in its text order), as RN-220 breaks a tie between policy groups by their id. The result says so (<see cref="ChosenAssignment.Ambiguous"/>).</item>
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
        var tied = applicable.Where(candidate => candidate.Level == level).ToList();
        return level == ScheduleAssignmentTarget.PolicyGroup ? ByPriority(tied, worker) : ByLatest(tied);
    }

    /// <summary>The assignment of the group with the highest priority and, on the same priority, of the group with the lowest id (RN-220).</summary>
    private static ChosenAssignment ByPriority(List<AssignmentCandidate> tied, WorkerOnDate worker)
    {
        var priorities = worker.PolicyGroups
            .GroupBy(static group => group.GroupId)
            .ToDictionary(static group => group.Key, static group => group.Max(static rank => rank.Priority));
        var ranked = tied
            .OrderByDescending(candidate => priorities[candidate.TargetId!.Value])
            .ThenBy(static candidate => candidate.TargetId)
            .ThenByDescending(static candidate => candidate.ValidFrom)
            .ThenBy(static candidate => candidate.Id)
            .ToList();
        var winner = ranked[0];
        var priority = priorities[winner.TargetId!.Value];
        return new ChosenAssignment(winner, ranked.Skip(1).Any(other => other.TargetId != winner.TargetId && priorities[other.TargetId!.Value] == priority));
    }

    /// <summary>The assignment that started last and, on the same day, the one with the lowest id (the <c>SUPUESTO</c> of the teams).</summary>
    private static ChosenAssignment ByLatest(List<AssignmentCandidate> tied)
    {
        var ranked = tied.OrderByDescending(static candidate => candidate.ValidFrom).ThenBy(static candidate => candidate.Id).ToList();
        return new ChosenAssignment(ranked[0], ranked.Count > 1);
    }

    private static bool Names(AssignmentCandidate candidate, WorkerOnDate worker) => candidate.Level switch
    {
        ScheduleAssignmentTarget.Employee => candidate.TargetId == worker.EmployeeId,
        ScheduleAssignmentTarget.PolicyGroup => candidate.TargetId is { } group && worker.PolicyGroups.Any(rank => rank.GroupId == group),
        ScheduleAssignmentTarget.Team => candidate.TargetId is { } team && worker.TeamIds.Contains(team),
        ScheduleAssignmentTarget.WorkSite => candidate.TargetId == worker.WorkSiteId,
        ScheduleAssignmentTarget.Employer => candidate.TargetId == worker.EmployerId,
        ScheduleAssignmentTarget.Tenant => candidate.TargetId is null,
        _ => false,
    };
}
