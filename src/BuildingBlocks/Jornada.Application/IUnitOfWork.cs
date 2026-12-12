using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// The only thing the transaction decorator needs from persistence (05 §3.5).
/// </summary>
/// <remarks>
/// <para>
/// CONTRACT. Every implementation must honor it; the dispatcher delegates the whole transaction to it, so nothing above this
/// interface enforces it.
/// </para>
/// <list type="number">
/// <item>Commit ONLY when <c>action</c> returns a successful result. A failed <see cref="Result{TValue}"/> rolls back and is
/// returned untouched (the very same instance): a business failure is not an exception.</item>
/// <item>An exception thrown by <c>action</c>, or cancellation, rolls back and is rethrown as the same instance (never swallowed
/// and never wrapped).</item>
/// <item>Nested calls. A command sent from inside a handler (a nested <c>IDispatcher.Send</c> in the same scope) reaches this
/// method while a transaction is open. It must JOIN that transaction: no second transaction or connection, and no commit of its
/// own; only the outermost call commits. A failed result or an exception of the nested call marks the whole transaction
/// rollback-only, so partial work of a failed nested command is never committed even if the outer handler ignores the failure.
/// An implementation may instead refuse nested calls with an <see cref="InvalidOperationException"/>; it must not open an
/// independent transaction.</item>
/// <item>An implementation with a retrying execution strategy may run <c>action</c> again, so <c>action</c> must be safe to
/// repeat (handlers already must be: they load, decide and save).</item>
/// </list>
/// <para>
/// THE IMPLEMENTATION OF THE HOSTS (BLK-F0-004) is <c>SqlUnitOfWork</c> of Jornada.Infrastructure, registered by <c>AddJornadaPersistence</c>:
/// one connection and one SQL transaction per command, shared by the module contexts of the scope (05 §3.5). It REFUSES nested calls
/// (point 3), so the audit of a nested command written before an outer commit does not arise with it, except inside the transaction of an
/// integration event consumer (BLK-F0-005), where a command the consumer sends JOINS it with the rollback-only semantics above; it has no retrying execution
/// strategy (point 4). A Production host refuses to start with the pass-through unit of work or with none. The reusable contract test
/// of the four points is <c>UnitOfWorkContractTests</c> (tests/Jornada.IntegrationTests): a new implementation derives from it.
/// </para>
/// </remarks>
public interface IUnitOfWork
{
    /// <summary>Runs <paramref name="action"/> inside a transaction. See the type remarks for the commit/rollback contract.</summary>
    Task<Result<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken);

    /// <summary>
    /// When the caller runs JOINED to an outer transaction that is still open (point 3), defers <paramref name="onOuterEnd"/> to the end of that
    /// transaction and returns <c>true</c>; the callback receives whether it committed. Otherwise returns <c>false</c> and the caller acts at once (the
    /// transaction of its command already ended). The audit uses it, so the entry of a joined command never says "succeeded" for work that was then
    /// rolled back (05 §13.3, SEC-045).
    /// </summary>
    /// <remarks>The default defers nothing: an implementation that refuses nested calls, or opens no transaction, never has an outer one open.</remarks>
    /// <param name="onOuterEnd">What to do when the outer transaction ends; the argument says whether it committed.</param>
    bool TryDeferToOuterTransaction(Func<bool, ValueTask> onOuterEnd) => false;

    /// <summary>
    /// Tells the unit of work that a command of this scope failed, wherever in the pipeline: a validator that rejected it before it reached
    /// <see cref="ExecuteInTransactionAsync{T}"/>, for one. When an outer transaction is open (the command ran joined to it, point 3), that transaction
    /// becomes rollback-only, as for a failure inside it; otherwise nothing happens. The dispatcher calls it for every command that fails or throws.
    /// </summary>
    /// <remarks>The default does nothing: an implementation that refuses nested calls never has an outer transaction open.</remarks>
    void OnCommandFailed()
    {
    }
}
