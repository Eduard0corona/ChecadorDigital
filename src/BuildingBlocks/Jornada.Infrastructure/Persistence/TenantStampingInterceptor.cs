using Jornada.Application;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// Before EF Core saves, stamps the tenant of the context on every new <see cref="ITenantOwned"/> entity that has none, and throws for any added, modified or
/// deleted tenant-owned entity of another tenant, or when there is no tenant scope at all (05 §4.3). A row can never be written to, or moved into, another
/// tenant through EF; the block predicates of row-level security refuse the same in the database (error 33504).
/// </summary>
internal sealed class TenantStampingInterceptor(ITenantContext tenantContext) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException(
                $"Saving {entry.Metadata.DisplayName()} needs a tenant scope and there is none: the tenant comes from the validated token, or from the message or job "
                + "in the Worker (05 §4.3).");
            var property = entry.Property(nameof(ITenantOwned.TenantId));
            if (entry.State == EntityState.Added)
            {
                var current = (TenantId)property.CurrentValue!;
                if (current == default)
                {
                    property.CurrentValue = tenantId;
                }
                else if (current != tenantId)
                {
                    throw OtherTenant(entry);
                }
            }
            else if ((TenantId)property.OriginalValue! != tenantId || (TenantId)property.CurrentValue! != tenantId)
            {
                throw OtherTenant(entry);
            }
        }
    }

    private static InvalidOperationException OtherTenant(EntityEntry entry) =>
        new($"{entry.Metadata.DisplayName()} belongs to another tenant than the scope ({entry.State}): a row is never written to, or moved into, another tenant "
            + "(05 §4.3).");
}
