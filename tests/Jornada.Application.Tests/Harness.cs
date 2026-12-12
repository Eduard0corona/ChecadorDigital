using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Jornada.Application.Tests;

/// <summary>What a test needs to define its handlers: the ordered probe and the fake clock.</summary>
internal sealed record HarnessContext(Probe Probe, FakeTimeProvider Time);

/// <summary>
/// A real DI container wired the way a host does (AddJornadaApplication) with test doubles for the unit of work and the
/// audit sink, a fake clock and one scope to dispatch from. Handlers are registered by hand so each test defines its own.
/// </summary>
internal sealed class Harness : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    private Harness(ServiceProvider provider, HarnessContext context)
    {
        _provider = provider;
        Context = context;
        _scope = provider.CreateScope();
    }

    public HarnessContext Context { get; }

    public Probe Probe => Context.Probe;

    public FakeTimeProvider Time => Context.Time;

    public RecordingAuditSink Audit => _provider.GetRequiredService<RecordingAuditSink>();

    public IDispatcher Dispatcher => _scope.ServiceProvider.GetRequiredService<IDispatcher>();

    public IServiceProvider Services => _scope.ServiceProvider;

    public static Harness Create(
        Action<IServiceCollection, HarnessContext>? configure = null,
        bool recordingUnitOfWork = true,
        bool recordingAudit = true)
    {
        var context = new HarnessContext(new Probe(), new FakeTimeProvider(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero)));
        var services = new ServiceCollection();
        services.AddSingleton(context.Probe);
        services.AddSingleton(context.Time);
        services.AddSingleton<TimeProvider>(context.Time);
        if (recordingAudit)
        {
            services.AddSingleton<RecordingAuditSink>();
            services.AddSingleton<IAuditSink>(sp => sp.GetRequiredService<RecordingAuditSink>());
        }

        if (recordingUnitOfWork)
        {
            services.AddScoped<IUnitOfWork, RecordingUnitOfWork>();
        }

        services.AddJornadaApplication();
        configure?.Invoke(services, context);
        return new Harness(services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }), context);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
    }
}

internal static class HarnessRegistrations
{
    public static IServiceCollection AddCommandHandler<TCommand, TResult>(
        this IServiceCollection services,
        Func<TCommand, CancellationToken, Task<Result<TResult>>> body)
        where TCommand : ICommand<TResult> =>
        services.AddScoped<ICommandHandler<TCommand, TResult>>(_ => new DelegateCommandHandler<TCommand, TResult>(body));

    public static IServiceCollection AddQueryHandler<TQuery, TResult>(
        this IServiceCollection services,
        Func<TQuery, CancellationToken, Task<Result<TResult>>> body)
        where TQuery : IQuery<TResult> =>
        services.AddScoped<IQueryHandler<TQuery, TResult>>(_ => new DelegateQueryHandler<TQuery, TResult>(body));

    public static IServiceCollection AddValidator<T>(
        this IServiceCollection services,
        Func<T, IReadOnlyList<Error>> body,
        string name = "validate") =>
        services.AddScoped<IValidator<T>>(sp => new DelegateValidator<T>(body, sp.GetRequiredService<Probe>(), name));
}
