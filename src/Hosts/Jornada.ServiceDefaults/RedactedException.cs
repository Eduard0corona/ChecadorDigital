using System.Text;

namespace Jornada.ServiceDefaults;

/// <summary>
/// What is left of an exception once it is made safe to log (SEC-047, PRV-002): the exception TYPE, the call stack and the same
/// for its inner exceptions, and nothing else. The message, <see cref="Exception.Data"/>, <see cref="Exception.Source"/> and
/// <see cref="Exception.HelpLink"/> are never copied, because exception messages routinely embed the values that failed (an
/// e-mail that did not parse, a CURP that violated a constraint, a connection string).
/// </summary>
/// <remarks>
/// A call stack holds method and type names and file paths of the build, never argument values, so it is kept (it is the
/// diagnostic that tells where the failure happened). Every accessor of this type is safe: <see cref="Exception.Message"/>,
/// <see cref="StackTrace"/>, <see cref="ToString"/> and <see cref="Exception.InnerException"/> only expose type names and stack
/// frames, which is what exporters (OTLP, Azure Monitor) and console formatters read. The original exception is not kept alive.
/// </remarks>
internal sealed class RedactedException : Exception
{
    private const int MaxNodes = 16;
    private const string MessagePlaceholder = "[message redacted]";

    private readonly string? _stackTrace;
    private readonly IReadOnlyList<RedactedException> _inners;

    private RedactedException(string originalTypeName, string? stackTrace, IReadOnlyList<RedactedException> inners)
        : base($"{originalTypeName}: {MessagePlaceholder}", inners.Count > 0 ? inners[0] : null)
    {
        OriginalTypeName = originalTypeName;
        _stackTrace = stackTrace;
        _inners = inners;
    }

    /// <summary>Full name of the type of the exception that was redacted (for example <c>System.InvalidOperationException</c>).</summary>
    public string OriginalTypeName { get; }

    /// <summary>Call stack of the original exception (method names only), or <c>null</c> if it was never thrown.</summary>
    public override string? StackTrace => _stackTrace;

    /// <summary>
    /// Makes an exception safe to log. Returns <c>null</c> for <c>null</c> and the same instance when it is already redacted.
    /// </summary>
    /// <param name="exception">The exception to redact.</param>
    /// <returns>A <see cref="RedactedException"/> with the type and stack of the exception and of its inner exceptions.</returns>
    public static RedactedException? From(Exception? exception)
    {
        if (exception is null)
        {
            return null;
        }

        var budget = MaxNodes;
        return Redact(exception, ref budget);
    }

    /// <summary>Type, message placeholder and stack of this exception and of its inner exceptions, in the layout of <see cref="Exception.ToString"/>.</summary>
    /// <returns>The text; it never includes the original message.</returns>
    public override string ToString()
    {
        var text = new StringBuilder();
        Append(text, this, indent: 0);
        return text.ToString();
    }

    private static RedactedException Redact(Exception exception, ref int budget)
    {
        if (exception is RedactedException already)
        {
            return already;
        }

        budget--;
        List<Exception> sources = [];
        if (exception is AggregateException aggregate)
        {
            sources.AddRange(aggregate.InnerExceptions);
        }
        else if (exception.InnerException is { } single)
        {
            sources.Add(single);
        }

        var inners = new List<RedactedException>(sources.Count);
        foreach (var source in sources)
        {
            // The budget also bounds pathological graphs (an aggregate that contains itself, thousands of inner exceptions).
            if (budget <= 0)
            {
                break;
            }

            inners.Add(Redact(source, ref budget));
        }

        return new RedactedException(exception.GetType().FullName ?? exception.GetType().Name, exception.StackTrace, inners);
    }

    private static void Append(StringBuilder text, RedactedException exception, int indent)
    {
        var padding = new string(' ', indent);
        text.Append(padding).Append(exception.Message);
        if (exception._stackTrace is { Length: > 0 } stack)
        {
            text.AppendLine().Append(padding).Append(stack);
        }

        foreach (var inner in exception._inners)
        {
            text.AppendLine().Append(padding).Append(" ---> ");
            Append(text, inner, indent + 2);
        }
    }
}
