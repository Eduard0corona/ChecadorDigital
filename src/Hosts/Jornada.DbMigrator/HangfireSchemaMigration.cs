using Hangfire.SqlServer;
using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// Installs or upgrades the Hangfire storage in the <c>hangfire</c> schema (ADR-012). The hosts run Hangfire without creating its schema (their identities have
/// no DDL, SEC-004), so the migrator, which runs as <c>jornada_migrator</c> in the deployment window, installs it.
/// </summary>
internal sealed class HangfireSchemaMigration : ISchemaMigration
{
    /// <summary>Right after the outbox (06 §9.1: the infrastructure schemas go after the modules and before db/security).</summary>
    public int Order => 910;

    /// <inheritdoc />
    public async Task ApplyAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        SqlServerObjectsInstaller.Install(connection, JobsSchema.Name, enableHeavyMigrations: true);
    }
}

/// <summary>The schema of the Hangfire storage, as the hosts configure it.</summary>
internal static class JobsSchema
{
    public const string Name = Microsoft.Extensions.DependencyInjection.JobsServiceCollectionExtensions.HangfireSchema;
}
