using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;

namespace Jornada.IntegrationTests.Support;

/// <summary>The tenants in operation of a composition of the worker without the Platform module: the ones a test gives, none by default.</summary>
internal sealed class FixedTenantDirectory(params TenantId[] tenants) : ITenantDirectory
{
    public Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TenantId>>(tenants);
}
