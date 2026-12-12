namespace Jornada.Application;

/// <summary>
/// A request to change state (05 §3.5). Handled by exactly one <see cref="ICommandHandler{TCommand, TResult}"/>, inside a
/// transaction. Use <c>Unit</c> as <typeparamref name="TResult"/> for commands that return nothing.
/// </summary>
/// <typeparam name="TResult">The type of the value returned when the command succeeds.</typeparam>
public interface ICommand<TResult>;
