namespace Jornada.Application;

/// <summary>
/// A read that sees the whole database at one point in time (05 §11.3, §11.4): the authority export reads the facts of several modules, page after page,
/// and every one of them must be of the same moment as the cut by <c>seq</c> it declares, whatever the punches and the recalculations commit meanwhile.
/// </summary>
/// <remarks>
/// <para>
/// THE IMPLEMENTATION OF THE HOSTS (BLK-F1-029 part 29g-2) is <c>SqlSnapshotReader</c> of Jornada.Infrastructure, registered by
/// <c>AddJornadaPersistence</c>: the shared connection of the scope with a transaction under <c>SNAPSHOT</c> isolation that every module context of the
/// scope joins, so every query of the read sees the committed rows as of its first one, and none of them waits for a write (row versions). The tenant of
/// the scope is set in the session, as for a command.
/// </para>
/// <para>
/// A read only: whatever the read writes is rolled back when it ends, done or failed, and a command sent from inside it is refused, as a nested command is
/// (the <see cref="IUnitOfWork"/> contract, point 3). A read never starts inside a command.
/// </para>
/// </remarks>
public interface ISnapshotReader
{
    /// <summary>Runs <paramref name="read"/> over one snapshot of the database. See the type remarks.</summary>
    /// <typeparam name="T">What the read gives.</typeparam>
    /// <param name="read">The read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>What <paramref name="read"/> gave.</returns>
    /// <exception cref="InvalidOperationException">A command or another read of the scope is in progress.</exception>
    Task<T> ReadAsync<T>(Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken);
}
