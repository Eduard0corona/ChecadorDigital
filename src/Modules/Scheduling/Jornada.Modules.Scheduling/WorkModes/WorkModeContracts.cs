using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jornada.Modules.Scheduling.WorkModes;

/// <summary>
/// A new base work mode of a worker from a date (07 <c>POST /employees/{employeeId}/work-modes</c>, RF-MOD-001). It closes the one in force on the day
/// before (RF-MOD-001 CA2). A member it does not know is refused with 400 instead of ignored.
/// </summary>
/// <param name="WorkMode"><c>OnSite</c>, <c>Remote</c>, <c>Hybrid</c> or <c>Field</c>.</param>
/// <param name="HybridPatternId">The hybrid calendar: required for <c>Hybrid</c>, and only for it.</param>
/// <param name="TeleworkAgreementRef">The reference of the written agreement of remote work (art. 330-B), up to 200 characters: only for <c>Remote</c> or <c>Hybrid</c>.</param>
/// <param name="ValidFrom">The first day it covers (<c>yyyy-MM-dd</c>): after the first day of the last mode of the worker.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record WorkModeAssignmentDraft(string? WorkMode, Guid? HybridPatternId, string? TeleworkAgreementRef, string? ValidFrom);

/// <summary>A base work mode of a worker.</summary>
/// <param name="Id">Its id.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkMode">The mode.</param>
/// <param name="HybridPatternId">The hybrid calendar of a <c>Hybrid</c> mode; null for the others.</param>
/// <param name="TeleworkAgreementRef">The reference of the agreement of remote work, if any.</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers (the first day of the next mode); null for the last one.</param>
internal sealed record WorkModeAssignmentView(
    Guid Id, Guid EmployeeId, string WorkMode, Guid? HybridPatternId, string? TeleworkAgreementRef, string ValidFrom, string? ValidTo);

/// <summary>A page of the work modes of a worker, by first day.</summary>
/// <param name="Items">The modes.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record WorkModeAssignmentPage(IReadOnlyList<WorkModeAssignmentView> Items, string? NextCursor);

/// <summary>A new hybrid calendar of a worker or a team (07 <c>POST /hybrid-patterns</c>, RF-MOD-002).</summary>
/// <param name="OwnerType"><c>Employee</c> or <c>Team</c>.</param>
/// <param name="OwnerId">The worker or the team.</param>
/// <param name="WeekPattern">The mode of each day: <c>{"Mon":"Remote","Fri":"Remote"}</c>, or a cycle of two weeks <c>{"weeks":[{…},{…}]}</c>.</param>
/// <param name="ValidFrom">The first day it covers (<c>yyyy-MM-dd</c>); week A of a cycle is the week of this day.</param>
/// <param name="ValidTo">The first day it no longer covers (<c>yyyy-MM-dd</c>), after <paramref name="ValidFrom"/>; none for a calendar without end.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record HybridPatternDraft(string? OwnerType, Guid? OwnerId, JsonElement? WeekPattern, string? ValidFrom, string? ValidTo = null);

/// <summary>The new pattern and period of a hybrid calendar (07 <c>PUT /hybrid-patterns/{id}</c>); its owner does not change.</summary>
/// <param name="WeekPattern">The mode of each day.</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers; none for a calendar without end.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record HybridPatternEdit(JsonElement? WeekPattern, string? ValidFrom, string? ValidTo = null);

/// <summary>A hybrid calendar, with the version a change of it sends back in <c>If-Match</c>.</summary>
/// <param name="Id">Its id.</param>
/// <param name="OwnerType">Whose it is: <c>Employee</c> or <c>Team</c>.</param>
/// <param name="OwnerId">The worker or the team.</param>
/// <param name="WeekPattern">The mode of each day, as it is stored (the days from Monday).</param>
/// <param name="ValidFrom">The first day it covers.</param>
/// <param name="ValidTo">The first day it no longer covers; null while it has no end.</param>
/// <param name="Etag">The version of the calendar, as in the <c>ETag</c> header.</param>
internal sealed record HybridPatternView(Guid Id, string OwnerType, Guid OwnerId, JsonElement WeekPattern, string ValidFrom, string? ValidTo, string Etag);

/// <summary>A page of hybrid calendars by first day.</summary>
/// <param name="Items">The calendars.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record HybridPatternPage(IReadOnlyList<HybridPatternView> Items, string? NextCursor);
