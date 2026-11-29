using Jornada.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// Refuses to start a Production host whose commands would run without a transaction (BLK-F0-004, note of <see cref="IUnitOfWork"/>): no unit of work at all,
/// or the pass-through one of <c>AddPassThroughUnitOfWork</c> registered after the persistence.
/// </summary>
internal sealed class UnitOfWorkStartupGuard(IServiceProvider services, IHostEnvironment environment) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsProduction())
        {
            return Task.CompletedTask;
        }

        using var scope = services.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetService<IUnitOfWork>();
        if (unitOfWork is null || ApplicationServiceCollectionExtensions.IsPassThroughUnitOfWork(unitOfWork))
        {
            throw new InvalidOperationException(
                "This Production host has no transactional unit of work (none registered, or the pass-through one of AddPassThroughUnitOfWork): commands would run "
                + "without a transaction. Register the persistence with AddJornadaPersistence and nothing after it.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
