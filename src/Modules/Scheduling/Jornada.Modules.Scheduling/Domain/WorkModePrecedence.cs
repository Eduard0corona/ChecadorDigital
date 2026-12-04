using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The work mode of a day (RN-140): where it is worked. Never hybrid: a hybrid mode becomes, each day, what its calendar says.</summary>
internal enum DayMode
{
    /// <summary>At the work site.</summary>
    OnSite,

    /// <summary>Remote (art. 330-A).</summary>
    Remote,

    /// <summary>In the field, away from a fixed place.</summary>
    Field,
}

/// <summary>Where the mode of a day comes from (RN-140 without trips or exceptions of a day, which come with BLK-F2-006).</summary>
internal enum DayModeSource
{
    /// <summary>No base mode is in force: on site (<c>SUPUESTO</c> of part 4e-1).</summary>
    NoAssignment,

    /// <summary>The base mode in force, which is not hybrid.</summary>
    Assignment,

    /// <summary>A hybrid base mode, and the calendar of the worker in force that day.</summary>
    EmployeePattern,

    /// <summary>A hybrid base mode, and the calendar of a team of the worker in force that day.</summary>
    TeamPattern,

    /// <summary>A hybrid base mode, and the calendar it names, of a team the worker is not a member of that day.</summary>
    AssignedPattern,

    /// <summary>A hybrid base mode with no calendar in force that day: on site, a configuration to review.</summary>
    NoPatternInForce,
}

