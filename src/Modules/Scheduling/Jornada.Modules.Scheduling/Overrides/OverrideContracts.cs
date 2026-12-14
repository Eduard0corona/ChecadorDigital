using System.Text.Json;
using System.Text.Json.Serialization;
using Jornada.Modules.Scheduling.Schedules;

namespace Jornada.Modules.Scheduling.Overrides;

// The bodies of API-Admin-Policies for the changes of shift by date of BLK-F2-003 part 3f (07 GET/POST /employees/{employeeId}/shift-overrides,
// RF-TUR-003 CA2, RN-040 step 1, RN-041). A change is never edited nor undone (PA-F2-003-5, conservative choice): a second one of the same day is a 409. The
// members of a request are nullable because System.Text.Json does not enforce the annotations: the validator says what is missing.

/// <summary>A change of shift of a worker on one date (07 <c>POST /employees/{employeeId}/shift-overrides</c>; 06 ENT-ShiftOverride).</summary>
/// <param name="WorkdayDate">The day it changes (<c>yyyy-MM-dd</c>, 06 <c>WorkdayDate</c>): only that day (RF-TUR-003 CA2).</param>
/// <param name="Definition">
/// What the day schedules instead of what its assignment says (06 <c>DefinitionJson</c>): <c>"Rest"</c>, or the shift of a day of a version of an active
/// template of fixed or weekly hours, <c>{"workScheduleVersionId":"…","day":"Mon"}</c>, as a position of a rotation.
/// </param>
/// <param name="IsHolidayWorkDesignation">
/// <c>true</c> to designate a holiday of the day to be worked (art. 75; RN-041 <c>DesignatedToWork</c>): only with a shift and on a day of mandatory rest of
/// the worker. A shift on a holiday needs it.
/// </param>
/// <param name="Reason">Why the shift changes (06 <c>Reason</c> nvc(200)): 1 to 200 characters without line breaks, trimmed; omitted when there is none.</param>
/// <param name="AcceptWarnings">
/// <c>true</c> to save it with the warnings of RN-047 it adds (the person who saves it accepts them); without it, a change with warnings is refused with
/// them (400 <c>ScheduleWarningsNotAccepted</c>).
/// </param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ShiftOverrideDraft(
    string? WorkdayDate, JsonElement? Definition, bool? IsHolidayWorkDesignation = null, string? Reason = null, bool? AcceptWarnings = null);

/// <summary>A change of shift of a worker on one date.</summary>
/// <param name="Id">Its id.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkdayDate">The day it changes.</param>
/// <param name="Definition">What the day schedules, as it is stored: <c>"Rest"</c> or <c>{"workScheduleVersionId","day"}</c>.</param>
/// <param name="IsHolidayWorkDesignation">Whether it designates a holiday of the day to be worked (art. 75).</param>
/// <param name="Reason">Why the shift changed; null when none was given.</param>
/// <param name="Warnings">
/// The warnings of RN-047 its creation accepted: only in the answer of the <c>POST</c>, empty when it had none. Null in the list: 06 gives a change no
/// column for them, so they stay in the audit entry of its creation.
/// </param>
internal sealed record ShiftOverrideView(
    Guid Id,
    Guid EmployeeId,
    string WorkdayDate,
    JsonElement Definition,
    bool IsHolidayWorkDesignation,
    string? Reason,
    IReadOnlyList<ScheduleWarningView>? Warnings);

/// <summary>A page of the changes of shift of a worker, by date (07 §1.5).</summary>
/// <param name="Items">The changes of the page.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record ShiftOverridePage(IReadOnlyList<ShiftOverrideView> Items, string? NextCursor);
