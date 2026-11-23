using Jornada.SharedKernel;
using Jornada.SharedKernel.Privacy;
using Microsoft.Extensions.Logging;

namespace Jornada.FxLogViolator;

/// <summary>What a log declaration looks like when nobody classified its parameters.</summary>
public enum FxKind
{
    /// <summary>A kind.</summary>
    One,
}

/// <summary>A summary whose properties are not classified (logged through <c>[LogProperties]</c>).</summary>
/// <param name="Email">A string without classification.</param>
/// <param name="EmployeeGuid">A Guid without classification.</param>
/// <param name="Count">A number: it cannot identify anybody.</param>
/// <param name="Address">A nested object whose own properties are not classified either.</param>
internal sealed record UnclassifiedSummary(string Email, Guid EmployeeGuid, int Count, UnclassifiedAddress Address);

/// <summary>A nested object of <see cref="UnclassifiedSummary"/>.</summary>
/// <param name="Street">A string without classification.</param>
internal sealed record UnclassifiedAddress(string Street);

/// <summary>
/// A summary whose nested object classifies its own member but is not classified as a whole. Without <c>Transitive = true</c> the generator logs the nested object with its
/// <c>ToString()</c> (<c>InnerClassifiedAddress { Street = ... }</c>, in the clear): the inner classification is never applied, so the rule must report the member.
/// </summary>
/// <param name="Count">A number.</param>
/// <param name="Address">A nested object classified inside, not as a whole.</param>
internal sealed record InnerClassifiedSummary(int Count, InnerClassifiedAddress Address);

/// <summary>A nested object of <see cref="InnerClassifiedSummary"/>.</summary>
/// <param name="Street">Personal data, classified here: not enough when the parent is logged without Transitive.</param>
internal sealed record InnerClassifiedAddress([property: PersonalData] string Street);

internal sealed partial class PunchLogs(ILogger<PunchLogs> logger)
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Punch of {Email}")]
    public partial void EmailLogged(string email);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Worker {Employee} {Raw}")]
    public partial void WorkerLogged(EmployeeId employee, Guid raw);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "At {Latitude} {Longitude} {Accuracy} {Optional}")]
    public partial void LocationLogged(double latitude, decimal longitude, float accuracy, Guid? optional);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Related {Ids}")]
    public partial void ManyLogged(IReadOnlyList<Guid> ids);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "Summary")]
    public partial void SummaryLogged([LogProperties] UnclassifiedSummary summary);

#pragma warning disable EXTEXP0003 // Fixture de R8: Transitive es experimental en Microsoft.Extensions.Telemetry.Abstractions y la regla debe leerlo.
    [LoggerMessage(EventId = 10, Level = LogLevel.Information, Message = "Summary transitive")]
    public partial void SummaryTransitiveLogged([LogProperties(Transitive = true)] UnclassifiedSummary summary);
#pragma warning restore EXTEXP0003

    [LoggerMessage(EventId = 11, Level = LogLevel.Information, Message = "Summary classified inside")]
    public partial void InnerClassifiedLogged([LogProperties] InnerClassifiedSummary summary);

    [LoggerMessage(EventId = 6, Level = LogLevel.Information, Message = "Mixed {Kind} {Token} {Count}")]
    public partial void MixedLogged(string kind, [SensitiveData] string token, int count);

    [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "Plain {Count} {Flag} {Kind}")]
    public partial void PlainLogged(int count, bool flag, FxKind kind);

    [LoggerMessage(EventId = 8, Level = LogLevel.Warning, Message = "Failed")]
    public partial void FailureLogged(Exception exception);

    /// <summary>The string of this one is reviewed (the rule is given it in an allow list by the test).</summary>
    [LoggerMessage(EventId = 9, Level = LogLevel.Information, Message = "Reviewed {Kind}")]
    public partial void ReviewedLogged(string kind);

    public void TemplateCall(EmployeeId employee)
    {
        logger.LogInformation("Punch of {Employee}", employee);
        using var scope = logger.BeginScope("Employee {Employee}", employee);
    }

    /// <summary>ILogger.Log&lt;TState&gt; called by hand: the state and the formatter are free text with no parameter to classify.</summary>
    public void DirectLog(string email) =>
        logger.Log(LogLevel.Information, new EventId(10), email, null, static (state, _) => state);

    /// <summary>ILogger.BeginScope&lt;TState&gt; called by hand: the state of the scope goes to the providers as it is.</summary>
    public IDisposable? DirectScope(string email) => logger.BeginScope(email);

    /// <summary>The same call made in a lambda that captures this object.</summary>
    public Action<string> DeferredLog() => email => logger.Log(LogLevel.Warning, new EventId(11), email, null, static (state, _) => state);

    /// <summary>The same call made in a lambda that captures a parameter: the compiler moves it to a closure class of its own, but the call still comes from this code.</summary>
    public static Action<string> DeferredWithClosure(ILogger target) =>
        email => target.Log(LogLevel.Warning, new EventId(13), email, null, static (state, _) => state);
}

/// <summary>What CA1848 suggests instead of a template: <c>LoggerMessage.Define</c> and <c>DefineScope</c>, whose values have no classification metadata.</summary>
internal static class DefinedLogs
{
    private static readonly Action<ILogger, string, Exception?> PunchOf =
        LoggerMessage.Define<string>(LogLevel.Information, new EventId(12), "Punch of {Curp}");

    private static readonly Func<ILogger, string, IDisposable?> ScopeOf = LoggerMessage.DefineScope<string>("Scope of {Curp}");

    public static void Punch(ILogger logger, string curp) => PunchOf(logger, curp, null);

    public static IDisposable? Scope(ILogger logger, string curp) => ScopeOf(logger, curp);
}

/// <summary>
/// A summary with an exception as DATA (a member of a <c>[LogProperties]</c> object): the generator writes it with its <c>ToString()</c> (message, inner exceptions and stack,
/// which can quote a CURP from a constraint error), and the exception layer never sees it: it redacts only the exception argument of the call.
/// </summary>
/// <param name="Count">A number.</param>
/// <param name="LastError">An exception as data: needs a classification like any other member.</param>
internal sealed record ExceptionSummary(int Count, InvalidOperationException? LastError);

/// <summary>
/// Exceptions that are data, not the exception of the call: R8 must ask for their classification. (An exception referenced in the template is refused by this generator,
/// LOGGEN009; the integrated one only warns, SYSLIB1013: that case is in FxLogIntegratedViolator.)
/// </summary>
internal sealed partial class ExceptionDataLogs(ILogger<ExceptionDataLogs> logger)
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Summary with an error")]
    public partial void ExceptionSummaryLogged([LogProperties] ExceptionSummary summary);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Failed twice")]
    public partial void TwoExceptionsLogged(Exception exception, Exception other);

}
