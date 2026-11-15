using Microsoft.Extensions.Logging;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// Stand-in for a framework category that nobody has swept: writes a plain text (unclassified, like the messages of the framework) at the level it is
/// asked to, on the logger of any category. The level of a source-generated message is constant, hence one method per level.
/// </summary>
internal static partial class SyntheticLog
{
    public static void At(ILogger logger, LogLevel level, string text)
    {
        ArgumentNullException.ThrowIfNull(logger);

        switch (level)
        {
            case LogLevel.Trace:
                Trace(logger, text);
                break;
            case LogLevel.Debug:
                Debug(logger, text);
                break;
            case LogLevel.Information:
                Information(logger, text);
                break;
            case LogLevel.Warning:
                Warning(logger, text);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(level), level, "Trace, Debug, Information and Warning only.");
        }
    }

    [LoggerMessage(EventId = 200, Level = LogLevel.Trace, Message = "{Text}")]
    private static partial void Trace(ILogger logger, string text);

    [LoggerMessage(EventId = 201, Level = LogLevel.Debug, Message = "{Text}")]
    private static partial void Debug(ILogger logger, string text);

    [LoggerMessage(EventId = 202, Level = LogLevel.Information, Message = "{Text}")]
    private static partial void Information(ILogger logger, string text);

    [LoggerMessage(EventId = 203, Level = LogLevel.Warning, Message = "{Text}")]
    private static partial void Warning(ILogger logger, string text);
}
