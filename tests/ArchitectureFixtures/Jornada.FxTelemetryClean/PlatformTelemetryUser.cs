using System.Diagnostics.Metrics;
using Jornada.SharedKernel.Telemetry;

namespace Jornada.FxTelemetryClean;

/// <summary>What a module does with the platform telemetry: instruments on the one meter, a span through the approved helper. It creates no meter and no source.</summary>
internal static class PlatformTelemetryUser
{
    private static readonly Counter<long> Calls = JornadaTelemetry.Meter.CreateCounter<long>("fx.calls");

    public static void Count()
    {
        Calls.Add(1);
        using var span = JornadaSpans.Start("fx.count");
    }

    /// <summary>Receives a meter and creates an instrument on it: using a meter is not creating one.</summary>
    public static Counter<int> InstrumentOf(Meter meter)
    {
        ArgumentNullException.ThrowIfNull(meter);
        return meter.CreateCounter<int>("fx.other");
    }
}
