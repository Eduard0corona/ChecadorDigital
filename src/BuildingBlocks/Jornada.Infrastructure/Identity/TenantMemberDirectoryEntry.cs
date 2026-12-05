namespace Jornada.Infrastructure.Identity;

/// <summary>
/// A row of the view <c>identity.TenantMemberDirectory</c>: a person of a tenant as the administrator of its roles sees them (UX-098, RF-ADM-011). The view
/// gives only the name shown, the state of the membership, the linked employee and whether the account has a second factor; never the e-mail, the phone,
/// the password or the keys. It is the only object of the schema besides the memberships that <c>jornada_app_role</c> may read
/// (<c>db/security/050_identity.sql</c>), and it has no row-level security (06 §4.2): every query filters by the tenant of its scope.
/// </summary>
public sealed class TenantMemberDirectoryEntry
{
    /// <summary>The tenant of the membership.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The user.</summary>
    public Guid UserId { get; set; }

    /// <summary>The name shown in the UI (personal data).</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The state of the membership.</summary>
    public MembershipStatus Status { get; set; }

    /// <summary>The employee of the user in the tenant, when there is one.</summary>
    public Guid? EmployeeId { get; set; }

    /// <summary>Whether the account has a second factor: an authenticator app (TOTP) or a passkey (05 §8.3).</summary>
    public bool HasMfa { get; set; }
}
