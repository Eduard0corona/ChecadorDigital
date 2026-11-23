using System.Diagnostics;
using Jornada.SharedKernel.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// PRV-002, review finding V-PRIV 4 (round 2): exemplars (<c>OTEL_METRICS_EXEMPLAR_FILTER=always_on</c> or <c>trace_based</c>) keep the tags that the
/// view of the <c>Jornada</c> meter dropped from the metric point, in <c>FilteredTags</c>, and the OTLP exporter sends them. They are switched off
/// by code, so no variable of the environment of an operator can turn them on.
/// </summary>
public sealed class MetricExemplarTests
{
    private const string Variable = "OTEL_METRICS_EXEMPLAR_FILTER";

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ExemplarsNeverCarryTheTagsThatTheAllowListDropped()
    {
        using var environment = new EnvironmentVariable(Variable, "always_on");
        var marker = Marker.New();

        var result = await SinkProbe.RunAsync(new ProbeOptions(), _ =>
        {
            Emit(marker);
            return Task.CompletedTask;
        });

        result.Sinks[SinkNames.Otlp].ShouldContain("punch.exemplar", customMessage: "control: the metric reached the OTLP wire");
        result.Sinks[SinkNames.Otlp].ShouldContain("mobile", customMessage: "control: its allowed tag reached the wire");
        result.ShouldNotContainAny(marker.Forbidden);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ExemplarControlWithTheDefaultOfTheSdkTheDroppedTagsLeakThroughTheExemplars()
    {
        // The control of the test above, on a bare SDK pipeline with the same view and the same variable but WITHOUT the filter the service
        // defaults set: the OTLP exporter does send the tag that the view dropped. If a new SDK changes this, the code filter is redundant.
        using var environment = new EnvironmentVariable(Variable, "always_on");
        var marker = Marker.New();
        await using var collector = await LocalCollector.StartAsync(TestContext.Current.CancellationToken);

        using (var provider = Sdk.CreateMeterProviderBuilder()
                   .AddMeter(JornadaTelemetry.MeterName)
                   .AddView(
                       instrument => instrument.Meter.Name == JornadaTelemetry.MeterName
                           ? new MetricStreamConfiguration { TagKeys = [.. JornadaTelemetry.AllowedTagNames] }
                           : null)
                   .AddOtlpExporter((exporter, reader) =>
                   {
                       exporter.Endpoint = new Uri(collector.Address, "v1/metrics");
                       exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
                       reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = int.MaxValue;
                   })
                   .Build())
        {
            Emit(marker);
            provider.ForceFlush(10_000).ShouldBeTrue();
        }

        collector.Wire.ShouldContain("punch.exemplar");
        collector.Wire.ShouldContain(Marker.Curp, Case.Insensitive, "control: with the SDK default the dropped tag leaves through the exemplar");
    }

    private static void Emit(Marker marker)
    {
        var counter = JornadaTelemetry.Meter.CreateCounter<long>("punch.exemplar");
        counter.Add(
            1,
            new TagList
            {
                { JornadaTelemetry.Tags.Channel, "mobile" },
                { "employee.curp", Marker.Curp },
                { "employee.email", Marker.Email },
                { "employee.id", marker.WorkerId.ToString("D") },
            });
    }

    /// <summary>Sets an environment variable for the life of the object and restores it. The assembly runs its tests sequentially.</summary>
    private sealed class EnvironmentVariable : IDisposable
    {
        private readonly string _name;
        private readonly string? _previous;

        public EnvironmentVariable(string name, string value)
        {
            _name = name;
            _previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _previous);
    }
}
