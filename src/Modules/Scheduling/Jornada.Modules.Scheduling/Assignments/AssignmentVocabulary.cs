using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;

namespace Jornada.Modules.Scheduling.Assignments;

/// <summary>The values of the assignments of schedule (06 ENT-ScheduleAssignment) and the codes of their errors (07 §1.3).</summary>
internal static class AssignmentVocabulary
{
    /// <summary>One worker.</summary>
    public const string Employee = nameof(ScheduleAssignmentTarget.Employee);

    /// <summary>The members of a group of policies (BLK-F1-005): among several groups of a worker, the highest priority wins (RN-040).</summary>
    public const string PolicyGroup = nameof(ScheduleAssignmentTarget.PolicyGroup);

    /// <summary>The members of a team.</summary>
    public const string Team = nameof(ScheduleAssignmentTarget.Team);

    /// <summary>The workers of a work site.</summary>
    public const string WorkSite = nameof(ScheduleAssignmentTarget.WorkSite);

    /// <summary>The workers of an employer.</summary>
    public const string Employer = nameof(ScheduleAssignmentTarget.Employer);

    /// <summary>Every worker of the tenant.</summary>
    public const string Tenant = nameof(ScheduleAssignmentTarget.Tenant);

    /// <summary>A new assignment that overlaps another one of the same level and target (409): the current one is ended first.</summary>
    public const string ScheduleAssignmentOverlap = "ScheduleAssignmentOverlap";

    /// <summary>
    /// Another change of the assignments of the same target held them past the wait, or ended the same assignment at the same time (409): try again.
    /// </summary>
    public const string ScheduleAssignmentsBusy = "ScheduleAssignmentsBusy";

    /// <summary>The levels of 06 (<c>CK_ScheduleAssignment_TargetType</c>), from the most specific one (RN-040).</summary>
    public static readonly string[] TargetTypes = Enum.GetNames<ScheduleAssignmentTarget>();
}
