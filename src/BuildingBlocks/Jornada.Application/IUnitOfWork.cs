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
/// NOTE FOR BLK-F0-004 (persistence). It replaces nothing: there is no default implementation and no pass-through is registered
/// unless a test opts in with <c>AddPassThroughUnitOfWork</c>. It may change the shape of this interface (for example to share a
/// connection and a transaction across the module DbContexts, 05 §3.5) and must then update this contract, ship a reusable
/// contract test that checks the four points above (commit only on success, rollback on failure and on exception, nested
/// calls, retries), and fail at host start in Production if the registered unit of work is the pass-through one. When it
/// decides nested calls it must also decide their audit entries: today a nested command is audited before the outer commit
/// (remarks of AuditBehavior); defer those entries to the outer commit, or refuse nested calls, before any sink writes
/// <c>compl.AuditEntry</c>.
/// </para>
/// </remarks>
public interface IUnitOfWork
{
    /// <summary>Runs <paramref name="action"/> inside a transaction. See the type remarks for the commit/rollback contract.</summary>
    Task<Result<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken);
}
