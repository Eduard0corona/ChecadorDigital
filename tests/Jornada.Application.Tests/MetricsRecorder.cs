using System.Diagnostics.Metrics;
using Jornada.SharedKernel.Telemetry;

namespace Jornada.Application.Tests;

internal sealed record RecordedMeasurement(string Instrument, string? Unit, double Value, IReadOnlyDictionary<string, object?> Tags)
{
    public string? Type => Tags.GetValueOrDefault(JornadaTelemetry.Tags.CommandType) as string ?? Tags.GetValueOrDefault(JornadaTelemetry.Tags.QueryType) as string;

    public string? Outcome => Tags.GetValueOrDefault(JornadaTelemetry.Tags.Outcome) as string;
}

/// <summary>
/// Listens to the one platform meter (<see cref="JornadaTelemetry.Meter"/>). The meter is static and tests run in parallel, so a
/// recorder only keeps the measurements tagged with the one request type it was created for: every test uses its own request types.
/// </summary>
internal sealed class MetricsRecorder : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly List<RecordedMeasurement> _measurements = [];
    private readonly string _typeName;
    private readonly Action<RecordedMeasurement>? _onMeasurement;

    public MetricsRecorder(Type requestType, Action<RecordedMeasurement>? onMeasurement = null)
    {
        ArgumentNullException.ThrowIfNull(requestType);

        // The tag carries the FULL name of the request type (see MetricsBehavior).
        _typeName = requestType.FullName!;
        _onMeasurement = onMeasurement;
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == JornadaTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.Start();
    }

    public IReadOnlyList<RecordedMeasurement> Measurements
    {
        get
        {
            lock (_measurements)
            {
                return [.. _measurements];
            }
        }
    }

    public IReadOnlyList<RecordedMeasurement> Of(string instrument) => [.. Measurements.Where(m => m.Instrument == instrument)];

    public void Dispose() => _listener.Dispose();

    private void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var dictionary = new Dictionary<string, object?>();
        foreach (var tag in tags)
        {
            dictionary[tag.Key] = tag.Value;
        }

        var measurement = new RecordedMeasurement(instrument.Name, instrument.Unit, value, dictionary);
        if (measurement.Type != _typeName)
        {
            return;
        }

        lock (_measurements)
        {
            _measurements.Add(measurement);
        }

        _onMeasurement?.Invoke(measurement);
    }
}
