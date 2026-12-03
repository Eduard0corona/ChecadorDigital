using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.RoleAssignment</c> (06 ENT-RoleAssignment, 05 §4.6): a role of a person in the tenant, with its organizational scope and its validity.
/// The derived roles (manager, delegate) never have a row; nor do the roles of the platform or of the kiosk, which do not come from a tenant. A revoked
/// assignment keeps its row (the review of accesses of RF-ADM-011 reads who held what and until when) and stops counting at once.
/// </summary>
internal sealed class RoleAssignment : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public UserId UserId { get; set; }

    public string Role { get; set; } = string.Empty;

    public string ScopeType { get; set; } = string.Empty;

    public Guid? ScopeId { get; set; }

    /// <summary>The first day of validity (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The last day of validity (inclusive); required for the auditor (05 §8.5).</summary>
    public DateOnly? ValidTo { get; set; }

    public UserId GrantedByUserId { get; set; }

    /// <summary>When the assignment was revoked (<c>POST /role-assignments/{id}/revoke</c>): from then on it gives nothing, whatever its dates say.</summary>
    public DateTime? RevokedAtUtc { get; set; }

    /// <summary>Who revoked it; set together with <see cref="RevokedAtUtc"/>.</summary>
    public UserId? RevokedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
