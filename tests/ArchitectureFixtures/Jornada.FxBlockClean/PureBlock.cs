using System.Diagnostics.Metrics;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Privacy;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.FxBlockClean;

/// <summary>What a pure building block does: metrics, data classification, logging, DI abstractions and NodaTime. No persistence, no web, no cloud.</summary>
internal sealed class PureBlock(ILogger<PureBlock> logger, IClock clock)
{
    // Instruments on the one platform meter (rule R9: only SharedKernel creates a Meter), like Application does.
    private static readonly Counter<long> Calls = JornadaTelemetry.Meter.CreateCounter<long>("fx.calls");

    [PersonalData]
    public string? Name { get; set; }

    public Instant Now() => clock.GetCurrentInstant();

    public ILogger<PureBlock> Logger => logger;

    public static void Count() => Calls.Add(1);

    public static IServiceCollection Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSingleton(new Employee(EmployeeId.New(TimeProvider.System)));
    }
}

/// <summary>A value that wraps a strongly typed id.</summary>
/// <param name="Id">The id.</param>
internal sealed record Employee(EmployeeId Id);
