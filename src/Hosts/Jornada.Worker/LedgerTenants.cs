using Jornada.Application;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;

namespace Jornada.Worker;

/// <summary>
/// <see cref="ILedgerTenants"/> over the tenant directory of Platform (<see cref="ITenantDirectory.ListWithLedgerAsync"/>: every tenant but the purged):
/// the tenants that the per-tenant jobs of Integrity run for (BLK-F1-015 part 15d), without Integrity referencing the contracts of Platform (05 §3.4,
/// rule 6).
/// </summary>
/// <param name="directory">The tenants of the platform.</param>
internal sealed class LedgerTenants(ITenantDirectory directory) : ILedgerTenants
{
    public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) => directory.ListWithLedgerAsync(cancellationToken);
}
