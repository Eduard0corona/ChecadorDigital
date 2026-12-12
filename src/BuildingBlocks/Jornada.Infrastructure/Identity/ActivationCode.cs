namespace Jornada.Infrastructure.Identity;

/// <summary>
/// A row of <c>identity.ActivationCode</c> (06 ENT-ActivationCode, 05 §8.4, RF-ADM-008): a code of one use with which a worker activates their account.
/// Only its HMAC is kept (<see cref="Activation.ActivationCodeHasher"/>). The API inserts it and may only revoke it; the identity host redeems it and
/// counts the attempts (<c>db/security/050_identity.sql</c>). Only ids: the schema has no row-level security (06 §4.2), and redemption is anonymous,
/// so this row is what gives the tenant of whoever brings the code.
/// </summary>
public sealed class ActivationCode
{
    /// <summary>The id.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant of the worker.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The worker who activates with it.</summary>
    public Guid EmployeeId { get; set; }

    /// <summary>The HMAC-SHA256 of the code and the employee number with the pepper of the platform (32 bytes, unique).</summary>
    public byte[] CodeHash { get; set; } = [];

    /// <summary>How the code reached the worker.</summary>
    public ActivationChannel Channel { get; set; }

    /// <summary>The end of its 7 days.</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>When the worker activated with it.</summary>
    public DateTime? RedeemedAtUtc { get; set; }

    /// <summary>When human resources revoked it (a new code for the same worker, or a cancelled invitation).</summary>
    public DateTime? RevokedAtUtc { get; set; }

    /// <summary>The one-time passwords sent and typed for it (SEC-027: at most 5; ADR-IMP-005). At 5 the code no longer activates anything.</summary>
    public short Attempts { get; set; }
}

/// <summary>How an activation code reaches the worker (06 ENT-ActivationCode).</summary>
public enum ActivationChannel
{
    /// <summary>In an invitation by e-mail.</summary>
    Email,

    /// <summary>In an invitation by SMS.</summary>
    Sms,

    /// <summary>Printed with its QR, handed over by human resources (the workers without e-mail).</summary>
    Printed,
}
