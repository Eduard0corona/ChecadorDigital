using System.Text.Json;
using System.Text.Json.Serialization;
using Jornada.Modules.Scheduling.Schedules;

namespace Jornada.Modules.Scheduling.Rotations;

// The bodies of API-Admin-Policies for the rotations of BLK-F2-003 part 3e (07 GET/POST · PUT /shift-rotations, RF-TUR-003, RN-042). The cycle of a
// rotation (its anchor and its positions) never changes: a PUT changes its name and status and adds crews (SUPUESTO 9 of the block, PA-F2-003-4). The
// members of a request are nullable because System.Text.Json does not enforce the annotations: the validator says what is missing.

/// <summary>A new rotation with its crews (07 <c>POST /shift-rotations</c>).</summary>
/// <param name="Name">Its name, 1 to 200 characters.</param>
/// <param name="AnchorDate">The date of position 0 for an offset of 0 (RN-042, <c>yyyy-MM-dd</c>).</param>
/// <param name="Positions">
/// One entry per day of the cycle, from position 0: <c>"Rest"</c>, or the shift of a day of a version of a template,
/// <c>{"workScheduleVersionId":"…","day":"Mon"}</c> (06 <c>PositionsJson</c>). From 2 to 366 days, at least one of them a shift.
/// </param>
/// <param name="Crews">Its crews, one or more, each with its code and its offset.</param>
/// <param name="AcceptWarnings">
/// <c>true</c> to save it with the warnings of RN-047 it has (the person who saves it accepts them); without it, a rotation with warnings is refused with
/// them (400 <c>ScheduleWarningsNotAccepted</c>).
/// </param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ShiftRotationDraft(string? Name, string? AnchorDate, JsonElement? Positions, IReadOnlyList<ShiftRotationCrewDraft?>? Crews, bool? AcceptWarnings = null);

/// <summary>A crew of a rotation (06 <c>ShiftRotationCrew</c>).</summary>
/// <param name="CrewCode">Its code, unique in the rotation: 1 to 16 uppercase letters, digits or _, starting with a letter or a digit (<c>A</c>, <c>B</c>…).</param>
/// <param name="OffsetDays">The days it goes ahead of the anchor, from 0 to the days of the cycle − 1 (RN-042).</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ShiftRotationCrewDraft(string? CrewCode, int? OffsetDays);

/// <summary>
/// The new name, status and crews of a rotation (07 <c>PUT /shift-rotations/{id}</c>, with <c>If-Match</c>). Its anchor and its positions are not part of
/// it: a change of cycle is a new rotation.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>: an inactive rotation is not assigned again, and its assignments keep governing their days.</param>
/// <param name="Crews">All its crews: every crew it has, with the same offset, and the new ones (a crew is never removed nor changed: 409).</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ShiftRotationEdit(string? Name, string? Status, IReadOnlyList<ShiftRotationCrewDraft?>? Crews);

/// <summary>A rotation, with the version a change of it sends back in <c>If-Match</c>.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="CycleLengthDays">N, the days of its cycle.</param>
/// <param name="AnchorDate">The date of position 0 for an offset of 0.</param>
/// <param name="Positions">Its positions, as they are stored: <c>"Rest"</c> or <c>{"workScheduleVersionId","day"}</c>, from position 0.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
/// <param name="Crews">Its crews, by code.</param>
/// <param name="Warnings">
/// The warnings of RN-047 its creation accepted, over the days it evaluated (from that day to 60 days later): only in the answer of the <c>POST</c>, empty
/// when it had none. Null in the other answers: 06 gives a rotation no column for them, so they stay in the audit entry of its creation.
/// </param>
/// <param name="Etag">The version of the rotation, as in the <c>ETag</c> header.</param>
internal sealed record ShiftRotationView(
    Guid Id,
    string Name,
    int CycleLengthDays,
    string AnchorDate,
    JsonElement Positions,
    string Status,
    IReadOnlyList<ShiftRotationCrewView> Crews,
    IReadOnlyList<ScheduleWarningView>? Warnings,
    string Etag);

/// <summary>A crew of a rotation.</summary>
/// <param name="CrewCode">Its code.</param>
/// <param name="OffsetDays">Its offset.</param>
internal sealed record ShiftRotationCrewView(string CrewCode, int OffsetDays);

/// <summary>A page of rotations by name (07 §1.5).</summary>
/// <param name="Items">The rotations of the page.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record ShiftRotationPage(IReadOnlyList<ShiftRotationView> Items, string? NextCursor);
