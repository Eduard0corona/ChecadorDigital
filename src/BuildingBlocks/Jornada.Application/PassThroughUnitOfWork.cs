using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// <see cref="IUnitOfWork"/> that runs the action without any transaction. It is NOT a default: nothing registers it unless a
/// test or a host without persistence calls <c>AddPassThroughUnitOfWork</c> explicitly, because a unit of work that never rolls
/// back must not be what a host gets by forgetting to register the real one (BLK-F0-004).
/// </summary>
internal sealed class PassThroughUnitOfWork : IUnitOfWork
{
    public Task<Result<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action(cancellationToken);
    }
}
