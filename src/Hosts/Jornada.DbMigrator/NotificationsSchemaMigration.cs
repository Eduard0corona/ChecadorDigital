using Jornada.Modules.Notifications;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>notif</c> schema (06 §3.9: today the notifications and their deliveries, BLK-F1-021 part 21b), with their history in
/// <c>notif.__EFMigrationsHistory</c>. 06 §9.1: after <c>req</c>; <c>db/security</c> then covers its tables with row-level security and the permissions of
/// their class (suppressible: only the retention role deletes them, 06 §8).
/// </summary>
internal sealed class NotificationsSchemaMigration : ISchemaMigration
{
    /// <summary>Ninth in the order of 06 §9.1 (plat, identity, org, compl, sched, time, att, req, notif, integ, …).</summary>
    public int Order => 90;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => NotificationsModule.MigrateAsync(connectionString, cancellationToken);
}
