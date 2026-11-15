using Microsoft.Extensions.Logging;

namespace Jornada.FxLogIntegratedViolator;

/// <summary>Log declarations whose generator is the integrated one, which accepts a parameter that Microsoft.Gen.Logging refuses.</summary>
internal static partial class IntegratedViolatorLogs
{
    /// <summary>An <c>object</c>: whatever it holds is written as is. Not on the closed list, so it needs a classification.</summary>
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Value {Value}")]
    public static partial void ObjectLogged(ILogger logger, object value);

    /// <summary>Numbers and the logger: nothing to classify, not reported.</summary>
    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Failed with code {Code}")]
    public static partial void Failed(ILogger logger, int code);
}
