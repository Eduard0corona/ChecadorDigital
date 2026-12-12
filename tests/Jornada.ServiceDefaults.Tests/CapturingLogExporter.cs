using System.Collections.Concurrent;
using System.Globalization;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// Exporter that reads every log record when the batch is exported, like the OTLP and Azure Monitor exporters do (on their own
/// thread, after the logging call returned), including the exception of the record (type, message, stack, data: see
/// <see cref="ExceptionDump"/>). The OpenTelemetry in-memory exporter cannot be used for logs: it keeps references
/// to pooled <see cref="LogRecord"/> instances that are cleared after export.
/// </summary>
internal sealed class CapturingLogExporter(ConcurrentQueue<CapturedLog> sink, ConcurrentQueue<string> failures) : BaseExporter<LogRecord>
{
    public override ExportResult Export(in Batch<LogRecord> batch)
    {
        foreach (var record in batch)
        {
            try
            {
                var pairs = new List<KeyValuePair<string, string>>();
                if (record.Attributes is { } attributes)
                {
                    foreach (var attribute in attributes)
                    {
                        // Reading Value as text is what exporters do; it throws if a lazily redacted value was left unmaterialized.
                        pairs.Add(new(attribute.Key, Convert.ToString(attribute.Value, CultureInfo.InvariantCulture) ?? string.Empty));
                    }
                }

                sink.Enqueue(new CapturedLog(
                    record.CategoryName ?? string.Empty,
                    Microsoft.Extensions.Logging.LogLevel.None, // severity is not needed by any assertion
                    record.EventId,
                    record.FormattedMessage ?? string.Empty,
                    pairs,
                    ExceptionDump.Of(record.Exception)));
            }
            catch (NullReferenceException exception)
            {
                // What an unmaterialized (recycled) redaction wrapper throws. Reported to the test instead of crashing the
                // process on the export thread.
                failures.Enqueue($"{record.CategoryName}: {exception.GetType().Name}");
            }
        }

        return ExportResult.Success;
    }
}
