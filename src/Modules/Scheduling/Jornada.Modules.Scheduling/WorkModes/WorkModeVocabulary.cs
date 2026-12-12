namespace Jornada.Modules.Scheduling.WorkModes;

/// <summary>The values of the work modes and the hybrid calendars (06 ENT-WorkModeAssignment, ENT-HybridPattern) and the codes of their errors (07 §1.3).</summary>
internal static class WorkModeVocabulary
{
    /// <summary>At the work site.</summary>
    public const string OnSite = nameof(OnSite);

    /// <summary>Remote work (art. 330-A).</summary>
    public const string Remote = nameof(Remote);

    /// <summary>Some days on site and some remote, as a hybrid calendar says (RF-MOD-002).</summary>
    public const string Hybrid = nameof(Hybrid);

    /// <summary>In the field, away from a fixed place.</summary>
    public const string Field = nameof(Field);

    /// <summary>A calendar of one worker.</summary>
    public const string EmployeeOwner = "Employee";

    /// <summary>A calendar of the members of a team.</summary>
    public const string TeamOwner = "Team";

    /// <summary>A new hybrid calendar, or a change of one, that overlaps another calendar of the same worker or team (409).</summary>
    public const string HybridPatternOverlap = "HybridPatternOverlap";

    /// <summary>Another change of the work modes of the worker, or of the calendars of the owner, held them past the wait (409): try again.</summary>
    public const string WorkModesBusy = "WorkModesBusy";

    /// <summary>The modes of 06 (<c>CK_WorkModeAssignment_WorkMode</c>).</summary>
    public static readonly string[] WorkModes = [OnSite, Remote, Hybrid, Field];

    /// <summary>The owners of 06 (<c>CK_HybridPattern_OwnerType</c>).</summary>
    public static readonly string[] OwnerTypes = [EmployeeOwner, TeamOwner];
}
