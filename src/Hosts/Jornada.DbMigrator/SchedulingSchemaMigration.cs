using Jornada.Modules.Scheduling;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>sched</c> schema (06 §3.5: today the schedule templates and their versions, <c>sched.WorkSchedule</c> and
/// <c>sched.WorkScheduleVersion</c>), with their history in <c>sched.__EFMigrationsHistory</c>. 06 §9.1: after <c>compl</c>, before <c>time</c>;
/// <c>db/security</c> then covers its tables with row-level security and the permissions of their class (the versions are content-immutable).
/// </summary>
internal sealed class SchedulingSchemaMigration : ISchemaMigration
{
    /// <summary>Fifth in the order of 06 §9.1 (plat, identity, org, compl, sched, time, …).</summary>
    public int Order => 50;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => SchedulingModule.MigrateAsync(connectionString, cancellationToken);
}
