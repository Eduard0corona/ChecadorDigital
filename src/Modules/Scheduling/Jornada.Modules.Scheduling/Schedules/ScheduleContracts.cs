using System.Text.Json;

namespace Jornada.Modules.Scheduling.Schedules;

// The bodies of API-Admin-Policies for the schedule templates of BLK-F1-004 (07 /work-schedules). A template is never edited in place: an edit is a new
// version from a date (RF-TUR-001 CA2), so there is no PUT and no ETag (07: K, not E). The members of a request are nullable because System.Text.Json
// does not enforce the annotations: the validator says what is missing.

/// <summary>A new template with its first version (RF-TUR-001).</summary>
/// <param name="Code">Its code, unique in the tenant: 1 to 32 uppercase letters, digits, - or _, starting with a letter or a digit.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">
/// <c>Fixed</c> (the same hours every day worked), <c>WeeklyVariable</c> (days with different hours), <c>Flexible</c> (a band of entry and a daily or
/// weekly target, RN-043) or <c>Unscheduled</c> (no hours, RN-044).
/// </param>
/// <param name="ValidFrom">The first day of its first version (<c>yyyy-MM-dd</c>).</param>
/// <param name="Definition">
/// What it schedules each day of the week (06 ENT-WorkScheduleVersion <c>DefinitionJson</c>): <c>days</c> with segments, or <c>flex</c> for a
/// <c>Flexible</c> template; absent for <c>Unscheduled</c>.
/// </param>
/// <param name="AcceptWarnings">
/// <c>true</c> to save it with the warnings of RN-047 it has (the person who saves it accepts them); without it, a version with warnings is refused with
/// them (400 <c>ScheduleWarningsNotAccepted</c>).
/// </param>
internal sealed record WorkScheduleDraft(string? Code, string? Name, string? Kind, string? ValidFrom, JsonElement? Definition, bool? AcceptWarnings = null);

/// <summary>A new version of a template, from its first day (RF-TUR-001 CA2): it closes the last one the day before.</summary>
/// <param name="ValidFrom">The first day of the version, after the first day of the last one.</param>
/// <param name="Definition">What it schedules each day of the week, in the shape of the kind of the template; absent for an <c>Unscheduled</c> template.</param>
/// <param name="AcceptWarnings"><c>true</c> to save it with the warnings of RN-047 it has.</param>
internal sealed record WorkScheduleVersionDraft(string? ValidFrom, JsonElement? Definition, bool? AcceptWarnings = null);

/// <summary>A template with its versions, the first one first.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind"><c>Fixed</c>, <c>WeeklyVariable</c>, <c>Flexible</c> or <c>Unscheduled</c>.</param>
/// <param name="Status"><c>Active</c>.</param>
/// <param name="Versions">Its versions, the history kept (RF-TUR-001 CA2).</param>
internal sealed record WorkScheduleView(Guid Id, string Code, string Name, string Kind, string Status, IReadOnlyList<WorkScheduleVersionView> Versions);

/// <summary>A version of a template.</summary>
/// <param name="Id">
/// The version (06 ENT-WorkScheduleVersion): what a shift of a rotation names (<c>positions[i].workScheduleVersionId</c>, BLK-F2-003 part 3e).
/// </param>
/// <param name="VersionNumber">1 for the first one.</param>
/// <param name="ValidFrom">Its first day.</param>
/// <param name="ValidTo">The first day of the next version; absent while it is the last one.</param>
/// <param name="Definition">What it schedules each day of the week; for a <c>Flexible</c> template, its <c>flex</c> as it is stored (SUPUESTO 22 of BLK-F2-003).</param>
/// <param name="ScheduledWorkdayType"><c>Day</c>, <c>Night</c> or <c>Mixed</c>: the most restrictive type of its days (RN-045).</param>
/// <param name="WeeklyScheduledMinutes">The minutes it schedules in a week (Σ S_d); for a <c>Flexible</c> template, <c>T_d</c> × its days or <c>T_w</c>.</param>
/// <param name="DailyScheduledMinutes">
/// S_d of each day worked (<c>Mon</c> to <c>Sun</c>), in minutes: the segments minus the breaks that do not count (RN-040); <c>T_d</c> for a
/// <c>Flexible</c> template with a daily target, and none with a weekly one, whose S_d is the daily maximum of the type of the day (RN-043).
/// </param>
/// <param name="Warnings">The warnings of RN-047 it was saved with, accepted by <paramref name="WarningsAcceptedBy"/>; empty when it has none.</param>
/// <param name="WarningsAcceptedBy">The person who saved it with its warnings; absent when it has none.</param>
internal sealed record WorkScheduleVersionView(
    Guid Id,
    int VersionNumber,
    string ValidFrom,
    string? ValidTo,
    JsonElement Definition,
    string ScheduledWorkdayType,
    int WeeklyScheduledMinutes,
    IReadOnlyDictionary<string, int> DailyScheduledMinutes,
    IReadOnlyList<ScheduleWarningView> Warnings,
    Guid? WarningsAcceptedBy);

/// <summary>A warning of RN-047: what a version exceeds of the law, and from when (RF-TUR-002, RF-TUR-005, RF-TUR-006).</summary>
/// <param name="Code">
/// <c>DailyMaxExceeded</c> (art. 61), <c>WeeklyMaxExceeded</c> (art. 59), <c>ContinuousShiftWithoutBreak</c> (art. 63) or <c>NoWeeklyRestDay</c> (art. 69).
/// </param>
/// <param name="LegalBasis">The article (<c>LFT 61</c>).</param>
/// <param name="Day">The day of the week it is about (<c>Mon</c> to <c>Sun</c>); absent for the whole week.</param>
/// <param name="From">The first day the limit it exceeds is in force (<c>yyyy-MM-dd</c>).</param>
/// <param name="Message">What it says, in Spanish.</param>
internal sealed record ScheduleWarningView(string Code, string LegalBasis, string? Day, string From, string Message);

/// <summary>A template in a list, with its last version.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind"><c>Fixed</c>, <c>WeeklyVariable</c>, <c>Flexible</c> or <c>Unscheduled</c>.</param>
/// <param name="Status"><c>Active</c>.</param>
/// <param name="LastVersion">Its last version (the one that starts last, perhaps in the future).</param>
internal sealed record WorkScheduleSummary(Guid Id, string Code, string Name, string Kind, string Status, WorkScheduleVersionView LastVersion);

/// <summary>A page of templates by name (07 §1.5).</summary>
/// <param name="Items">The templates of the page.</param>
/// <param name="NextCursor">The cursor of the next page; absent on the last one.</param>
internal sealed record WorkSchedulePage(IReadOnlyList<WorkScheduleSummary> Items, string? NextCursor);
