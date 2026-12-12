using Jornada.SharedKernel;

namespace Jornada.Application.Tests;

/// <summary>
/// A unit of work that honours the documented contract of <see cref="IUnitOfWork"/>: commit only on a successful result,
/// roll back on a failed result or an exception. It logs "tx:begin", "tx:commit" and "tx:rollback" into the probe.
/// </summary>
internal sealed class RecordingUnitOfWork(Probe probe) : IUnitOfWork
{
    public async Task<Result<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken)
    {
        probe.Add("tx:begin");
        Result<T> result;
        try
        {
            result = await action(cancellationToken);
        }
        catch
        {
            probe.Add("tx:rollback");
            throw;
        }

        probe.Add(result.IsSuccess ? "tx:commit" : "tx:rollback");
        return result;
    }

    /// <summary>How many commands of the scope the dispatcher reported as failed.</summary>
    public int FailedCommands { get; private set; }

    public void OnCommandFailed() => FailedCommands++;
}

/// <summary>Keeps every audit entry and logs "audit" into the probe.</summary>
internal sealed class RecordingAuditSink(Probe probe) : IAuditSink
{
    private readonly List<AuditEntry> _entries = [];

    public IReadOnlyList<AuditEntry> Entries
    {
        get
        {
            lock (_entries)
            {
                return [.. _entries];
            }
        }
    }

    public ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        lock (_entries)
        {
            _entries.Add(entry);
        }

        probe.Add("audit");
        return ValueTask.CompletedTask;
    }
}

internal sealed class DelegateCommandHandler<TCommand, TResult>(Func<TCommand, CancellationToken, Task<Result<TResult>>> body)
    : ICommandHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    public Task<Result<TResult>> Handle(TCommand command, CancellationToken cancellationToken) => body(command, cancellationToken);
}

internal sealed class DelegateQueryHandler<TQuery, TResult>(Func<TQuery, CancellationToken, Task<Result<TResult>>> body)
    : IQueryHandler<TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    public Task<Result<TResult>> Handle(TQuery query, CancellationToken cancellationToken) => body(query, cancellationToken);
}

internal sealed class DelegateValidator<T>(Func<T, IReadOnlyList<Error>> body, Probe? probe = null, string name = "validate") : IValidator<T>
{
    public IReadOnlyList<Error> Validate(T instance)
    {
        probe?.Add(name);
        return body(instance);
    }
}
