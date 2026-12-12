using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Platform.Tenants;

/// <summary><see cref="ITenantDirectory"/> over <c>plat.Tenant</c>, with the context of the scope.</summary>
internal sealed class TenantDirectory(PlatformDbContext context) : ITenantDirectory
{
    /// <summary>The states of a tenant in operation (06 ENT-Tenant).</summary>
    public static readonly IReadOnlyList<string> Operating = [TenantVocabulary.Trial, TenantVocabulary.Active, TenantVocabulary.Grace];

    public async Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken)
    {
        var ids = await context.Tenants
            .AsNoTracking()
            .Where(static tenant => Operating.Contains(tenant.Status))
            .OrderBy(static tenant => tenant.Id)
            .Select(static tenant => tenant.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. ids.Select(TenantId.From)];
    }

    public async Task<IReadOnlyList<TenantId>> ListWithLedgerAsync(CancellationToken cancellationToken)
    {
        var ids = await context.Tenants
            .AsNoTracking()
            .Where(static tenant => tenant.Status != TenantVocabulary.Purged)
            .OrderBy(static tenant => tenant.Id)
            .Select(static tenant => tenant.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. ids.Select(TenantId.From)];
    }

    public async Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken)
    {
        var tenants = await context.Tenants
            .AsNoTracking()
            .Where(static tenant => Operating.Contains(tenant.Status))
            .OrderBy(static tenant => tenant.Id)
            .Select(static tenant => new { tenant.Id, tenant.DefaultTimeZone })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. tenants.Select(static tenant => new OperatingTenant(TenantId.From(tenant.Id), tenant.DefaultTimeZone))];
    }
}
