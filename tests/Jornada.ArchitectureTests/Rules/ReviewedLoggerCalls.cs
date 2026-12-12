namespace Jornada.ArchitectureTests.Rules;

/// <summary>
/// A call to <c>ILogger.Log</c>, <c>ILogger.BeginScope</c> or <c>LoggerMessage.Define*</c> made from code that is not generated, accepted after review.
/// </summary>
/// <param name="Assembly">Simple name of the assembly that contains the call.</param>
/// <param name="Method">Full name of the method that makes the call: <c>Namespace.Type.Method</c> (nested types as <c>Outer+Inner</c>).</param>
/// <param name="Api">The API called: <c>ILogger.Log</c>, <c>ILogger.BeginScope</c>, <c>LoggerMessage.Define</c> or <c>LoggerMessage.DefineScope</c>.</param>
/// <param name="Reason">Why the values it logs are already classified (or cannot identify a person), and who writes them.</param>
internal sealed record ReviewedLoggerCall(string Assembly, string Method, string Api, string Reason);

/// <summary>
/// The reviewed list for the second half of rule R8 (SEC-047, PRV-002): the only places of <c>src/</c> that may call <c>ILogger.Log&lt;TState&gt;</c>,
/// <c>ILogger.BeginScope&lt;TState&gt;</c> or <c>LoggerMessage.Define*</c>/<c>DefineScope*</c> outside generated code. Those APIs take their
/// values as they are (a state object and a formatter, or the arguments of a delegate): there is no parameter to classify, so a log written with
/// them reaches every sink in the clear. A log is declared with <c>[LoggerMessage]</c>, whose generated code (marked <c>[GeneratedCode]</c>) is
/// the one place that calls them. This list is for code that is not a log declaration: a decorator of <c>ILogger</c> that forwards what it
/// receives. Keep it minimal; the rule reports an entry that no longer matches a call.
/// </summary>
internal static class ReviewedLoggerCalls
{
    /// <summary>The calls reviewed and accepted in the real solution.</summary>
    public static IReadOnlyList<ReviewedLoggerCall> Official { get; } =
    [
        new(
            "Jornada.ServiceDefaults",
            "Jornada.ServiceDefaults.ExceptionRedactingLoggerFactory+ExceptionRedactingLogger.Log",
            "ILogger.Log",
            "The decorator that replaces the exception of every log of the process by its redacted form forwards the state and the formatter it receives, untouched, "
            + "to the inner logger: the state was built by a [LoggerMessage] method (its parameters classified) or by third-party code. The decorator is the control, not a source of data."),
    ];
}
