using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.TimesheetObjectionCase</c> (06 ENT-TimesheetObjectionCase; D29, RN-188): the one case for HR that the objection of a version opens, with
/// every date objected. It never creates corrections: HR resolves it with corrections linked by <c>ObjectionCaseId</c> or closes it with an explanation
/// (<c>Domain.Timesheets.TimesheetObjectionCases</c>). Content-immutable (<c>SUPUESTO</c> of the note, §2): a case never gains dates after it opens, so only
/// its status, who took it and how it closed change. BLK-F1-028 part 28b creates the table; nothing writes it until part 28e.
/// </summary>
internal sealed class TimesheetObjectionCaseRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The version objected, in the same tenant.</summary>
    public Guid TimesheetId { get; set; }

    /// <summary>The worker who objected.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The first date of the week of the version.</summary>
    public DateOnly WeekStart { get; set; }

    /// <summary>The dates objected, each once and in order, as JSON.</summary>
    public string ObjectedDatesJson { get; set; } = string.Empty;

    /// <summary>Its status (<see cref="AttendanceVocabulary.TimesheetCaseStatuses"/>).</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Who of HR took it; null while it is <c>Open</c>.</summary>
    public UserId? AssignedToUserId { get; set; }

    /// <summary>When it closed; null until it is <c>Resolved</c>.</summary>
    public DateTime? ResolvedAtUtc { get; set; }

    /// <summary>How it closed (<see cref="AttendanceVocabulary.TimesheetCaseResolutions"/>); null until it is <c>Resolved</c>.</summary>
    public string? ResolutionCode { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
