using Jornada.Modules.Reporting;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>rep</c> schema (06 §3.11: today the daily fact of each worker, BLK-F1-017 part 17f-1), with their history in
/// <c>rep.__EFMigrationsHistory</c>. 06 §9.1: after <c>integ</c>; <c>db/security</c> then covers its tables with row-level security and the
/// permissions of their class (projections, 06 §5.1).
/// </summary>
internal sealed class ReportingSchemaMigration : ISchemaMigration
{
    /// <summary>After <c>integ</c> (100) and before <c>outbox</c> (900) in the order of 06 §9.1 (…, att, req, notif, integ, rep, api/outbox).</summary>
    public int Order => 110;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => ReportingModule.MigrateAsync(connectionString, cancellationToken);
}
