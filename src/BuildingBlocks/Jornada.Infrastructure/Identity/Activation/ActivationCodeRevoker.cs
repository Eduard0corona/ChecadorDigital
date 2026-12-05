using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Identity.Activation;

/// <summary>
/// Revokes the activation codes of a worker that are still open (RF-ADM-008, 05 §8.4): what the organization does when the worker already activated, so a
/// sheet printed after the redemption cannot be used (BLK-F1-009 part 9c, MINOR of part 9d-4). Needs no pepper: any host that adds Organization has it.
/// </summary>
public interface IActivationCodeRevoker
{
    /// <summary>
    /// Revokes, at <paramref name="revokedAtUtc"/>, the codes of the worker neither redeemed nor revoked, inside the transaction of the command in progress.
    /// The redeemed code keeps its <c>RedeemedAtUtc</c> and no revocation.
    /// </summary>
    /// <param name="employeeId">The worker, of the tenant of the scope.</param>
    /// <param name="revokedAtUtc">Now.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many codes it revoked.</returns>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope, or no command in progress.</exception>
    Task<int> RevokeOpenAsync(Guid employeeId, DateTime revokedAtUtc, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IActivationCodeRevoker"/> over <see cref="ActivationCodeDbContext"/>, with the permissions of the API and the worker on the table:
/// <c>UPDATE</c> of <c>RevokedAtUtc</c>, filtered by the columns they may read (db/security/050_identity.sql; the worker is a member of
/// <c>jornada_app_role</c>).
/// </summary>
internal sealed class ActivationCodeRevoker(ActivationCodeDbContext context, UnitOfWorkConnection unitOfWork, ITenantContext tenantContext) : IActivationCodeRevoker
{
    public Task<int> RevokeOpenAsync(Guid employeeId, DateTime revokedAtUtc, CancellationToken cancellationToken)
    {
        var tenant = (tenantContext.TenantId ?? throw new InvalidOperationException("An activation code is revoked inside the scope of a tenant.")).Value;
        if (unitOfWork.CurrentTransaction is null)
        {
            // Outside a command the revocation would commit on its own, apart from the change that called for it.
            throw new InvalidOperationException("An activation code is revoked inside the transaction of a command.");
        }

        if (revokedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The moment of the revocation is UTC.", nameof(revokedAtUtc));
        }

        return context.ActivationCodes
            .Where(row => row.TenantId == tenant && row.EmployeeId == employeeId && row.RedeemedAtUtc == null && row.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.RevokedAtUtc, revokedAtUtc), cancellationToken);
    }
}
