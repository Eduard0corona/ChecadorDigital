using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.Request</c> (06 ENT-Request, glossary <c>Request</c>; RN-182..186): the base every request shares, whose subtype (06: TPT, the same
/// <c>Id</c>) keeps what is its own. Mutable (06 §5.1, "Configuración y solicitudes"): its status, its level and its resolution change, with
/// <c>RowVersion</c> and the block <c>[C]</c>; each change is also an append-only <see cref="RequestEventRecord"/>. BLK-F2-004 part 4e-1 creates the table
/// without subtypes; nothing writes it until the first one (BLK-F2-005).
/// </summary>
internal sealed class RequestRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server; the subtype shares it.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>Its type (<see cref="RequestsVocabulary.RequestTypes"/>).</summary>
    public string RequestType { get; set; } = string.Empty;

    /// <summary>The worker it is for (the beneficiary).</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>Who filed it: the worker, or a manager or HR on their behalf.</summary>
    public UserId RequesterUserId { get; set; }

    /// <summary>Where it came from (<see cref="RequestsVocabulary.RequestOrigins"/>).</summary>
    public string Origin { get; set; } = string.Empty;

    /// <summary>The key the client sent to submit it once (06: unique per tenant); null without one.</summary>
    public Guid? ClientRequestId { get; set; }

    /// <summary>Its status (<see cref="RequestsVocabulary.RequestStatuses"/>), one of those of its type.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The first day it affects, in the zone of reference of the worker.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>The last day it affects, included (SUPUESTO 58 of the note); never before <see cref="EffectiveFrom"/>.</summary>
    public DateOnly EffectiveTo { get; set; }

    /// <summary>When it was submitted, by the trusted clock of the server.</summary>
    public DateTime SubmittedAtUtc { get; set; }

    /// <summary>When it had its resolution (approved, validated, rejected, cancelled, expired or superseded); null while it waits for it.</summary>
    public DateTime? ResolvedAtUtc { get; set; }

    /// <summary>When it expires if nobody decides it (RN-182..186); null when it does not.</summary>
    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>The level of its route that is open, from 1 while pending (RN-204).</summary>
    public byte CurrentLevel { get; set; }

    /// <summary>Its frozen route (RN-200), as JSON; its shape is part 4i's (<c>PA-F2-004-2</c>).</summary>
    public string RouteSnapshotJson { get; set; } = string.Empty;

    /// <summary>The code of its reason, from the catalogue of its subtype; null without one.</summary>
    public string? ReasonCode { get; set; }

    /// <summary>Its free text in <c>req.RequestNote</c>; null without one.</summary>
    public Guid? NoteId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
