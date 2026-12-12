using System.Data.Common;
using Jornada.Application;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// Sets the tenant of the current scope in the session of every connection that EF Core opens (05 §4.3), right after it opens and before any command runs on it.
/// Outside a tenant scope it sets nothing, and the row-level security predicate then returns no row of a business table (fails closed); the infrastructure
/// tables (<c>plat</c>, <c>outbox</c>...) have no predicate and stay readable. The unit of work, which opens the shared connection itself, sets the same value
/// through <see cref="SessionContextReader"/>.
/// </summary>
internal sealed class TenantSessionContextInterceptor(ITenantContext tenantContext) : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        if (tenantContext.TenantId is { } tenantId)
        {
            SessionContextReader.SetTenant(connection, tenantId);
        }
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is { } tenantId)
        {
            await SessionContextReader.SetTenantAsync(connection, tenantId, cancellationToken).ConfigureAwait(false);
        }
    }
}
