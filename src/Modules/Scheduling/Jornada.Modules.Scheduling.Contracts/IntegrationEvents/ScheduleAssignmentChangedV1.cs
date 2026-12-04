using NodaTime;

namespace Jornada.Modules.Scheduling.Contracts.IntegrationEvents;

/// <summary>
/// The level an assignment of schedule applies to (06 ENT-ScheduleAssignment <c>TargetType</c>), from the most specific one (RN-040: <c>Employee</c> &gt;
/// <c>PolicyGroup</c> &gt; <c>Team</c> &gt; <c>WorkSite</c> &gt; <c>Employer</c> &gt; <c>Tenant</c>). The numbers are the wire format of the events: a
/// new level takes a new number and none is renumbered.
/// </summary>
public enum ScheduleAssignmentTarget
{
    /// <summary>One worker (<c>TargetId</c> is the employee).</summary>
    Employee = 0,

    /// <summary>A policy group (BLK-F1-005).</summary>
    PolicyGroup = 1,

    /// <summary>The members of a team.</summary>
    Team = 2,

    /// <summary>The workers adscribed to a work site.</summary>
    WorkSite = 3,

    /// <summary>The workers of an employer.</summary>
    Employer = 4,

    /// <summary>Every worker of the tenant (<c>TargetId</c> is null).</summary>
    Tenant = 5,
}

/// <summary>
/// An assignment of schedule was created or ended (07 §5.2 <c>ScheduleAssignmentChangedV1</c>, RF-TUR-010): the workdays of its target may change from
/// <paramref name="ValidFrom"/>. Only ids, the level and the date: whoever consumes it reads the assignment (05 §3.5).
/// </summary>
/// <param name="AssignmentId">The assignment.</param>
/// <param name="ValidFrom">The first day that may change: the first day of a new assignment, or the first day an ended one no longer covers.</param>
/// <param name="TargetType">The level it applies to.</param>
/// <param name="TargetId">The worker, team, work site or employer; null for the whole tenant.</param>
public sealed record ScheduleAssignmentChangedV1(Guid AssignmentId, LocalDate ValidFrom, ScheduleAssignmentTarget TargetType, Guid? TargetId);
