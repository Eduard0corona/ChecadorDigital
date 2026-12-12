using System.Data;
using System.Data.Common;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// The one connection and the one transaction that a command shares across the module <c>DbContext</c>s it touches (05 §3.5): its own, <c>Integrity</c> for the
/// ledger and the outbox, all enlisted in the same SQL transaction. One per DI scope (a request, a message, a job). The connection is created on first use
/// and opened by the unit of work, once per command, with the tenant set in its session; outside a command EF Core opens and closes it per operation, and
/// the <see cref="TenantSessionContextInterceptor"/> sets the tenant on each opening.
/// </summary>
public sealed class UnitOfWorkConnection : IDisposable, IAsyncDisposable
{
    private readonly Func<string> _connectionString;
    private readonly List<DbContext> _contexts = [];
    private SqlConnection? _connection;

    /// <summary>Creates the holder; the connection string is read when the connection is first needed.</summary>
    /// <param name="connectionString">Returns the connection string (it throws when none is configured).</param>
    public UnitOfWorkConnection(Func<string> connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        _connectionString = connectionString;
    }

    /// <summary>The shared connection (not opened by this property).</summary>
    public DbConnection Connection => _connection ??= new SqlConnection(_connectionString());

    /// <summary>The transaction of the command in progress, or <c>null</c> between commands.</summary>
    public DbTransaction? CurrentTransaction { get; private set; }

    /// <summary>Whether the transaction in progress is that of a read of one point in time (<see cref="SqlSnapshotReader"/>), which keeps nothing.</summary>
    internal bool InSnapshotRead => CurrentTransaction is { IsolationLevel: IsolationLevel.Snapshot };

    /// <summary>Registers a context of this scope so that it joins the transaction of the current and of every later command.</summary>
    /// <remarks>
    /// A context first resolved inside a command (the <c>Integrity</c> context for the ledger and the outbox, resolved by a handler) joins the transaction
    /// in progress right here, from the constructor of <see cref="TenantDbContext"/>: that initializes the context before the body of the derived constructor
    /// runs, which is why <see cref="TenantDbContext"/> seals <c>OnConfiguring</c>.
    /// </remarks>
    /// <param name="context">A context created over <see cref="Connection"/>.</param>
    public void Enlist(DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _contexts.Add(context);
        if (CurrentTransaction is not null)
        {
            context.Database.UseTransaction(CurrentTransaction);
        }
    }

    /// <summary>Opens the connection (setting the tenant in its session) and begins the transaction that every enlisted context joins.</summary>
    /// <param name="tenantId">The tenant of the scope, set in the session when the connection opens.</param>
    /// <param name="cancellationToken">Cancels the opening.</param>
    /// <param name="isolation">
    /// The isolation of the transaction: <see cref="IsolationLevel.ReadCommitted"/> for a command (row versions with <c>READ_COMMITTED_SNAPSHOT</c>, 05 §11.3),
    /// <see cref="IsolationLevel.Snapshot"/> for a read of one point in time (<see cref="SqlSnapshotReader"/>).
    /// </param>
    internal async Task BeginAsync(TenantId? tenantId, CancellationToken cancellationToken, IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        var connection = Connection;
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (tenantId is { } tenant)
            {
                await SessionContextReader.SetTenantAsync(connection, tenant, cancellationToken).ConfigureAwait(false);
            }
        }

        CurrentTransaction = await connection.BeginTransactionAsync(isolation, cancellationToken).ConfigureAwait(false);
        foreach (var context in _contexts)
        {
            context.Database.UseTransaction(CurrentTransaction);
        }
    }

    /// <summary>Commits the current transaction.</summary>
    internal Task CommitAsync(CancellationToken cancellationToken) =>
        (CurrentTransaction ?? throw new InvalidOperationException("No transaction is in progress.")).CommitAsync(cancellationToken);

    /// <summary>Rolls the current transaction back.</summary>
    internal Task RollbackAsync() =>
        (CurrentTransaction ?? throw new InvalidOperationException("No transaction is in progress.")).RollbackAsync(CancellationToken.None);

    /// <summary>
    /// Forgets what the enlisted contexts track, so that nothing a read added, changed or wrote (and rolled back) is saved by a later command of the scope.
    /// </summary>
    internal void ForgetTracked()
    {
        foreach (var context in _contexts)
        {
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>Detaches the contexts from the ended transaction, disposes it and closes the connection (back to the pool).</summary>
    internal async Task EndAsync()
    {
        foreach (var context in _contexts)
        {
            context.Database.UseTransaction(null);
        }

        if (CurrentTransaction is not null)
        {
            await CurrentTransaction.DisposeAsync().ConfigureAwait(false);
            CurrentTransaction = null;
        }

        if (_connection is not null)
        {
            await _connection.CloseAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        CurrentTransaction?.Dispose();
        _connection?.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (CurrentTransaction is not null)
        {
            await CurrentTransaction.DisposeAsync().ConfigureAwait(false);
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
