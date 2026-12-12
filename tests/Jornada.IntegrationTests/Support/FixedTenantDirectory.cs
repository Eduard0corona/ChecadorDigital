using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The tenants of a composition of the worker without the Platform module: the ones a test gives, none by default, all in operation, all with a ledger and
/// all in the default zone of <c>plat.Tenant</c>.
/// </summary>
internal sealed class FixedTenantDirectory(params TenantId[] tenants) : ITenantDirectory
{
    public Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TenantId>>(tenants);

    public Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OperatingTenant>>([.. tenants.Select(static tenant => new OperatingTenant(tenant, "America/Mexico_City"))]);

    public Task<IReadOnlyList<TenantId>> ListWithLedgerAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TenantId>>(tenants);
}
