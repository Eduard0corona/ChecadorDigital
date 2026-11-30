using Jornada.Infrastructure.Identity;

namespace Jornada.Identity.Security;

/// <summary>Whether an account must sign in with a second factor (SEC-024, 05 §8.3).</summary>
internal interface IMfaPolicy
{
    Task<bool> IsRequiredAsync(JornadaUser user, CancellationToken cancellationToken);
}

/// <summary>
/// SUPUESTO: SEC-024 makes the second factor mandatory for the roles with access to data of others (Jefe, RH, Admin, Nómina, Auditor, DeviceAdmin,
/// ExecutiveViewer, Superadmin). Those roles live in <c>org.RoleAssignment</c> (BLK-F0-007, which depends on this block); until they exist, every account
/// that signs in at the identity provider must have one. It is the conservative reading: today only staff sign in with a password (UX-130), and workers
/// get their own methods with the activation (BLK-F1-009), when this policy reads the roles.
/// </summary>
internal sealed class EveryAccountRequiresMfa : IMfaPolicy
{
    public Task<bool> IsRequiredAsync(JornadaUser user, CancellationToken cancellationToken) => Task.FromResult(true);
}
