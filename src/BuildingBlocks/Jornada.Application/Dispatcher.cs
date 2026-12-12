using System.Collections.Concurrent;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Application;

/// <summary>
/// The own dispatcher (05 §3.5, ADR-001), instead of MediatR: it finds the handler by DI and wraps it in the decorators.
/// Commands: metrics -> audit -> validation -> transaction -> handler (outermost first). Queries: metrics -> validation -> handler.
/// The generic invoker of each request type is built once, with reflection, and cached; later calls only do a dictionary lookup.
/// Resolve it from a DI scope, whose provider it uses to find the scoped handlers. A command that fails or throws, wherever in the pipeline, is reported
/// to the unit of work (<see cref="IUnitOfWork.OnCommandFailed"/>): a command joined to an outer transaction that a validator rejects must make that
/// transaction rollback-only too, although it never reached the transaction decorator.
/// </summary>
internal sealed class Dispatcher(IServiceProvider services) : IDispatcher
{
    private static readonly ConcurrentDictionary<(Type Request, Type Result), object> Invokers = new();

    public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // The cancellation check runs inside the invoker, where a failure is reported to the unit of work like any other.
        var key = (command.GetType(), typeof(TResult));
        var invoker = (CommandInvoker<TResult>)Invokers.GetOrAdd(key, static k => Create(typeof(CommandInvoker<,>), k));
        return invoker.Invoke(services, command, cancellationToken);
    }

    public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var key = (query.GetType(), typeof(TResult));
        var invoker = (QueryInvoker<TResult>)Invokers.GetOrAdd(key, static k => Create(typeof(QueryInvoker<,>), k));
        return invoker.Invoke(services, query, cancellationToken);
    }

    private static object Create(Type openInvoker, (Type Request, Type Result) key) =>
        Activator.CreateInstance(openInvoker.MakeGenericType(key.Request, key.Result))!;

    private abstract class CommandInvoker<TResult>
    {
        public abstract Task<Result<TResult>> Invoke(IServiceProvider sp, ICommand<TResult> command, CancellationToken ct);
    }

    private sealed class CommandInvoker<TCommand, TResult> : CommandInvoker<TResult>
        where TCommand : ICommand<TResult>
    {
        public override Task<Result<TResult>> Invoke(IServiceProvider sp, ICommand<TResult> command, CancellationToken ct) =>
            ReportFailureAsync(sp.GetService<IUnitOfWork>(), () =>
            {
                // Inside the try of ReportFailureAsync: a cancelled token or a handler or behavior that cannot be resolved is a failed command too.
                ct.ThrowIfCancellationRequested();
                var request = (TCommand)command;
                var handler = sp.GetRequiredService<ICommandHandler<TCommand, TResult>>();
                var metrics = sp.GetRequiredService<MetricsBehavior<TCommand, TResult>>();
                var audit = sp.GetRequiredService<AuditBehavior<TCommand, TResult>>();
                var validation = sp.GetRequiredService<ValidationBehavior<TCommand, TResult>>();
                var transaction = sp.GetRequiredService<TransactionBehavior<TResult>>();

                // Outermost first: reading from the top is the order in which the decorators wrap the handler.
                return metrics.Handle(
                    JornadaMetrics.Commands,
                    () => audit.Handle(
                        () => validation.Handle(
                            request,
                            () => transaction.Handle(token => handler.Handle(request, token), ct))),
                    ct);
            });

        private static async Task<Result<TResult>> ReportFailureAsync(IUnitOfWork? unitOfWork, Func<Task<Result<TResult>>> pipeline)
        {
            Result<TResult> result;
            try
            {
                result = await pipeline().ConfigureAwait(false);
            }
            catch
            {
                unitOfWork?.OnCommandFailed();
                throw;
            }

            if (result.IsFailure)
            {
                unitOfWork?.OnCommandFailed();
            }

            return result;
        }
    }

    private abstract class QueryInvoker<TResult>
    {
        public abstract Task<Result<TResult>> Invoke(IServiceProvider sp, IQuery<TResult> query, CancellationToken ct);
    }

    private sealed class QueryInvoker<TQuery, TResult> : QueryInvoker<TResult>
        where TQuery : IQuery<TResult>
    {
        public override Task<Result<TResult>> Invoke(IServiceProvider sp, IQuery<TResult> query, CancellationToken ct)
        {
            var request = (TQuery)query;
            var handler = sp.GetRequiredService<IQueryHandler<TQuery, TResult>>();
            var metrics = sp.GetRequiredService<MetricsBehavior<TQuery, TResult>>();
            var validation = sp.GetRequiredService<ValidationBehavior<TQuery, TResult>>();

            // No transaction and no audit for queries.
            return metrics.Handle(
                JornadaMetrics.Queries,
                () => validation.Handle(request, () => handler.Handle(request, ct)),
                ct);
        }
    }
}
