using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// The <see cref="IUnitOfWork"/> of the hosts (05 §3.5): one connection and one SQL transaction per command, shared by every module context of the scope. It
/// writes the integration events of the command (<see cref="IOutbox"/>) in its transaction right before the commit, and honors the contract of
/// <see cref="IUnitOfWork"/>: it commits only a successful result; a failed result rolls back and comes back as the same instance; an
/// exception or a cancellation rolls back and is rethrown as the same instance (a failure of the rollback itself never replaces it).
/// </summary>
/// <remarks>
/// <para>Nested calls (point 3 of the contract) are REFUSED with <see cref="InvalidOperationException"/>, before anything runs: a command does not send another
/// command inside its transaction. That also settles the audit of nested commands that the contract asked BLK-F0-004 to decide (an entry written before an
/// outer commit that later rolls back): there is no nested command to audit.</para>
/// <para>The one exception is the transaction of an integration event consumer (<see cref="ExecuteConsumerTransactionAsync"/>, BLK-F0-005): a command the
/// consumer sends JOINS it, as point 3 describes, so the effect of the command and the inbox record of the delivery commit together or not at all. The
/// command does not commit on its own; a failed result or an exception of the command marks the transaction rollback-only, and the delivery rolls back
/// with <see cref="ConsumerCommandFailedException"/> and is retried even if the consumer ignored the failure. A command sent from inside that joined
/// command is still refused. A command of the consumer that a validator rejects, before it reaches this unit of work, makes the transaction rollback-only
/// too (<see cref="OnCommandFailed"/>, called by the dispatcher). The audit entry of a joined command waits for the end of the transaction of the consumer
/// (<see cref="TryDeferToOuterTransaction"/>): written if it commits; if it rolls back, a success is dropped and a failure is written.</para>
/// <para>No retrying execution strategy (point 4): a transient failure surfaces as an exception and the command fails. SUPUESTO: retries of transient faults
/// of Azure SQL are added with the deployment (they must re-run the whole command, with the change trackers of the scope cleared).</para>
/// </remarks>
internal sealed class SqlUnitOfWork(
    UnitOfWorkConnection connection,
    ITenantContext tenantContext,
    OutboxBuffer outbox,
    IEnumerable<ICommitParticipant> participants) : IUnitOfWork
{
    private readonly ICommitParticipant[] _participants = [.. participants];

    // The open transaction is the one of an integration event consumer: a command joins it.
    private bool _consumerTransaction;

    // A command is running joined to the transaction of a consumer: a command it sends is refused.
    private bool _joinedCommandRunning;

    // A joined command failed: the transaction of the consumer must not commit.
    private bool _rollbackOnly;

    // What the joined commands deferred to the end of the transaction of the consumer (their audit entries).
    private readonly List<Func<bool, ValueTask>> _deferred = [];

    public Task<Result<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (connection.CurrentTransaction is null)
        {
            return RunAsync(action, consumer: false, cancellationToken);
        }

        if (_consumerTransaction && !_joinedCommandRunning)
        {
            return JoinAsync(action, cancellationToken);
        }

        throw new InvalidOperationException(
            "A command was sent from inside another command: the unit of work refuses nested commands (IUnitOfWork contract, point 3). Do the work in one "
            + "handler, or publish an integration event and let its consumer run the second command in its own transaction.");
    }

    /// <summary>
    /// The transaction of an integration event consumer (05 §9.1): like a command's, but a command the consumer sends joins it instead of being refused.
    /// </summary>
    /// <exception cref="ConsumerCommandFailedException">A command the consumer sent failed; nothing was committed.</exception>
    internal Task<Result<T>> ExecuteConsumerTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (connection.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("The transaction of an integration event consumer cannot start inside another transaction.");
        }

        return RunAsync(action, consumer: true, cancellationToken);
    }

    public void OnCommandFailed()
    {
        // A command of the consumer that failed before its transaction (a validator rejected it) never reached JoinAsync; the delivery must not commit.
        if (connection.CurrentTransaction is not null && _consumerTransaction)
        {
            _rollbackOnly = true;
        }
    }

    public bool TryDeferToOuterTransaction(Func<bool, ValueTask> onOuterEnd)
    {
        ArgumentNullException.ThrowIfNull(onOuterEnd);

        // Only the transaction of a consumer has commands joined to it; the audit of any other command runs after its own transaction ended.
        if (connection.CurrentTransaction is null || !_consumerTransaction)
        {
            return false;
        }

        _deferred.Add(onOuterEnd);
        return true;
    }

    private async Task<Result<T>> JoinAsync<T>(Func<CancellationToken, Task<Result<T>>> action, CancellationToken cancellationToken)
    {
        _joinedCommandRunning = true;
        try
        {
            var result = await action(cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                _rollbackOnly = true;
            }

            return result;
        }
        catch
        {
            _rollbackOnly = true;
            throw;
        }
        finally
        {
            _joinedCommandRunning = false;
        }
    }

    private async Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> action, bool consumer, CancellationToken cancellationToken)
    {
        Result<T> result;
        try
        {
            result = await RunCoreAsync(action, consumer, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Nothing committed. The exception that ended the transaction is the one that matters: a deferred entry that cannot be written does not replace it.
            await RunDeferredAsync(committed: false, quietly: true).ConfigureAwait(false);
            throw;
        }

        // A successful result committed; a failed one rolled back.
        await RunDeferredAsync(committed: result.IsSuccess, quietly: false).ConfigureAwait(false);
        return result;
    }

    private async Task RunDeferredAsync(bool committed, bool quietly)
    {
        var deferred = _deferred.ToArray();
        _deferred.Clear();
        foreach (var onOuterEnd in deferred)
        {
            if (!quietly)
            {
                await onOuterEnd(committed).ConfigureAwait(false);
                continue;
            }

            try
            {
                await onOuterEnd(committed).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Swallowed on purpose: the exception that rolled the transaction back is rethrown by the caller.
            catch (Exception)
#pragma warning restore CA1031
            {
                // The sink reports its own failures (SUPUESTO of IAuditSink); the delivery is retried and audits again.
            }
        }
    }

    private async Task<Result<T>> RunCoreAsync<T>(Func<CancellationToken, Task<Result<T>>> action, bool consumer, CancellationToken cancellationToken)
    {
        // BeginAsync is inside the try: if it fails after opening the connection (a cancellation, a transient fault before the session context is set or the
        // transaction begun), EndAsync still closes it. A connection left open would be reused by the scope without the tenant in its session: the next
        // BeginAsync and the EF interceptor only set it when they open the connection, so every later query would return nothing.
        try
        {
            await connection.BeginAsync(tenantContext.TenantId, cancellationToken).ConfigureAwait(false);
            _consumerTransaction = consumer;
            Result<T> result;
            try
            {
                result = await action(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await RollbackQuietlyAsync().ConfigureAwait(false);
                throw;
            }

            if (result.IsFailure)
            {
                await connection.RollbackAsync().ConfigureAwait(false);
                return result;
            }

            if (_rollbackOnly)
            {
                await connection.RollbackAsync().ConfigureAwait(false);
                throw new ConsumerCommandFailedException();
            }

            // The integration events of the command go into its own transaction, right before the commit (05 §9.1): published if and only if it commits.
            // So do the writes of the participants (the Idempotency-Key of the request is marked committed with the effect of its command).
            try
            {
                await outbox.FlushAsync(cancellationToken).ConfigureAwait(false);
                foreach (var participant in _participants)
                {
                    await participant.BeforeCommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch
            {
                await RollbackQuietlyAsync().ConfigureAwait(false);
                throw;
            }

            await connection.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            // A command that did not commit leaves nothing for the next command of the scope.
            _consumerTransaction = false;
            _rollbackOnly = false;
            outbox.Discard();
            await connection.EndAsync().ConfigureAwait(false);
        }
    }

    // The exception of the action is the one that matters; a rollback that fails on a broken connection must not replace it (the transaction dies with it).
    private async Task RollbackQuietlyAsync()
    {
        try
        {
            await connection.RollbackAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Swallowed on purpose: the original exception is rethrown by the caller.
        catch (Exception)
#pragma warning restore CA1031
        {
            // The transaction is rolled back by the server when the connection closes.
        }
    }
}

/// <summary>
/// A command sent by an integration event consumer failed (a failed result or an exception, even one the consumer caught): the delivery rolled back, inbox
/// record included, and is retried (IUnitOfWork contract, point 3: a failed nested command makes the transaction rollback-only).
/// </summary>
public sealed class ConsumerCommandFailedException : Exception
{
    /// <summary>Creates the exception (the message carries no data of the command).</summary>
    public ConsumerCommandFailedException()
        : base("A command sent by an integration event consumer failed: the delivery rolled back and is retried (IUnitOfWork contract, point 3).")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public ConsumerCommandFailedException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    public ConsumerCommandFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
