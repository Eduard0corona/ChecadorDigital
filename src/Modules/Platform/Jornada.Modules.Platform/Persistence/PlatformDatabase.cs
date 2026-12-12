using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Platform.Persistence;

/// <summary>The migrations of the <c>plat</c> schema and the synchronization of the catalogue of roles from <see cref="PermissionMatrix"/> (06 ENT-Role).</summary>
internal static class PlatformDatabase
{
    public static DbContextOptions<PlatformDbContext> Options(string connectionString) => new DbContextOptionsBuilder<PlatformDbContext>()
        .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, PlatformModule.Schema))
        .Options;

    /// <summary>Applies the migrations, then makes <c>plat.Role</c> and <c>plat.RolePermission</c> equal to the code, in one transaction.</summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new PlatformDbContext(Options(connectionString));
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await SynchronizeRolesAsync(context, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds, updates and removes rows until both tables hold exactly the roles of <see cref="Roles"/> and the cells of the matrix.</summary>
    public static async Task SynchronizeRolesAsync(PlatformDbContext context, CancellationToken cancellationToken)
    {
        var roles = await context.Roles.ToDictionaryAsync(static role => role.Code, StringComparer.Ordinal, cancellationToken).ConfigureAwait(false);
        var cells = await context.RolePermissions.ToListAsync(cancellationToken).ConfigureAwait(false);

        var wantedCells = PermissionMatrix.Definitions
            .SelectMany(static definition => definition.Grants.Select(grant => (Role: grant.Role.Code, Permission: definition.Permission.Value, Scope: grant.Scope.ToString())))
            .ToDictionary(static cell => (cell.Role, cell.Permission), static cell => cell.Scope);

        // The cells first: a role that goes away must lose its cells before (the key is Restrict).
        foreach (var cell in cells)
        {
            if (!wantedCells.TryGetValue((cell.RoleCode, cell.Permission), out var scope))
            {
                context.RolePermissions.Remove(cell);
            }
            else
            {
                cell.DefaultScope = scope;
                wantedCells.Remove((cell.RoleCode, cell.Permission));
            }
        }

        foreach (var stale in roles.Values.Where(static role => Roles.Find(role.Code) is null))
        {
            context.Roles.Remove(stale);
        }

        foreach (var role in Roles.All)
        {
            if (!roles.TryGetValue(role.Code, out var record))
            {
                record = new RoleRecord { Code = role.Code };
                context.Roles.Add(record);
            }

            record.Name = role.Name;
            record.RequiresMfa = role.RequiresMfa;
            record.IsDerived = role.IsDerived;
            record.AggregatesOnly = role.AggregatesOnly;
        }

        context.RolePermissions.AddRange(wantedCells.Select(static cell => new RolePermissionRecord { RoleCode = cell.Key.Role, Permission = cell.Key.Permission, DefaultScope = cell.Value }));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
