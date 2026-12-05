using Jornada.Modules.TimeTracking;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>time</c> schema (06 §3.5: the punches of BLK-F1-006 and the attempts, projections, notes and changes of status beside them),
/// with their history in <c>time.__EFMigrationsHistory</c>. 06 §9.1: after <c>plat</c>, <c>identity</c>, <c>org</c>, <c>compl</c> and <c>sched</c>;
/// <c>db/security</c> then covers its tables with row-level security and the permissions of their class (<c>time.Punch</c> is append-only).
/// </summary>
internal sealed class TimeTrackingSchemaMigration : ISchemaMigration
{
    /// <summary>Sixth in the order of 06 §9.1 (plat, identity, org, compl, sched, time, …).</summary>
    public int Order => 60;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => TimeTrackingModule.MigrateAsync(connectionString, cancellationToken);
}
