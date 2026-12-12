using System.CodeDom.Compiler;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jornada.FxLogGenerated;

/// <summary>
/// A type that somebody marked <c>[GeneratedCode]</c> by hand and that calls <c>ILogger.Log</c> with a free-text state: by the definition of the rule it is generated code (the mark
/// is all the rule can see) and it is not reported. The mark put on by hand is a declared limit of the rule, visible in a review.
/// </summary>
[GeneratedCode("Fixture", "1.0")]
internal sealed class MarkedType(ILogger logger)
{
    public void Emit(string state) => logger.Log(LogLevel.Information, new EventId(1), state, null, static (s, _) => s);

    /// <summary>A type nested in a marked type is generated too (the generator nests its helpers in the type it generates): its call is not reported either.</summary>
    internal sealed class NestedInMarked(ILogger logger)
    {
        public void Emit(string state) => logger.Log(LogLevel.Information, new EventId(2), state, null, static (s, _) => s);
    }
}

/// <summary>
/// A type with a <c>[LoggerMessage]</c> method (Microsoft.Gen.Logging generates its implementation and leaves no static field) and a <c>LoggerMessage.Define</c> written by hand in
/// its static initializer: nothing marks it as generated, so the call is reported.
/// </summary>
internal sealed partial class HandDefinedBesideLogMethod
{
    private static readonly Action<ILogger, string, Exception?> Hand = LoggerMessage.Define<string>(LogLevel.Information, new EventId(3), "Hand {Value}");

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Count {Count}")]
    public static partial void CountLogged(ILogger logger, int count);

    public static void Use(ILogger logger, string value) => Hand(logger, value, null);
}

/// <summary>A static field marked <c>[GeneratedCode]</c> that holds a <c>Define</c> delegate, in a type with no <c>[LoggerMessage]</c> method: it is not the shape of the integrated generator, so it is reported.</summary>
internal static class MarkedFieldWithoutLogMethods
{
    [GeneratedCode("Fixture", "1.0")]
    private static readonly Action<ILogger, string, Exception?> Marked = LoggerMessage.Define<string>(LogLevel.Information, new EventId(5), "Marked {Value}");

    public static void Use(ILogger logger, string value) => Marked(logger, value, null);
}

/// <summary>
/// The shape of the integrated generator (a <c>[LoggerMessage]</c> method and a static field marked <c>[GeneratedCode]</c>), written by hand: the <c>LoggerMessage.Define</c> of the
/// static initializer is the one the rule lets through (the parameters of the declaration are inspected on their own). What is not a <c>Define</c> of the static initializer is still
/// reported: a call to <c>ILogger.Log</c> from the static initializer, and a <c>Define</c> from an instance constructor.
/// </summary>
internal sealed partial class MarkedFieldAndLogMethod
{
    [GeneratedCode("Fixture", "1.0")]
    private static readonly Action<ILogger, string, Exception?> Marked;

    static MarkedFieldAndLogMethod()
    {
        Marked = LoggerMessage.Define<string>(LogLevel.Information, new EventId(6), "Marked {Value}");
        ILogger sink = NullLoggerFactory.Instance.CreateLogger("fixture");
        sink.Log(LogLevel.Information, new EventId(7), "free text", null, static (s, _) => s);
    }

    public MarkedFieldAndLogMethod()
    {
        _ = LoggerMessage.Define<string>(LogLevel.Information, new EventId(8), "Instance {Value}");
    }

    [LoggerMessage(EventId = 9, Level = LogLevel.Information, Message = "Counted {Count}")]
    public static partial void Counted(ILogger logger, int count);

    public static void Use(ILogger logger, string value) => Marked(logger, value, null);
}
