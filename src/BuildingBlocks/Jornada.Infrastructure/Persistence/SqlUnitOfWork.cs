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
/// <para>No retrying execution strategy (point 4): a transient failure surfaces as an exception and the command fails. SUPUESTO: retries of transient faults
/// of Azure SQL are added with the deployment (they must re-run the whole command, with the change trackers of the scope cleared).</para>
/// </remarks>
internal sealed class SqlUnitOfWork(UnitOfWorkConnection connection, ITenantContext tenantContext, OutboxBuffer outbox) : IUnitOfWork
{
    public async Task<Result<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (connection.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "A command was sent from inside another command: the unit of work refuses nested commands (IUnitOfWork contract, point 3). Do the work in one "
                + "handler, or publish an integration event and let its consumer run the second command in its own transaction.");
        }

        // BeginAsync is inside the try: if it fails after opening the connection (a cancellation, a transient fault before the session context is set or the
        // transaction begun), EndAsync still closes it. A connection left open would be reused by the scope without the tenant in its session: the next
        // BeginAsync and the EF interceptor only set it when they open the connection, so every later query would return nothing.
        try
        {
            await connection.BeginAsync(tenantContext.TenantId, cancellationToken).ConfigureAwait(false);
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

            // The integration events of the command go into its own transaction, right before the commit (05 §9.1): published if and only if it commits.
            try
            {
                await outbox.FlushAsync(cancellationToken).ConfigureAwait(false);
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
