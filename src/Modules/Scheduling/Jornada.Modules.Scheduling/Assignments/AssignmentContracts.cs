using System.Text.Json.Serialization;

namespace Jornada.Modules.Scheduling.Assignments;

/// <summary>
/// A new assignment of schedule (07 <c>POST /schedule-assignments</c>, RF-TUR-010): a template, or a rotation with one of its crews (BLK-F2-003 part 3e).
/// It carries only what is stored: a member it does not know (<c>workWeekDistributionId</c> of RF-TUR-002, which comes with part 3h, or any other) is
/// refused with 400 instead of ignored, so an assignment is never accepted with 201 without what it asked for.
/// </summary>
/// <param name="TargetType"><c>Employee</c>, <c>PolicyGroup</c>, <c>Team</c>, <c>WorkSite</c>, <c>Employer</c> or <c>Tenant</c>.</param>
/// <param name="TargetId">The worker, group of policies, team, work site or employer; none for <c>Tenant</c>.</param>
/// <param name="WorkScheduleId">The template; none with a rotation (06 <c>CK_ScheduleAssignment_Schedule</c>: one or the other).</param>
/// <param name="ValidFrom">The first day it covers (<c>yyyy-MM-dd</c>).</param>
/// <param name="ValidTo">The first day it no longer covers (<c>yyyy-MM-dd</c>), after <paramref name="ValidFrom"/>; none for an assignment without end.</param>
/// <param name="ShiftRotationId">The rotation; none with a template.</param>
/// <param name="CrewCode">The crew of the rotation whose offset the target follows (RN-042); only with a rotation, and required with one.</param>
/// <param name="AcceptWarnings">
/// With a rotation, <c>true</c> to assign it with the warnings of RN-047 it has over the days from <paramref name="ValidFrom"/> to 60 days after the later of
/// today and that day; without it, an assignment with warnings is refused with them (400 <c>ScheduleWarningsNotAccepted</c>). A template is not evaluated
/// again: its versions were, when they were saved.
/// </param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ScheduleAssignmentDraft(
    string? TargetType,
    Guid? TargetId,
    Guid? WorkScheduleId,
    string? ValidFrom,
    string? ValidTo = null,
    Guid? ShiftRotationId = null,
    string? CrewCode = null,
    bool? AcceptWarnings = null);

/// <summary>The end of an assignment (07 <c>POST /schedule-assignments/{id}/end</c>).</summary>
/// <param name="ValidTo">The first day it no longer covers (<c>yyyy-MM-dd</c>): after its first day and, if it already ends, before that end.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ScheduleAssignmentEnd(string? ValidTo);

/// <summary>An assignment of schedule.</summary>
/// <param name="Id">Its id.</param>
/// <param name="TargetType">The level it applies to.</param>
/// <param name="TargetId">The worker, group of policies, team, work site or employer; null for <c>Tenant</c>.</param>
/// <param name="WorkScheduleId">The template; null for an assignment of a rotation.</param>
/// <param name="ShiftRotationId">The rotation; null for an assignment of a template.</param>
/// <param name="CrewCode">The crew of the rotation; null for an assignment of a template.</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers; null while it has no end.</param>
internal sealed record ScheduleAssignmentView(
    Guid Id, string TargetType, Guid? TargetId, Guid? WorkScheduleId, Guid? ShiftRotationId, string? CrewCode, string ValidFrom, string? ValidTo);

/// <summary>A page of assignments by first day.</summary>
/// <param name="Items">The assignments.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record ScheduleAssignmentPage(IReadOnlyList<ScheduleAssignmentView> Items, string? NextCursor);
