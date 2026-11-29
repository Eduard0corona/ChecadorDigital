using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// The whole run of 06 §9.1 against one database: the module migrations in order, the security scripts in one transaction, and the row-level security gate.
/// Seeds (<c>db/seed</c>) join with the blocks that need them.
/// </summary>
/// <param name="migrations">The module migrations (none yet).</param>
public sealed class DatabaseMigrator(IEnumerable<ISchemaMigration> migrations)
{
    /// <summary>Runs the migrations, the security scripts and the gate.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>What was applied.</returns>
    /// <exception cref="RlsCoverageException">The database has a table with <c>TenantId</c> that row-level security does not cover.</exception>
    public async Task<MigrationReport> MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var ordered = migrations.OrderBy(static migration => migration.Order).ToList();
        foreach (var migration in ordered)
        {
            await migration.ApplyAsync(connectionString, cancellationToken).ConfigureAwait(false);
        }

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var scripts = await SecurityScriptsReader.ApplyAsync(connection, cancellationToken).ConfigureAwait(false);

        var uncovered = await RlsCoverageReader.FindUncoveredAsync(connection, cancellationToken).ConfigureAwait(false);
        var unlistedExempt = await RlsCoverageReader.FindUnlistedExemptAsync(connection, cancellationToken).ConfigureAwait(false);
        if (uncovered.Count > 0 || unlistedExempt.Count > 0)
        {
            throw new RlsCoverageException(uncovered, unlistedExempt);
        }

        return new MigrationReport(ordered.Count, scripts);
    }
}

/// <summary>What a run of the migrator applied.</summary>
/// <param name="ModuleMigrations">Module migrations applied.</param>
/// <param name="SecurityScripts">Security scripts run.</param>
public sealed record MigrationReport(int ModuleMigrations, int SecurityScripts);
