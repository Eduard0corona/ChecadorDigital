using Jornada.Modules.Organization;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>org</c> schema (06 §3.3: today <c>org.RoleAssignment</c>, 05 §4.6), with their history in <c>org.__EFMigrationsHistory</c>.
/// 06 §9.1: after <c>plat</c> and <c>identity</c>; <c>db/security</c> then covers its tables with row-level security and the permissions of their class.
/// </summary>
internal sealed class OrganizationSchemaMigration : ISchemaMigration
{
    /// <summary>Third in the order of 06 §9.1 (plat, identity, org, …).</summary>
    public int Order => 30;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => OrganizationModule.MigrateAsync(connectionString, cancellationToken);
}
