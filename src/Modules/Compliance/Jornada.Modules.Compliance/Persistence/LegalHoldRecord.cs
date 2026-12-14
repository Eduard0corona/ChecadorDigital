using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.LegalHold</c> (06 ENT-LegalHold; D28, D56, PRV-025, RF-AUT-008): a legal hold of the tenant (<see cref="Domain.Retention.LegalHold"/>),
/// placed active and, maybe, released. "Mutable solo en estado" (06): content-immutable (06 §5.1), so its scope, its case, its reason and its placement never
/// change, and only its status, its release and the <c>Updated…</c> columns of the block <c>[C]</c> do. Its categories are <see cref="LegalHoldCategory"/>.
/// </summary>
/// <remarks>
/// The case reference, the reason and the reason of the release are free text that may carry personal data: they are never logged, and the audit log only
/// gets their digest (note of BLK-F1-033 §4, <c>SUPUESTO</c> 8). Its retention is the life of the tenant: nothing purges a hold, released or not.
/// </remarks>
internal sealed class LegalHoldRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary><see cref="Domain.Retention.LegalHoldScopeType"/>.</summary>
    public string ScopeType { get; set; } = string.Empty;

    /// <summary>The subject: an <c>EmployeeId</c>, <c>WorkSiteId</c>, <c>EmployerId</c> or, for the whole tenant, the <c>TenantId</c>.</summary>
    public Guid ScopeId { get; set; }

    /// <summary>The first day of the data it freezes (inclusive); null for no lower bound.</summary>
    public DateOnly? PeriodFrom { get; set; }

    /// <summary>The last day of the data it freezes (inclusive); null for no upper bound.</summary>
    public DateOnly? PeriodTo { get; set; }

    /// <summary>The reference of the case file (expediente).</summary>
    public string CaseReference { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    /// <summary><see cref="Domain.Retention.LegalHoldStatus"/>: <c>Released</c> exactly when it has its release.</summary>
    public string Status { get; set; } = string.Empty;

    public UserId PlacedByUserId { get; set; }

    /// <summary>When it was placed, by the trusted time: it freezes from this instant on.</summary>
    public DateTime PlacedAtUtc { get; set; }

    public UserId? ReleasedByUserId { get; set; }

    /// <summary>When it was released: it froze until this instant (excluded).</summary>
    public DateTime? ReleasedAtUtc { get; set; }

    public string? ReleaseReason { get; set; }

    /// <summary>The block <c>[C]</c> of 06 §1.4.</summary>
    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    /// <summary>The concurrency token of the release (06 §1.4).</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>compl.LegalHoldCategory</c>: one of the categories of data a legal hold freezes (D56: a hold names its categories, at least one, and covers
/// only those; <see cref="Domain.Retention.LegalHoldScope.Categories"/>). 06 ENT-LegalHold has no column for them (a proposed change to 06, note of
/// BLK-F1-033 §6). Append-only: the categories of a placed hold never change; a different scope is a release and a new hold.
/// </summary>
internal sealed class LegalHoldCategory : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The hold (<see cref="LegalHoldRecord.Id"/>), of the same tenant.</summary>
    public Guid LegalHoldId { get; set; }

    /// <summary><see cref="Contracts.Retention.DataCategory"/>, by its name.</summary>
    public string DataCategory { get; set; } = string.Empty;
}
