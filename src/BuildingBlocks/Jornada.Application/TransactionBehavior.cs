using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Fourth decorator, commands only, closest to the handler: runs it through <see cref="IUnitOfWork"/>, which commits only on a
/// successful result and rolls back on a failed one or on an exception (see the contract in <see cref="IUnitOfWork"/>).
/// It fails closed: if no unit of work is registered it refuses to exist, so the dispatcher throws before any other decorator or
/// the handler runs, instead of executing a command with no transaction.
/// </summary>
internal sealed class TransactionBehavior<TResult>
{
    private readonly IUnitOfWork _unitOfWork;

    // The parameter is optional only so that dependency injection constructs this type when IUnitOfWork is missing and the
    // failure carries a message that says what to register, instead of the generic "unable to resolve service" error.
    public TransactionBehavior(IUnitOfWork? unitOfWork = null)
    {
        _unitOfWork = unitOfWork ?? throw new InvalidOperationException(
            "No IUnitOfWork is registered, so a command cannot run inside a transaction (05 §3.5). Register the persistence " +
            "of the host (services.AddJornadaPersistence). Only tests and hosts without persistence may opt in to running commands " +
            "without a transaction, explicitly, with services.AddPassThroughUnitOfWork().");
    }

    public Task<Result<TResult>> Handle(Func<CancellationToken, Task<Result<TResult>>> next, CancellationToken cancellationToken) =>
        _unitOfWork.ExecuteInTransactionAsync(next, cancellationToken);
}
