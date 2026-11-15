using System.Collections;
using System.Text;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// Everything a log sink can read out of an exception: the type, message and call stack of the exception and of every inner one,
/// <see cref="Exception.Source"/>, <see cref="Exception.HelpLink"/>, the keys and values of <see cref="Exception.Data"/>, and the
/// whole <see cref="Exception.ToString"/> (which is what the OTLP exporter sends as <c>exception.stacktrace</c> and what the console
/// formatter prints). A leak assertion over this text covers every accessor an exporter or a formatter could use.
/// </summary>
internal static class ExceptionDump
{
    public static string? Of(Exception? exception)
    {
        if (exception is null)
        {
            return null;
        }

        var text = new StringBuilder();
        Append(text, exception, depth: 0);
        text.AppendLine(exception.ToString());
        return text.ToString();
    }

    private static void Append(StringBuilder text, Exception exception, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        text.AppendLine(exception.GetType().FullName)
            .AppendLine(exception.Message)
            .AppendLine(exception.StackTrace)
            .AppendLine(exception.Source)
            .AppendLine(exception.HelpLink);
        foreach (DictionaryEntry entry in exception.Data)
        {
            text.Append(entry.Key).Append('=').AppendLine(Convert.ToString(entry.Value, System.Globalization.CultureInfo.InvariantCulture));
        }

        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                Append(text, inner, depth + 1);
            }
        }
        else if (exception.InnerException is { } single)
        {
            Append(text, single, depth + 1);
        }
    }
}
