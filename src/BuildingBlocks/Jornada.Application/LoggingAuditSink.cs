using Microsoft.Extensions.Logging;

namespace Jornada.Application;

/// <summary>
/// Default <see cref="IAuditSink"/>: logs the command TYPE and the outcome, nothing else. It is a placeholder until the
/// compliance module persists audit entries; registered with <c>TryAdd</c> so that one simply replaces it.
/// </summary>
internal sealed partial class LoggingAuditSink(ILogger<LoggingAuditSink> logger) : IAuditSink
{
    public ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Succeeded)
        {
            CommandSucceeded(entry.CommandType);
        }
        else
        {
            CommandFailed(entry.CommandType, entry.ErrorCode ?? "Unknown");
        }

        return ValueTask.CompletedTask;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Command {CommandType} succeeded")]
    private partial void CommandSucceeded(string commandType);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Command {CommandType} failed with {ErrorCode}")]
    private partial void CommandFailed(string commandType, string errorCode);
}
