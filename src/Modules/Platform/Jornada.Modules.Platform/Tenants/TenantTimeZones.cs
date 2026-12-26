using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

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

    public async Task<Instant?> FindCreatedAtAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var created = await context.Tenants
            .AsNoTracking()
            .Where(row => row.Id == tenant.Value)
            .Select(static row => (DateTime?)row.CreatedAtUtc)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return created is { } utc ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)) : null;
    }
}
