using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Handles one query type: <c>AsNoTracking</c> plus projection to a DTO (05 §3.5). It never changes state.
/// </summary>
/// <typeparam name="TQuery">The query type.</typeparam>
/// <typeparam name="TResult">The value returned on success.</typeparam>
public interface IQueryHandler<in TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    /// <summary>Executes the query. Must observe <paramref name="cancellationToken"/>.</summary>
    Task<Result<TResult>> Handle(TQuery query, CancellationToken cancellationToken);
}
