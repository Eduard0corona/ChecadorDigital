using Jornada.Modules.Requests;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>req</c> schema (06 §3.8: today the steps of the approvals, BLK-F1-019 part 19h-1), with their history in
/// <c>req.__EFMigrationsHistory</c>. 06 §9.1: after <c>att</c>; <c>db/security</c> then covers its tables with row-level security and the permissions of
/// their class (configuration and requests, 06 §5.1).
/// </summary>
internal sealed class RequestsSchemaMigration : ISchemaMigration
{
    /// <summary>Eighth in the order of 06 §9.1 (plat, identity, org, compl, sched, time, att, req, …).</summary>
    public int Order => 80;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => RequestsModule.MigrateAsync(connectionString, cancellationToken);
}
