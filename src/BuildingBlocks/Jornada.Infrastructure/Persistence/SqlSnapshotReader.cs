using System.Data;
using Jornada.Application;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// The <see cref="ISnapshotReader"/> of the hosts (BLK-F1-029 part 29g-2): the shared connection of the scope (<see cref="UnitOfWorkConnection"/>) with a
/// transaction under <c>SNAPSHOT</c> isolation, which every module context of the scope joins (05 §3.5, §11.4). SQL Server takes the snapshot at the first
/// read of the transaction, not at its beginning, and keeps it until the end: every later query sees the rows committed before that first read, whatever
/// commits meanwhile. The database must allow it (<c>ALLOW_SNAPSHOT_ISOLATION ON</c>: on by default in Azure SQL Database; the migrator turns it on in a
/// SQL Server that has it off).
/// </summary>
/// <remarks>
/// It always rolls back: a read keeps nothing. A command sent from inside the read finds the transaction of the read and is refused as a nested one
/// (<see cref="SqlUnitOfWork"/>), so no write of a command ever runs under <c>SNAPSHOT</c>, where an update conflict would fail it. An integration event
/// added inside it is refused by the outbox, and what the contexts of the scope track is forgotten at its end, so a later command of the scope neither
/// publishes nor saves anything of the read.
/// </remarks>
internal sealed class SqlSnapshotReader(UnitOfWorkConnection connection, ITenantContext tenantContext) : ISnapshotReader
{
    /// <inheritdoc />
    public async Task<T> ReadAsync<T>(Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (connection.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "A snapshot read was started inside a command or another read of the same scope: run it in a scope of its own, outside any transaction.");
        }

        // As in a command (SqlUnitOfWork.RunCoreAsync), BeginAsync is inside the try: a connection it opened is closed even when it fails half-way, so the
        // scope never reuses it without the tenant in its session.
        try
        {
            await connection.BeginAsync(tenantContext.TenantId, cancellationToken, IsolationLevel.Snapshot).ConfigureAwait(false);
            var result = await read(cancellationToken).ConfigureAwait(false);
            await connection.RollbackAsync().ConfigureAwait(false);
            return result;
        }
        finally
        {
            // A read that failed is rolled back here: disposing a transaction that did not commit rolls it back.
            connection.ForgetTracked();
            await connection.EndAsync().ConfigureAwait(false);
        }
    }
}
