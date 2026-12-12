using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Tenancy;

/// <summary>The <see cref="ITenantContext"/> of the hosts: the tenant of the current <see cref="TenantScope"/>.</summary>
internal sealed class AmbientTenantContext : ITenantContext
{
    public TenantId? TenantId => TenantScope.Current;
}
