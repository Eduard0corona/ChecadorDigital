using System.Reflection;
using Jornada.Application;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the application layer (05 §3.5). Lives in the DI namespace so any host finds it without extra usings.</summary>
public static class ApplicationServiceCollectionExtensions
{
    /// <summary>
    /// Registers the dispatcher, its decorators and the default <see cref="IAuditSink"/> (logs the command type), and scans
    /// <paramref name="assemblies"/> for <see cref="ICommandHandler{TCommand, TResult}"/>, <see cref="IQueryHandler{TQuery, TResult}"/>
    /// and <see cref="IValidator{T}"/> implementations (including internal ones), registering them as scoped.
    /// The audit sink uses <c>TryAdd</c>: register the real one before or after and yours wins. A <see cref="TimeProvider"/> is
    /// registered if missing (the metrics decorator times with it).
    /// Two handlers for the same command or query fail fast with <see cref="InvalidOperationException"/>.
    /// </summary>
    /// <remarks>
    /// No <see cref="IUnitOfWork"/> is registered by default, on purpose: a pass-through default would run every command without a
    /// transaction if a host forgot the real one (fail-open). The host registers the persistence implementation (BLK-F0-004);
    /// until then, dispatching a command throws <see cref="InvalidOperationException"/> naming the missing registration, before the
    /// handler runs. Queries do not need a unit of work. Tests and hosts without persistence opt in explicitly with
    /// <see cref="AddPassThroughUnitOfWork"/>.
    /// </remarks>
    public static IServiceCollection AddJornadaApplication(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(assemblies);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IDispatcher, Dispatcher>();
        services.TryAddSingleton<IAuditSink, LoggingAuditSink>();
        services.TryAddTransient(typeof(MetricsBehavior<,>));
        services.TryAddTransient(typeof(AuditBehavior<,>));
        services.TryAddTransient(typeof(ValidationBehavior<,>));
        services.TryAddTransient(typeof(TransactionBehavior<>));

        foreach (var assembly in assemblies.Distinct())
        {
            foreach (var type in assembly.GetTypes().Where(static t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }))
            {
                foreach (var contract in type.GetInterfaces().Where(static i => i.IsGenericType))
                {
                    var definition = contract.GetGenericTypeDefinition();
                    if (definition == typeof(IValidator<>))
                    {
                        // Several validators per request are allowed and all of them run.
                        services.TryAddEnumerable(ServiceDescriptor.Scoped(contract, type));
                    }
                    else if (definition == typeof(ICommandHandler<,>) || definition == typeof(IQueryHandler<,>))
                    {
                        AddHandler(services, contract, type);
                    }
                }
            }
        }

        return services;
    }

    /// <summary>
    /// Registers a unit of work that runs the command WITHOUT any transaction. Only for tests and for hosts that have no
    /// persistence: it cannot roll anything back, so a host that writes data must never use it. It does not replace a unit of work
    /// that is already registered (and a real one registered afterwards wins, as the last registration does in DI).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddPassThroughUnitOfWork(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<IUnitOfWork, PassThroughUnitOfWork>();
        return services;
    }

    /// <summary>
    /// Whether <paramref name="unitOfWork"/> is the one of <see cref="AddPassThroughUnitOfWork"/>, which runs commands without a transaction. The persistence
    /// uses it to refuse to start a host in Production with it (BLK-F0-004).
    /// </summary>
    /// <param name="unitOfWork">The registered unit of work.</param>
    /// <returns><c>true</c> for the pass-through unit of work.</returns>
    public static bool IsPassThroughUnitOfWork(IUnitOfWork unitOfWork) => unitOfWork is PassThroughUnitOfWork;

    private static void AddHandler(IServiceCollection services, Type contract, Type implementation)
    {
        var existing = services.FirstOrDefault(d => d.ServiceType == contract);
        if (existing is null)
        {
            services.AddScoped(contract, implementation);
        }
        else if (existing.ImplementationType != implementation)
        {
            // Not silently "last one wins": two handlers for one request is a bug that would otherwise surface only at runtime.
            throw new InvalidOperationException(
                $"There is more than one handler for {contract}: {existing.ImplementationType} and {implementation}.");
        }
    }
}
