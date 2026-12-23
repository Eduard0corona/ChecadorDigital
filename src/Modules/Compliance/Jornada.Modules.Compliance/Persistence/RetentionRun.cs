using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.RetentionRun</c> (06 ENT-RetentionRun; PRV-023..026, RF-ADM-018 CA2): the run of the retention of a tenant on a day (05 §9.2
/// <c>RetentionJob</c>), one per tenant and day. Content-immutable (06 §5.1): its day and its start never change; its status, its end and its summary do,
/// as the run moves. Its purge log is <see cref="PurgeLogEntry"/>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-033 part 33b-1): 06 §5.1 lists only the purge log among the append-only tables and gives the run a status and a nullable end,
/// and its entries refer to the run while it works, so the run is written when it starts and closed later: content-immutable, the strictest class that
/// allows that, rather than mutable. No personal data: the summary carries counts by category and store, never a name or an id of a person.
/// </remarks>
internal sealed class RetentionRun : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The day of the run, in the zone of the job (05 §9.2: 03:00 <c>America/Mexico_City</c>).</summary>
    public DateOnly RunDate { get; set; }

    public DateTime StartedAtUtc { get; set; }

    /// <summary>When it ended, well or not; null while it runs.</summary>
    public DateTime? CompletedAtUtc { get; set; }

    /// <summary><see cref="Domain.Retention.RetentionRunStatus"/>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>What it did, as a JSON object of counts; <c>{}</c> while nothing is counted yet.</summary>
    public string SummaryJson { get; set; } = "{}";
}

/// <summary>
/// A row of <c>compl.PurgeLogEntry</c> (06 ENT-PurgeLogEntry; PRV-023..026, D28): what a purge did to one category in one store, or what a legal hold kept
/// (<c>HeldSkipped</c>), for a retention run or for an ARCO request. Append-only (06 §5.1), of limited life: only the retention role deletes it after its
/// five years (R-AUD), through a signed procedure with <c>Jornada.PurgeMode = 'Retention'</c>. Without personal data: the subject is a pseudonymous id and
/// the items only their count and the SHA-256 of their ids. After a restore, the purges are applied again from it before the service reopens (PRV-026).
/// </summary>
internal sealed class PurgeLogEntry : ITenantOwned
{
    /// <summary>The identity of the row (06: bigint IDENTITY); within a tenant it orders the entries as they were written.</summary>
    public long Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The run it belongs to (<see cref="RetentionRun.Id"/>), of the same tenant; null for an entry of an ARCO request.</summary>
    public Guid? RetentionRunId { get; set; }

    /// <summary>
    /// The ARCO request whose authorized resolution it executes (<see cref="ArcoRequestRecord.Id"/>, of the same tenant: its foreign key came with part
    /// 33b-2); null for an entry of a run (note of BLK-F1-033 §4, <c>SUPUESTO</c> 6).
    /// </summary>
    public Guid? ArcoRequestId { get; set; }

    /// <summary><see cref="Contracts.Retention.DataCategory"/>, by its name.</summary>
    public string DataCategory { get; set; } = string.Empty;

    /// <summary><see cref="Domain.Retention.PurgeLogStore"/>.</summary>
    public string Store { get; set; } = string.Empty;

    /// <summary><see cref="Domain.Retention.PurgeLogAction"/>.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>The pseudonymous subject (an <c>EmployeeId</c> or a <c>PunchId</c>, 06), or null for an entry of many subjects.</summary>
    public Guid? SubjectRef { get; set; }

    /// <summary>How many items it touched or, for <c>HeldSkipped</c>, kept.</summary>
    public int ItemCount { get; set; }

    /// <summary>
    /// The SHA-256 of the ids of those items in their canonical form (note of BLK-F1-033 §2, the verifiable result; the form is
    /// <see cref="Contracts.Retention.PersonalDataItems"/>, part 33c-2a), so the entry proves which items without naming anyone.
    /// </summary>
    public byte[] ItemsSha256 { get; set; } = [];

    /// <summary>When it was written, by the trusted time.</summary>
    public DateTime RecordedAtUtc { get; set; }
}
