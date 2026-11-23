using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Entry point to the application layer (05 §3.5): sends a command or a query to its handler through the decorators. Resolve it
/// from a DI scope (a request, a job): handlers and the unit of work are scoped.
/// </summary>
public interface IDispatcher
{
    /// <summary>
    /// Runs a command through metrics, audit, validation and transaction, in that order from the outside in. Expected failures
    /// come back as a failed <see cref="Result{TValue}"/>; unexpected exceptions and cancellation propagate.
    /// </summary>
    Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken);

    /// <summary>Runs a query through metrics and validation only (no transaction, no audit).</summary>
    Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken);
}
