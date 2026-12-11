using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// The tenants whose ledger is still kept (every one but the purged), for the per-tenant jobs of Integrity, which may not consume the contracts of
/// Platform: Integrity depends on no module (05 §3.4, rule 6), yet <c>AnchorDailyRootsJob</c> runs once per tenant (05 §5.6, §9.2). The worker host
/// implements it with the tenant directory of Platform, as the API host implements <see cref="Authorization.ITenantMembers"/> for the modules that may
/// not map the schema of the identity.
/// </summary>
/// <remarks>
/// Not only the tenants in operation: a tenant suspended, cancelled or in its offboarding no longer punches, but its ledger stays until the purge
/// (05 §9.2, RF-PLT-005), and every entry of it needs the anchor of its day (05 §5.6, SEC-007).
/// </remarks>
public interface ILedgerTenants
{
    /// <summary>The tenants with a ledger, in the order of their identifiers.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken);
}
