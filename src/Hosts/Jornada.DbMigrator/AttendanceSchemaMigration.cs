using Jornada.Modules.Attendance;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>att</c> schema (06 §3.7: today the calculated workdays, the queue of their recalculation and the missing punches of
/// BLK-F1-017), with their history in <c>att.__EFMigrationsHistory</c>. 06 §9.1: after <c>time</c>; <c>db/security</c> then covers its tables with
/// row-level security and the permissions of their class (projections, 06 §5.1).
/// </summary>
internal sealed class AttendanceSchemaMigration : ISchemaMigration
{
    /// <summary>Seventh in the order of 06 §9.1 (plat, identity, org, compl, sched, time, att, …).</summary>
    public int Order => 70;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => AttendanceModule.MigrateAsync(connectionString, cancellationToken);
}
