using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.AuditEntry</c> (06 ENT-AuditEntry, RF-ADM-017, SEC-045): one audited action, chained per tenant with <c>jornada-audit/v1</c>. Every
/// column but <see cref="Id"/>, <see cref="PrevHash"/> and <see cref="EntryHash"/> is a key of the canonical entry, so its bytes are rebuilt from the row
/// (the table keeps no copy of them). Append-only (<c>DENY UPDATE, DELETE</c> and the trigger); only <c>retention.usp_PurgeAuditOlderThan</c> deletes it
/// after R-AUD (5 years). No personal value in clear: a personal field goes only as its digest, and the IP only as its salted commitment.
/// </summary>
internal sealed class AuditEntry : ITenantOwned
{
    /// <summary>The identity of the row (05 §13.2: clustered and sequential).</summary>
    public long Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>Its position, from 1, in the audit log of the tenant.</summary>
    public long Seq { get; set; }

    /// <summary>When the action was recorded, in UTC to the millisecond.</summary>
    public DateTime OccurredAtUtc { get; set; }

    public Guid? ActorUserId { get; set; }

    public string ActorKind { get; set; } = string.Empty;

    public string? ActorRole { get; set; }

    public Guid? SupportGrantId { get; set; }

    public string Action { get; set; } = string.Empty;

    public string EntityType { get; set; } = string.Empty;

    public string EntityId { get; set; } = string.Empty;

    /// <summary>The scope, as the canonical JSON the entry holds, or null.</summary>
    public string? ScopeJson { get; set; }

    /// <summary>The masked changes, as the canonical JSON the entry holds, or null.</summary>
    public string? ChangesJson { get; set; }

    public string? Reason { get; set; }

    /// <summary><c>HMAC-SHA256(IpSalt, IP)</c> (ADR-004), or null.</summary>
    public byte[]? IpCommitment { get; set; }

    public byte[] PrevHash { get; set; } = [];

    public byte[] EntryHash { get; set; } = [];
}

/// <summary>
/// A row of <c>compl.AuditEntryNetwork</c> (06 ENT-AuditEntryNetwork): the IP and the user agent of an audited action, apart from the entry so that they can
/// be deleted after a year (08 D13, R-IP) while the entry and its commitment stay. Deleting the salt makes the commitment irreversible (ADR-004).
/// </summary>
internal sealed class AuditEntryNetwork : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The entry it belongs to (<see cref="AuditEntry.Id"/>).</summary>
    public long AuditEntryId { get; set; }

    /// <summary>The IP, 4 or 16 bytes. An action without an IP has no row.</summary>
    public byte[] IpAddress { get; set; } = [];

    /// <summary>The random salt of the commitment of the IP (32 bytes).</summary>
    public byte[] IpSalt { get; set; } = [];

    public string? UserAgent { get; set; }

    /// <summary>When the retention deletes the row (R-IP).</summary>
    public DateTime RetainUntilUtc { get; set; }
}
