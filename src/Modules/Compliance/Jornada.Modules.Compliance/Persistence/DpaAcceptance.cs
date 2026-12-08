using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.DpaAcceptance</c> (06 ENT-DpaAcceptance, PRV-001): the tenant accepted a version of the data processing agreement, by an administrator
/// who signs with their name and role. Append-only (06 §5.1); the guard <c>DpaNotAccepted</c> reads it. Its retention is the life of the tenant (R-TEN).
/// </summary>
internal sealed class DpaAcceptance : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The version of the agreement accepted; once per tenant.</summary>
    public string DpaVersion { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the exact text accepted.</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The administrator who accepted; the same as the actor of the block <c>[E]</c>.</summary>
    public UserId AcceptedByUserId { get; set; }

    /// <summary>The name of the signatory, as they wrote it (personal data).</summary>
    public string SignatoryName { get; set; } = string.Empty;

    public string SignatoryRole { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c> of 06 §1.4.</summary>
    public DateTime RecordedAtUtc { get; set; }

    public UserId? ActorUserId { get; set; }

    public string ActorKind { get; set; } = string.Empty;

    public UserId? OnBehalfOfUserId { get; set; }
}
