using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Platform.Tenants;

/// <summary><see cref="ITenantTimeZones"/> over <c>plat.Tenant</c>, with the context of the scope (it joins the transaction of a command).</summary>
internal sealed class TenantTimeZones(PlatformDbContext context) : ITenantTimeZones
{
    public Task<string?> FindDefaultTimeZoneAsync(TenantId tenant, CancellationToken cancellationToken) =>
        context.Tenants
            .AsNoTracking()
            .Where(row => row.Id == tenant.Value)
            .Select(static row => row.DefaultTimeZone)
            .SingleOrDefaultAsync(cancellationToken);
}
