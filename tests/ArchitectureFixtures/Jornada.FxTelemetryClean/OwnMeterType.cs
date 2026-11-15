namespace Jornada.FxTelemetryClean.Gauges;

/// <summary>A type of this project that is merely called like the one of System.Diagnostics.Metrics: the rule must compare full names, not simple ones.</summary>
internal sealed class Meter(string name)
{
    public string Name { get; } = name;
}

/// <summary>Creates the <see cref="Meter"/> of this project: not the platform's one, not reported.</summary>
internal static class ElectricityMeter
{
    public static Meter Create() => new("electricity");
}
