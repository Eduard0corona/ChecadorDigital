using Microsoft.Extensions.Logging;

namespace Jornada.FxLogIntegrated;

internal static partial class IntegratedLogs
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Started")]
    public static partial void Started(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Failed with code {Code}")]
    public static partial void Failed(ILogger logger, int code);
}
