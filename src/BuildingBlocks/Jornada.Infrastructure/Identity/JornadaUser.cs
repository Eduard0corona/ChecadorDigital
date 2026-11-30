using Microsoft.AspNetCore.Identity;

namespace Jornada.Infrastructure.Identity;

/// <summary>
/// The person who signs in (06 §3.2, ENT-User): global, because one person can belong to several tenants (05 §8.1). Mapped to <c>identity.User</c> with the
/// standard tables of ASP.NET Core Identity renamed, and without its roles: roles live in <c>org.RoleAssignment</c> (05 §8.5).
/// </summary>
public sealed class JornadaUser : IdentityUser<Guid>
{
    /// <summary>The name shown in the UI (personal data).</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The state of the account.</summary>
    public UserStatus Status { get; set; } = UserStatus.Active;

    /// <summary>The last successful sign-in.</summary>
    public DateTime? LastLoginAtUtc { get; set; }
}

/// <summary>The state of an account (06 §3.2).</summary>
public enum UserStatus
{
    /// <summary>It can sign in.</summary>
    Active,

    /// <summary>Locked by the protections of the account (SEC-027).</summary>
    Locked,

    /// <summary>Disabled by an administrator.</summary>
    Disabled,

    /// <summary>Suppressed: e-mail and phone deleted (R-CTA).</summary>
    Deleted,
}
