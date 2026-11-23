using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Leaves of the exception of a log record only its type and call stack, before any exporter reads it (SEC-047, PRV-002). The
/// OTLP and Azure Monitor exporters send <c>exception.message</c> and the full text of the exception, and the message of an
/// exception routinely embeds the data that failed. It is the log counterpart of <c>RecordException = false</c> on spans.
/// </summary>
/// <remarks>
/// Registered first in the log pipeline, in every environment, so no exporter added later (OTLP, Azure Monitor, tests) ever
/// receives an exception message. It acts on <see cref="LogRecord.Exception"/> only: text that an author copies out of an exception
/// into a parameter is unclassified text and not its business (see <see cref="ExceptionRedactingLoggerFactory"/>).
/// </remarks>
internal sealed class LogExceptionRedactingProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Exception is { } exception)
        {
            data.Exception = RedactedException.From(exception);
        }
    }
}
