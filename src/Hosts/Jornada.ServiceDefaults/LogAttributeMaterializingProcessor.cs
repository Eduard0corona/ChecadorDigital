using System.Globalization;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Turns every non-primitive attribute value of a log record into its string while the logging call is still running.
/// </summary>
/// <remarks>
/// Why this exists (SEC-047, found while building TST-076): once redaction is enabled, the classified values of a log
/// statement reach the providers as pooled <c>JustInTimeRedactor</c> objects that redact lazily and are recycled as soon as
/// the logging call returns. Batch exporters (OTLP, Azure Monitor) read the attributes later on another thread, when those
/// objects have already been reset, so reading them throws <see cref="NullReferenceException"/> and the record is lost or
/// exported broken. This processor runs first in the pipeline (before any exporter), still inside the logging call, so the
/// redacted text is captured while it is valid and exporters only ever see plain strings.
/// </remarks>
internal sealed class LogAttributeMaterializingProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var attributes = data.Attributes;
        if (attributes is null || attributes.Count == 0)
        {
            return;
        }

        var materialized = new List<KeyValuePair<string, object?>>(attributes.Count);
        foreach (var attribute in attributes)
        {
            materialized.Add(new KeyValuePair<string, object?>(attribute.Key, Materialize(attribute.Value)));
        }

        data.Attributes = materialized;
    }

    private static object? Materialize(object? value) => value switch
    {
        null => null,
        string => value,

        // Primitives and arrays are exported natively by OTLP and Azure Monitor: keep their type.
        Array => value,
        _ when value.GetType().IsPrimitive => value,

        // Everything else (redaction wrappers, Guid, DateTime, arbitrary objects) is exported by its text anyway.
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };
}
