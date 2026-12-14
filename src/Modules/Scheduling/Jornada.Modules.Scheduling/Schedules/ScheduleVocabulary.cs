using Jornada.Modules.Scheduling.Contracts.Workdays;

namespace Jornada.Modules.Scheduling.Schedules;

/// <summary>The values of the templates (06 ENT-WorkSchedule) and the codes of their errors (07 §1.3: a module code travels in <c>code</c>).</summary>
internal static class ScheduleVocabulary
{
    /// <summary>The status of a template in use.</summary>
    public const string Active = "Active";

    /// <summary>A template with the same hours every day worked.</summary>
    public const string Fixed = "Fixed";

    /// <summary>A template whose days worked have different hours.</summary>
    public const string WeeklyVariable = "WeeklyVariable";

    /// <summary>A template of flexible hours (RN-043): a band of entry, optional core hours and a daily or weekly target (<c>flex</c>; BLK-F2-003 part 3g).</summary>
    public const string Flexible = "Flexible";

    /// <summary>A template with no hours (RN-044): it is assigned to whoever works without a schedule.</summary>
    public const string Unscheduled = "Unscheduled";

    /// <summary>A code of a template taken by another one of the tenant (409).</summary>
    public const string DuplicateWorkScheduleCode = "DuplicateWorkScheduleCode";

    /// <summary>The first day of a new version is not after the first day of the last one (409): history is never rewritten.</summary>
    public const string EffectiveDateConflict = "EffectiveDateConflict";

    /// <summary>Two versions added to the same template at once (409): the other one saved first.</summary>
    public const string WorkScheduleBusy = "WorkScheduleBusy";

    /// <summary>A version with warnings of RN-047 saved without <c>acceptWarnings</c> (400): the warnings go in <c>errors.acceptWarnings</c>.</summary>
    public const string ScheduleWarningsNotAccepted = "ScheduleWarningsNotAccepted";

    /// <summary>
    /// A change of schedule that programs for a worker under 18 what art. 177 and 178 forbid (422, 07 §1.3; RN-047, last row; BLK-F2-003 part 3i): never
    /// saved, with or without <c>acceptWarnings</c>.
    /// </summary>
    public const string ScheduleViolatesLaw = "ScheduleViolatesLaw";

    /// <summary>The kinds of 06 (<c>CK_WorkSchedule_Kind</c>).</summary>
    public static readonly string[] Kinds = [Fixed, WeeklyVariable, Flexible, Unscheduled];

    /// <summary>The kinds a template takes: all of 06 since BLK-F2-003 part 3g, which adds the flexible one.</summary>
    public static readonly string[] WritableKinds = [Fixed, WeeklyVariable, Flexible, Unscheduled];

    /// <summary>The statuses of 06 (<c>CK_WorkSchedule_Status</c>).</summary>
    public static readonly string[] Statuses = [Active, "Inactive"];

    /// <summary>The types of workday of RN-045 (<c>CK_WorkScheduleVersion_ScheduledWorkdayType</c>).</summary>
    public static readonly string[] WorkdayTypes = Enum.GetNames<WorkdayType>();

    /// <summary>The names of the days of the definition, Monday first.</summary>
    public static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
}
