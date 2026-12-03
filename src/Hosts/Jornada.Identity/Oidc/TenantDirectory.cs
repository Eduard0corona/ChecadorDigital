using System.Globalization;
using System.Text.Json;
using Jornada.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Identity.Oidc;

/// <summary>The names of the tenants a person chooses from (UX-130, choice of tenant).</summary>
internal interface ITenantDirectory
{
    /// <summary>A display name for each tenant.</summary>
    Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> tenants, CancellationToken cancellationToken);
}

/// <summary>
/// The commercial name of each tenant (06 ENT-Tenant <c>DisplayName</c>), read from the view <c>plat.TenantName</c>: the minimal view of 05 §4.4 that
/// <c>jornada_identity</c> may read (<c>db/security/060_platform.sql</c>), with the id and the name and nothing else of the tenant.
/// </summary>
/// <remarks>
/// SUPUESTO: a tenant without a row in <c>plat.Tenant</c> is shown as "Empresa" and the start of its id. Every tenant created by the assisted onboarding
/// (<c>POST /platform/tenants</c>, BLK-F1-002 part 2f) has its row; the tenants of the tests and of the local seed, which existed before it, do not.
/// </remarks>
internal sealed class SqlTenantDirectory(JornadaIdentityDbContext db) : ITenantDirectory
{
    public async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> tenants, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenants);
        var names = new Dictionary<Guid, string>(tenants.Count);
        if (tenants.Count > 0)
        {
            // One parameter with every id (OPENJSON), whatever their number.
            var ids = JsonSerializer.Serialize(tenants);
            var rows = await db.Database
                .SqlQuery<TenantName>($"SELECT Id, DisplayName FROM plat.TenantName WHERE Id IN (SELECT CAST([value] AS uniqueidentifier) FROM OPENJSON({ids}))")
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in rows)
            {
                names[row.Id] = row.DisplayName;
            }
        }

        foreach (var tenant in tenants)
        {
            names.TryAdd(tenant, Unnamed(tenant));
        }

        return names;
    }

    private static string Unnamed(Guid tenant) => "Empresa " + tenant.ToString("N", CultureInfo.InvariantCulture)[..8].ToUpperInvariant();

    /// <summary>A row of <c>plat.TenantName</c>.</summary>
    private sealed record TenantName(Guid Id, string DisplayName);
}
