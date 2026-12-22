using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.Timesheet</c> (06 ENT-Timesheet, glossary <c>Timesheet</c>; RN-169, D21, D37): one version of the weekly summary of a worker, with the
/// content shown, its hash tied to the head of the chain, and its status (<c>Domain.Timesheets.TimesheetMachine</c>). Content-immutable (<c>SUPUESTO</c> of
/// the note, §2): a version is never edited (<c>Domain.Timesheets.TimesheetVersions</c>), so only its status and the version that superseded it change.
/// BLK-F1-028 part 28b creates the table; nothing writes it until <c>IssueTimesheetsJob</c> (part 28d-1).
/// </summary>
internal sealed class TimesheetRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker of the summary.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The first date of the week (RN-006, with <c>L.week_start_day</c>).</summary>
    public DateOnly WeekStart { get; set; }

    /// <summary>The number of the version in its week, from 1.</summary>
    public int Version { get; set; }

    /// <summary>The <c>COMPRESS</c> of the canonical bytes of the document shown (<c>Domain.Timesheets.TimesheetCanonical.Document</c>).</summary>
    public byte[] ContentJson { get; set; } = [];

    /// <summary>The SHA-256 of those bytes (32): what the worker answers over and what enters the chain.</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The head of the chain of the worker when the version was generated (its <c>seq</c> and <c>entryHash</c>), as JSON.</summary>
    public string ChainHeadsJson { get; set; } = string.Empty;

    /// <summary>Its status (<see cref="AttendanceVocabulary.TimesheetStatuses"/>).</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>When it was generated.</summary>
    public DateTime GeneratedAtUtc { get; set; }

    /// <summary>When it was delivered: today its generation (the delivery in the window of BLK-F2-007 is <c>PA-028-9</c>).</summary>
    public DateTime DeliveredAtUtc { get; set; }

    /// <summary>The last instant the worker may answer (<c>Domain.Timesheets.TimesheetDeadline.ResponseDue</c>).</summary>
    public DateTime ResponseDueAtUtc { get; set; }

    /// <summary>The version that took its place; null unless it is <c>Superseded</c>.</summary>
    public Guid? SupersededById { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
