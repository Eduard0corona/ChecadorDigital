namespace Jornada.Application;

/// <summary>
/// A request to read state (05 §3.5). Handled by exactly one <see cref="IQueryHandler{TQuery, TResult}"/>, with no transaction and
/// no audit entry, and it must not change state.
/// </summary>
/// <typeparam name="TResult">The type of the value returned when the query succeeds.</typeparam>
public interface IQuery<TResult>;
