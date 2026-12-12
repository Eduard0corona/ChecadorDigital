using Jornada.Modules.Platform;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>plat</c> schema and the synchronization of the catalogue of roles from <c>PermissionMatrix</c> (06 ENT-Role: the code is the
/// source of truth; the tables serve SQL audit queries). First in the order of 06 §9.1.
/// </summary>
internal sealed class PlatformSchemaMigration : ISchemaMigration
{
    /// <summary>First in the order of 06 §9.1 (plat, identity, org, …).</summary>
    public int Order => 10;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => PlatformModule.MigrateAsync(connectionString, cancellationToken);
}
