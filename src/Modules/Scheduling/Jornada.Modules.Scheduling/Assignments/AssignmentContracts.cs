using System.Text.Json.Serialization;

namespace Jornada.Modules.Scheduling.Assignments;

/// <summary>
/// A new assignment of schedule (07 <c>POST /schedule-assignments</c>, RF-TUR-010). It carries only what BLK-F1-004 stores: a member it does not know
/// (<c>shiftRotationId</c> and <c>crewCode</c> of the rotations of BLK-F2-003, <c>workWeekDistributionId</c> of RF-TUR-002, or any other) is refused with
/// 400 instead of ignored, so an assignment is never accepted with 201 without what it asked for.
/// </summary>
/// <param name="TargetType"><c>Employee</c>, <c>PolicyGroup</c>, <c>Team</c>, <c>WorkSite</c>, <c>Employer</c> or <c>Tenant</c>.</param>
/// <param name="TargetId">The worker, group of policies, team, work site or employer; none for <c>Tenant</c>.</param>
/// <param name="WorkScheduleId">The template.</param>
/// <param name="ValidFrom">The first day it covers (<c>yyyy-MM-dd</c>).</param>
/// <param name="ValidTo">The first day it no longer covers (<c>yyyy-MM-dd</c>), after <paramref name="ValidFrom"/>; none for an assignment without end.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ScheduleAssignmentDraft(string? TargetType, Guid? TargetId, Guid? WorkScheduleId, string? ValidFrom, string? ValidTo = null);

/// <summary>The end of an assignment (07 <c>POST /schedule-assignments/{id}/end</c>).</summary>
/// <param name="ValidTo">The first day it no longer covers (<c>yyyy-MM-dd</c>): after its first day and, if it already ends, before that end.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ScheduleAssignmentEnd(string? ValidTo);

/// <summary>An assignment of schedule.</summary>
/// <param name="Id">Its id.</param>
/// <param name="TargetType">The level it applies to.</param>
/// <param name="TargetId">The worker, group of policies, team, work site or employer; null for <c>Tenant</c>.</param>
/// <param name="WorkScheduleId">The template.</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers; null while it has no end.</param>
internal sealed record ScheduleAssignmentView(Guid Id, string TargetType, Guid? TargetId, Guid WorkScheduleId, string ValidFrom, string? ValidTo);

/// <summary>A page of assignments by first day.</summary>
/// <param name="Items">The assignments.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record ScheduleAssignmentPage(IReadOnlyList<ScheduleAssignmentView> Items, string? NextCursor);
