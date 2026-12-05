using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchStatusChange</c> (06 ENT-PunchStatusChange, RN-180): one change of the status of a punch after its receipt, never a change of the
/// punch. Append-only (06 §5.1) and chained as <c>PunchStatusChanged</c> (06 §5.3) in the chain of the worker; the status in force is the projection
/// <see cref="PunchView"/>. Its note, when it has one (the reason to reopen a review, the comment of a reviewer), lives in <see cref="PunchNote"/>, which the
/// retention can suppress; only its commitment enters the chain.
/// </summary>
internal sealed class PunchStatusChange : ITenantOwned
{
    /// <summary>UUIDv7 of the server; also the <c>source</c> of its entry in the chain.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The punch whose status changed (a canonical one).</summary>
    public Guid PunchId { get; set; }

    /// <summary>The worker of the punch.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The status in force before the change (RN-180).</summary>
    public string FromStatus { get; set; } = string.Empty;

    /// <summary>The status after it.</summary>
    public string ToStatus { get; set; } = string.Empty;

    /// <summary>
    /// <c>ReviewValidated</c>, <c>AutoRevalidated</c>, <c>ReviewReopened</c>, <c>InvalidatedByCorrection</c> or <c>AsyncSignalEscalation</c>
    /// (<see cref="Domain.PunchStatusChangeReason"/>).
    /// </summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>What caused it: the approval of a revalidation or the correction of an invalidation (06: "aprobación de viaje, corrección"); null otherwise.</summary>
    public Guid? ReferenceId { get; set; }

    /// <summary>Its note (<see cref="PunchNote"/>), required to reopen a review (RN-180); null without one.</summary>
    public Guid? NoteId { get; set; }

    /// <summary>The <c>seq</c> of its <c>PunchStatusChanged</c> entry in the chain of the worker.</summary>
    public long LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the authenticated person who made it; null when the system did.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c> for a change of a person, <c>System</c> for one of the system (RN-180).</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the person the actor acted for, under a delegation; null otherwise.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
