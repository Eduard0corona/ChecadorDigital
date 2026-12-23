using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.RequestEvent</c> (06 ENT-RequestEvent; 03 §10: "toda transición es un evento append-only con actor, hora confiable y motivo"): one act
/// on a request, its submission or a row of <c>Domain.Requests.RequestMachine</c>. Append-only (06 §5.1): the application inserts it and never updates nor
/// deletes it (<c>DENY UPDATE, DELETE</c> and the trigger of its class). BLK-F2-004 part 4e-1 creates the table; nothing writes it until the first subtype.
/// </summary>
internal sealed class RequestEventRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The request, in the same tenant.</summary>
    public Guid RequestId { get; set; }

    /// <summary>What happened (<see cref="RequestsVocabulary.RequestEventTypes"/>).</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>The status before; null only for its submission.</summary>
    public string? FromStatus { get; set; }

    /// <summary>The status after.</summary>
    public string ToStatus { get; set; } = string.Empty;

    /// <summary>The level of the route an approver decided; null for any other event.</summary>
    public byte? Level { get; set; }

    /// <summary>The manager whose delegate decided (RN-202, "por delegación de X"); null otherwise.</summary>
    public EmployeeId? DelegatedFromEmployeeId { get; set; }

    /// <summary>What the act carries besides its status (06: "p. ej. hora autorizada distinta"), as JSON; null without it.</summary>
    public string? PayloadJson { get; set; }

    /// <summary>Its comment in <c>req.RequestNote</c>; null without one.</summary>
    public Guid? NoteId { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the person who acted; null for the system.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: a person (<c>User</c>) or the system (<c>System</c>, which only expires a request, D14).</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the user a person acted on behalf of; never for the system.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