/// <summary>A base work mode of the worker (06 ENT-WorkModeAssignment) as the mode of a day reads it.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="WorkMode"><c>OnSite</c>, <c>Remote</c>, <c>Hybrid</c> or <c>Field</c>.</param>
/// <param name="HybridPatternId">The calendar a hybrid mode names; null for the others.</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers; null for the last one.</param>
internal sealed record WorkModeCandidate(Guid Id, string WorkMode, Guid? HybridPatternId, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether it covers <paramref name="date"/> (half-open period, as part 4e-1 stores it).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>A hybrid calendar (06 ENT-HybridPattern) as the mode of a day reads it.</summary>
/// <param name="Id">The calendar.</param>
/// <param name="OwnerType"><c>Employee</c> or <c>Team</c>.</param>
/// <param name="OwnerId">The worker or the team.</param>
/// <param name="Pattern">Its days.</param>
/// <param name="ValidFrom">The first day it covers; it fixes week A of a cycle.</param>
/// <param name="ValidTo">The first day it no longer covers; null while it has no end.</param>
internal sealed record PatternCandidate(Guid Id, string OwnerType, Guid OwnerId, WeekPattern Pattern, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether it covers <paramref name="date"/> (half-open period).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>The work mode of a worker on a day (RN-140 without trips or exceptions; <see cref="WorkModePrecedence.Resolve"/>).</summary>
/// <param name="Date">The day.</param>
/// <param name="Mode">The mode of the day.</param>
/// <param name="Source">Where it comes from.</param>
/// <param name="WorkModeAssignmentId">The base mode in force; null without one.</param>
/// <param name="BaseMode">Its mode (<c>OnSite</c>, <c>Remote</c>, <c>Hybrid</c> or <c>Field</c>); null without one.</param>
/// <param name="HybridPatternId">The calendar that gave the day; null when none did.</param>
/// <param name="AmbiguousTeams">
/// Whether the calendar won among those of several teams of the worker, by the tie-break of the <c>SUPUESTO</c>: a configuration to review, as the
/// assignments of schedule of two teams (RN-040).
/// </param>
internal sealed record EffectiveWorkMode(
    LocalDate Date, DayMode Mode, DayModeSource Source, Guid? WorkModeAssignmentId, string? BaseMode, Guid? HybridPatternId, bool AmbiguousTeams);

/// <summary>RN-140 without trips or exceptions of a day: the work mode of a worker on a date.</summary>
internal static class WorkModePrecedence
{
    private const string Hybrid = "Hybrid";
    private const string EmployeeOwner = "Employee";
    private const string TeamOwner = "Team";

    /// <summary>
    /// The mode of <paramref name="date"/>: <c>HybridPattern (del trabajador &gt; del equipo) &gt; WorkModeAssignment base</c>.
    /// <list type="number">
    /// <item><c>SUPUESTO:</c> without a base mode in force, on site (part 4e-1).</item>
    /// <item>A base mode that is not hybrid is the mode of every day it covers. <c>SUPUESTO:</c> a calendar only applies to a hybrid base mode, so the
    /// calendar of a team never turns remote a worker on site (art. 330-B asks for a written agreement).</item>
    /// <item>A hybrid base mode takes the calendar of the worker in force that day; without one, that of a team they are a member of that day
    /// (<c>SUPUESTO:</c> among several teams, the calendar that started last and, on the same day, the one with the lowest id, flagged); without one, the
    /// calendar the base mode names, if it is in force. Without any, on site and flagged (<see cref="DayModeSource.NoPatternInForce"/>).</item>
    /// </list>
    /// </summary>
    /// <param name="date">The day.</param>
    /// <param name="employeeId">The worker.</param>
    /// <param name="teamIds">The teams the worker is a member of on the day (D38: several at once).</param>
    /// <param name="assignments">The base modes of the worker; those not in force on the date are ignored.</param>
    /// <param name="patterns">The calendars to consider; those of other owners, not named or not in force on the date are ignored.</param>
    /// <exception cref="InvalidOperationException">Two base modes of the worker are in force on the date, which part 4e-1 never stores.</exception>
    public static EffectiveWorkMode Resolve(
        LocalDate date, Guid employeeId, IReadOnlyCollection<Guid> teamIds, IEnumerable<WorkModeCandidate> assignments, IEnumerable<PatternCandidate> patterns)
    {
        ArgumentNullException.ThrowIfNull(teamIds);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(patterns);
        var covering = assignments.Where(assignment => assignment.Covers(date)).ToList();
        if (covering.Count > 1)
        {
            throw new InvalidOperationException(
                $"The base modes {string.Join(", ", covering.Select(static assignment => assignment.Id))} are in force on {date:yyyy-MM-dd}: a new mode closes the one before it (part 4e-1).");
        }

        if (covering.Count == 0)
        {
            return new EffectiveWorkMode(date, DayMode.OnSite, DayModeSource.NoAssignment, null, null, null, false);
        }

        var assignment = covering[0];
        if (assignment.WorkMode != Hybrid)
        {
            return new EffectiveWorkMode(date, Mode(assignment), DayModeSource.Assignment, assignment.Id, assignment.WorkMode, null, false);
        }

        var inForce = patterns.Where(pattern => pattern.Covers(date)).ToList();
        if (inForce.FirstOrDefault(pattern => pattern.OwnerType == EmployeeOwner && pattern.OwnerId == employeeId) is { } own)
        {
            return FromPattern(date, assignment, own, DayModeSource.EmployeePattern, false);
        }

        var ofTeams = inForce.Where(pattern => pattern.OwnerType == TeamOwner && teamIds.Contains(pattern.OwnerId))
            .OrderByDescending(static pattern => pattern.ValidFrom)
            .ThenBy(static pattern => pattern.Id)
            .ToList();
        if (ofTeams.Count > 0)
        {
            return FromPattern(date, assignment, ofTeams[0], DayModeSource.TeamPattern, ofTeams.Count > 1);
        }

        return inForce.FirstOrDefault(pattern => pattern.Id == assignment.HybridPatternId) is { } named
            ? FromPattern(date, assignment, named, DayModeSource.AssignedPattern, false)
            : new EffectiveWorkMode(date, DayMode.OnSite, DayModeSource.NoPatternInForce, assignment.Id, assignment.WorkMode, null, false);
    }

    private static EffectiveWorkMode FromPattern(LocalDate date, WorkModeCandidate assignment, PatternCandidate pattern, DayModeSource source, bool ambiguous) =>
        new(
            date,
            pattern.Pattern.ModeOn(date, pattern.ValidFrom) == DayWorkMode.Remote ? DayMode.Remote : DayMode.OnSite,
            source,
            assignment.Id,
            assignment.WorkMode,
            pattern.Id,
            ambiguous);

    private static DayMode Mode(WorkModeCandidate assignment) => assignment.WorkMode switch
    {
        "OnSite" => DayMode.OnSite,
        "Remote" => DayMode.Remote,
        "Field" => DayMode.Field,
        _ => throw new InvalidOperationException($"The base mode {assignment.Id} has a mode that 06 does not know (CK_WorkModeAssignment_WorkMode)."),
    };
}
