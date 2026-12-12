using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Jornada.FxTelemetryViolator;

/// <summary>A second meter (even one called like the platform's, which the process accepts) and an activity source of its own.</summary>
internal static class OwnTelemetry
{
    public static readonly Meter SecondMeter = new("Jornada", "9.9.9");

    public static readonly Meter OptionsMeter = new(new MeterOptions("Jornada.Options"));

    public static readonly ActivitySource Source = new("Jornada");
}

/// <summary>A meter by inheritance: the constructor of the base class is the call.</summary>
internal sealed class DerivedMeter() : Meter("Jornada.Derived");

/// <summary>Meters made by the factory of the container: the way to create one without writing <c>new</c>.</summary>
internal sealed class FactoryMeters(IMeterFactory factory)
{
    public Meter FromName { get; } = factory.Create("Jornada.Factory");

    public Meter FromOptions { get; } = factory.Create(new MeterOptions("Jornada.FactoryOptions"));
}
