using Jornada.Modules.Compliance;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>compl</c> schema (06 §3.4: today <c>compl.TenantDataKey</c>, the data keys of the envelope encryption, ADR-004), with their history
/// in <c>compl.__EFMigrationsHistory</c>. 06 §9.1: after <c>plat</c>, <c>identity</c> and <c>org</c>; <c>db/security</c> then covers its tables with row-level
/// security and the permissions of their class.
/// </summary>
internal sealed class ComplianceSchemaMigration : ISchemaMigration
{
    /// <summary>Fourth in the order of 06 §9.1 (plat, identity, org, compl, …).</summary>
    public int Order => 40;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => ComplianceModule.MigrateAsync(connectionString, cancellationToken);
}
