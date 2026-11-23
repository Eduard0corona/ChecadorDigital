using Microsoft.Extensions.Logging;

namespace Jornada.FxLogIntegratedViolator;

/// <summary>Log declarations whose generator is the integrated one, which accepts a parameter that Microsoft.Gen.Logging refuses.</summary>
internal static partial class IntegratedViolatorLogs
{
    /// <summary>An <c>object</c>: whatever it holds is written as is. Not on the closed list, so it needs a classification.</summary>
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Value {Value}")]
    public static partial void ObjectLogged(ILogger logger, object value);

#pragma warning disable SYSLIB1013 // Fixture de R8: una excepción en la plantilla se formatea con su ToString() dentro del mensaje, y la regla debe pedir su clasificación.
    /// <summary>An exception referenced in the template: the integrated generator only warns (SYSLIB1013) and writes its ToString() in the message, so it is data, not the exception of the call.</summary>
    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed with {Error}")]
    public static partial void TemplateExceptionLogged(ILogger logger, Exception error);
#pragma warning restore SYSLIB1013

    /// <summary>Numbers and the logger: nothing to classify, not reported.</summary>
    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Failed with code {Code}")]
    public static partial void Failed(ILogger logger, int code);
}
