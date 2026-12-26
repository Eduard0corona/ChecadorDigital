using Jornada.Infrastructure.Persistence;
using System.Reflection;
using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// The whole run of 06 §9.1 against one database: the module migrations in order; snapshot isolation allowed (05 §11.4, <see cref="SnapshotIsolationReader"/>);
/// the security scripts and the permissions and triggers generated from the classification of the tables, in one transaction; the SQL audit of the
/// append-only tables; the gates of row-level security coverage and of table classification; only when the gates pass, the seeds of the global
/// catalogues (<c>db/seed</c>), in one transaction; and last, after the last change of modules, the signed procedures of <c>retention</c> signed again
/// (<see cref="RetentionProceduresReader"/>, one transaction) and the verification of their signatures (<see cref="RetentionSignatureReader"/>).
/// </summary>
/// <param name="migrations">The module migrations (none yet).</param>
/// <param name="classification">The classification of the tables (default: <c>db/security/table-classes.json</c>; the tests pass their own).</param>
/// <param name="retention">The inventory of the signed procedures (default: <c>db/retention</c>; the tests pass their own).</param>
public sealed class DatabaseMigrator(IEnumerable<ISchemaMigration> migrations, TableClassification? classification = null, RetentionInventory? retention = null)
{
    private readonly TableClassification _classification = classification ?? TableClassification.Embedded;

    private readonly RetentionInventory _retention = retention ?? RetentionInventory.Embedded;

    /// <summary>Runs the migrations, the security, the audit and the gates.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>What was applied.</returns>
    /// <exception cref="SecurityGateException">The database has a table that row-level security or the classification does not cover.</exception>
    /// <exception cref="RetentionSignatureException">The signatures or the permissions of <c>retention</c> do not match the inventory of ADR-IMP-015.</exception>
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
        await SnapshotIsolationReader.AllowAsync(connection, cancellationToken).ConfigureAwait(false);
        var catalog = await TableCatalogReader.ReadAsync(connection, null, cancellationToken).ConfigureAwait(false);
        var generated = PermissionScriptBuilder.Build(_classification, catalog);
        var scripts = await SecurityScriptsReader.ApplyAsync(connection, generated, cancellationToken).ConfigureAwait(false);

        var appendOnly = _classification.Rules.Values
            .Where(rule => rule.Class == TableClass.AppendOnly && catalog.TryGetValue(rule.Table, out var shape) && !shape.IsHistory)
            .Select(static rule => rule.Table)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var audited = await AuditSpecificationReader.ApplyAsync(connection, appendOnly, cancellationToken).ConfigureAwait(false);

        var uncovered = await RlsCoverageReader.FindUncoveredAsync(connection, cancellationToken).ConfigureAwait(false);
        var unlistedExempt = await RlsCoverageReader.FindUnlistedExemptAsync(connection, cancellationToken).ConfigureAwait(false);
        var unclassified = catalog
            .Where(pair => !pair.Value.IsHistory && !IsExempt(pair.Key) && !IsMigrationsHistory(pair.Key) && !_classification.Rules.ContainsKey(pair.Key))
            .Select(static pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (uncovered.Count > 0 || unlistedExempt.Count > 0 || unclassified.Count > 0)
        {
            throw new SecurityGateException(uncovered, unlistedExempt, unclassified);
        }

        var seeds = await SeedScriptsReader.ApplyAsync(connection, cancellationToken).ConfigureAwait(false);

        // 06 §9.1: after the last change of modules and before declaring the deployment ready. Signing again needs nothing but the catalog; the
        // verification reads it again from scratch, so a failure of either stops the deployment.
        var signed = await RetentionProceduresReader.ApplyAsync(connection, _retention, _classification, catalog, cancellationToken).ConfigureAwait(false);
        await RetentionSignatureReader.VerifyAsync(connection, _retention, _classification, catalog, signed.NotRotated, cancellationToken).ConfigureAwait(false);
        var version = typeof(DatabaseMigrator).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        return new MigrationReport(
            ordered.Count, scripts, audited, seeds, signed.Deployed.Count, signed.Retired, new RetentionEvidence(_retention.Sha256, version, signed.Certificates));
    }

    // <schema>.__EFMigrationsHistory of each module context: the migrator writes it, the application gets no permission on it, so it is not classified.
    private static bool IsMigrationsHistory(string table) =>
        table.EndsWith("." + TenantDbContext.MigrationsHistoryTableName, StringComparison.OrdinalIgnoreCase);

    private static bool IsExempt(string table) =>
        RlsCoverageReader.ExemptSchemas.Contains(table[..table.IndexOf('.', StringComparison.Ordinal)], StringComparer.OrdinalIgnoreCase);
}

/// <summary>What a run of the migrator applied.</summary>
/// <param name="ModuleMigrations">Module migrations applied.</param>
/// <param name="SecurityScripts">Embedded security scripts run (the generated permissions and triggers run with them).</param>
/// <param name="AuditApplied">Whether the SQL audit specification was applied (not on Azure SQL Database, where the infrastructure configures it).</param>
/// <param name="Seeds">Embedded seeds run (<c>db/seed</c>).</param>
/// <param name="SignedProcedures">Procedures of <c>retention</c> signed again and verified.</param>
/// <param name="RetiredCertificates">Certificates of <c>retention</c> that the inventory no longer lists and that were dropped clean, by name.</param>
/// <param name="Retention">The deployment evidence of the signing step (PA-108), verified before the deployment is declared ready.</param>
public sealed record MigrationReport(
    int ModuleMigrations, int SecurityScripts, bool AuditApplied, int Seeds, int SignedProcedures, IReadOnlyList<string> RetiredCertificates, RetentionEvidence Retention);

/// <summary>The deployment evidence of the signing step (resolution of the owner of 23-dic-2026 on #515, PA-108).</summary>
/// <param name="InventorySha256">The version of the inventory (<see cref="RetentionInventory.Sha256"/>).</param>
/// <param name="MigratorVersion">The informational version of the migrator.</param>
/// <param name="Certificates">Each certificate made, with its public thumbprint, serial number and the procedures it signed.</param>
public sealed record RetentionEvidence(string InventorySha256, string MigratorVersion, IReadOnlyList<RetentionCertificateEvidence> Certificates);
