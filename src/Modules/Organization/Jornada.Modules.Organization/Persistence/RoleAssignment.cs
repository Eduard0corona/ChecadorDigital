using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.RoleAssignment</c> (06 ENT-RoleAssignment, 05 §4.6): a role of a person in the tenant, with its organizational scope and its validity.
/// The derived roles (manager, delegate) never have a row; nor do the roles of the platform or of the kiosk, which do not come from a tenant.
/// </summary>
internal sealed class RoleAssignment : ITenantOwned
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

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
