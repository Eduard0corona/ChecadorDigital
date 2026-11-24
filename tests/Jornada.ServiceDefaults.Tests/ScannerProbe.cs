using System.Collections;
using Microsoft.Extensions.Logging;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The ways that the framework and the libraries write a message, written by hand so that <see cref="LogTemplateScanner"/> has a control that is not the framework:
/// <c>LoggerMessage.Define</c> with the event id built in place (with and without a name), read from a static field and converted from an <c>int</c>; the extension
/// methods of <see cref="ILogger"/> with many arguments, a literal argument, a conditional argument, inside a handler and with the level as an argument; the code that the
/// built-in generator of <c>[LoggerMessage]</c> writes for more than 6 parameters (a state struct with the <c>{OriginalFormat}</c> tag); and a <c>[LoggerMessage]</c> of
/// 7 parameters, which in this repository the generator of Microsoft.Extensions.Telemetry compiles (the <c>{OriginalFormat}</c> tag in the generated method).
/// </summary>
internal static partial class ScannerProbe
{
    private static readonly EventId StaticId = new(3, "Static");

    private static readonly Action<ILogger, string, Exception?> WithAnEventId =
        LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1), "scanner probe with an event id {Text}");

    private static readonly Action<ILogger, string, Exception?> WithAName =
        LoggerMessage.Define<string>(LogLevel.Information, new EventId(2, "Named"), "scanner probe with a name {Text}");

    private static readonly Action<ILogger, string, Exception?> WithAStaticEventId =
        LoggerMessage.Define<string>(LogLevel.Error, StaticId, "scanner probe with a static event id {Text}");

    // The event id converted from an int (EventId.op_Implicit): the level is no longer right before a 'newobj EventId'.
    private static readonly Action<ILogger, string, Exception?> WithAnImplicitEventId =
        LoggerMessage.Define<string>(LogLevel.Warning, 7, "scanner probe with an implicit event id {Text}");

    public static void Write(ILogger logger, string text, ProbeRequest request, LogLevel level)
    {
        ArgumentNullException.ThrowIfNull(request);

        WithAnEventId(logger, text, null);
        WithAName(logger, text, null);
        WithAStaticEventId(logger, text, null);
        WithAnImplicitEventId(logger, text, null);
#pragma warning disable CA1848, CA2254, CA1873 // The extension methods with a literal template are the thing that the scanner has to read.
        logger.LogCritical("scanner probe by extension {Text}", text);

        // Five arguments read from properties, three of them boxed: the template is far from the call (more than 24 instructions).
        logger.LogWarning("scanner probe with five boxed arguments {Method} {Path} {Host} {Port} {Elapsed}", request.Method, request.Path, request.Host, request.Port, request.Elapsed);

        // A literal argument: the last string literal before the call is "GET", not the template.
        logger.LogInformation("scanner probe with a literal argument {Method} {Path}", "GET", request.Path);

        // A conditional argument: two branches push the value, they merge before the call.
        logger.LogWarning("scanner probe with a conditional argument {Text}", text.Length > 3 ? text : "short");

        // The level as an argument: a constant, and a variable (which the scanner reports as Unknown).
        logger.Log(LogLevel.Error, "scanner probe by Log with a level {Text}", text);
        logger.Log(level, "scanner probe by Log with a variable level {Text}", text);

        try
        {
            logger.LogDebug("scanner probe in a try {Text}", text);
        }
        catch (InvalidOperationException exception)
        {
            logger.LogError(exception, "scanner probe in a handler {Text}", text);
        }
#pragma warning restore CA1848, CA2254, CA1873

        WriteBuiltInSeven(logger, text);
        ExtendedSeven(logger, text, text, text, text, text, text, text);
    }

    /// <summary>What the built-in generator writes in the log method when it cannot use <c>Define</c>: the check of the level and a call of <c>ILogger.Log&lt;TState&gt;</c>.</summary>
    private static void WriteBuiltInSeven(ILogger logger, string text)
    {
        if (logger.IsEnabled(LogLevel.Warning))
        {
            logger.Log(LogLevel.Warning, new EventId(4, "BuiltInSeven"), new BuiltInSevenState(text), null, BuiltInSevenState.Format);
        }
    }

    [LoggerMessage(EventId = 5, Level = LogLevel.Debug, Message = "scanner probe of the extended generator {A} {B} {C} {D} {E} {F} {G}")]
    private static partial void ExtendedSeven(ILogger logger, string a, string b, string c, string d, string e, string f, string g);

    /// <summary>The state struct of the built-in generator for a message of 7 parameters: its indexer returns the template as the <c>{OriginalFormat}</c> tag.</summary>
    private readonly struct BuiltInSevenState(string text) : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private static readonly string[] Names = ["A", "B", "C", "D", "E", "F", "G"];

        public static readonly Func<BuiltInSevenState, Exception?, string> Format = (state, _) => state.ToString();

        public int Count => Names.Length + 1;

        public KeyValuePair<string, object?> this[int index] => index switch
        {
            >= 0 and < 7 => new KeyValuePair<string, object?>(Names[index], text),
            7 => new KeyValuePair<string, object?>("{OriginalFormat}", "scanner probe of the built-in generator {A} {B} {C} {D} {E} {F} {G}"),
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };

        public override string ToString() => $"scanner probe of the built-in generator {text} {text} {text} {text} {text} {text} {text}";

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>A request-like object whose properties the probe logs (strings and value types that are boxed).</summary>
internal sealed record ProbeRequest(string Method, string Path, string Host, int Port, double Elapsed);
