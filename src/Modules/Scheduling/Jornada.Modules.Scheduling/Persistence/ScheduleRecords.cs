using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// A schedule template of the tenant (06 ENT-WorkSchedule, glossary <c>WorkSchedule</c>; RF-TUR-001): its code, name and kind. What it schedules lives in
/// its versions (<see cref="WorkScheduleVersion"/>), each with the day it starts.
/// </summary>
internal sealed class WorkSchedule : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The code of the template, unique in the tenant (uppercase letters, digits, - and _).</summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary><c>Fixed</c>, <c>WeeklyVariable</c>, <c>Flexible</c> (since BLK-F2-003 part 3g) or <c>Unscheduled</c>.</summary>
    public string Kind { get; set; } = "";

    /// <summary><c>Active</c> (BLK-F1-004 has no route that deactivates a template).</summary>
    public string Status { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    /// <summary>When a version was last added: the template is stamped with each one, so two versions added at once do not both save.</summary>
    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A version of a template (06 ENT-WorkScheduleVersion; RN-040 takes the one in force on the date): content-immutable, so an edit is a new version that
/// starts on its day and closes the one before (RF-TUR-001 CA2); only <see cref="ValidTo"/> changes once written (06 §5.1).
/// </summary>
internal sealed class WorkScheduleVersion : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public Guid WorkScheduleId { get; set; }

    /// <summary>1 for the first version, one more for each next one.</summary>
    public int VersionNumber { get; set; }

    /// <summary>The first day of the version (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day of the next version (exclusive, 06 §1.4); null while it is the last one.</summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary>What it schedules each day of the week, as <c>ScheduleDefinitionJson</c> reads it.</summary>
    public string DefinitionJson { get; set; } = "";

    /// <summary><c>Day</c>, <c>Night</c> or <c>Mixed</c>: the most restrictive type of its days (RN-045), with the legal parameters in force on <see cref="ValidFrom"/>.</summary>
    public string ScheduledWorkdayType { get; set; } = "";

    /// <summary>The minutes it schedules in a week: the sum of S_d of its days (RN-040).</summary>
    public int WeeklyScheduledMinutes { get; set; }

    /// <summary>The result of RN-047 when it was saved; null until the validation of the schedule writes it.</summary>
    public string? ValidationResultJson { get; set; }

    /// <summary>Who accepted the warnings of RN-047 when it was saved; null when there were none to accept.</summary>
    public UserId? AcceptedWarningsByUserId { get; set; }
}
