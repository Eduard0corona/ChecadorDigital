using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Handles one command type: loads aggregates, applies the invariants and saves (05 §3.5). Expected failures are returned as
/// <see cref="Result{TValue}"/> errors; unexpected ones are thrown and the host turns them into a 500 Problem Details.
/// Validation, transaction, audit and metrics are applied around it by the dispatcher: a handler does none of that.
/// </summary>
/// <typeparam name="TCommand">The command type.</typeparam>
/// <typeparam name="TResult">The value returned on success.</typeparam>
public interface ICommandHandler<in TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    /// <summary>Executes the command. Must observe <paramref name="cancellationToken"/>.</summary>
    Task<Result<TResult>> Handle(TCommand command, CancellationToken cancellationToken);
}
