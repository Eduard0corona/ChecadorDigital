namespace Jornada.DbMigrator;

/// <summary>
/// The EF Core migrations of one module (06 §9.1): applied in <see cref="Order"/>, before the security scripts. Each module block registers its own; none
/// exists yet (BLK-F0-004 delivers the persistence base, not business tables).
/// </summary>
public interface ISchemaMigration
{
    /// <summary>The position in the order of 06 §9.1: plat, identity, org, compl, sched, time, att, req, notif, integ, rep, api/outbox.</summary>
    int Order { get; }

    /// <summary>Applies the pending migrations of the module.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task ApplyAsync(string connectionString, CancellationToken cancellationToken);
}
