using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the time services (ADR-015). Lives in the DI namespace so any host finds it without extra usings.</summary>
public static class TimeServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="TimeProvider.System"/> and a NodaTime <see cref="IClock"/> over it
    /// (<see cref="TimeProviderClock"/>). Uses <c>TryAdd</c>: a <see cref="TimeProvider"/> registered before (for example a
    /// <c>FakeTimeProvider</c> in tests) is respected, and so is an <see cref="IClock"/> registered before.
    /// </summary>
    public static IServiceCollection AddJornadaTime(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IClock, TimeProviderClock>();
        return services;
    }
}
