using Jornada.Application;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;

namespace Jornada.Worker;

/// <summary>
/// <see cref="IOperatingTenants"/> over the tenant directory of Platform (<see cref="ITenantDirectory.ListOperatingAsync"/>): the tenants that the
/// per-tenant jobs of Integrity run for (BLK-F1-015 part 15d), without Integrity referencing the contracts of Platform (05 §3.4, rule 6).
/// </summary>
/// <param name="directory">The tenants of the platform.</param>
internal sealed class OperatingTenants(ITenantDirectory directory) : IOperatingTenants
{
    public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) => directory.ListOperatingAsync(cancellationToken);
}
