using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>One log entry as a sink receives it: formatted text plus the structured key/value pairs, all as text.</summary>
internal sealed record CapturedLog(
    string Category,
    LogLevel Level,
    EventId EventId,
    string FormattedMessage,
    IReadOnlyList<KeyValuePair<string, string>> State,
    string? ExceptionText = null)
{
    /// <summary>Every string the entry exposes: the formatted message, the keys and the text of every value, and the exception.</summary>
    public IEnumerable<string> AllText()
    {
        yield return FormattedMessage;
        foreach (var pair in State)
        {
            yield return pair.Key;
            yield return pair.Value;
        }

        if (ExceptionText is not null)
        {
            yield return ExceptionText;
        }
    }

    public string? Value(string key) => State.FirstOrDefault(pair => pair.Key == key).Value;
}

/// <summary>
/// In-memory <see cref="ILoggerProvider"/>. It sits after the redaction stage of the logging pipeline, exactly where the
/// console and OpenTelemetry providers sit, so it sees what any real sink would see.
/// </summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyList<CapturedLog> Entries => [.. _entries];

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // Redacted values reach the sinks as pooled objects that are only valid during this call: turn everything into text now.
            var pairs = new List<KeyValuePair<string, string>>();
            if (state is IEnumerable<KeyValuePair<string, object?>> source)
            {
                foreach (var pair in source)
                {
                    pairs.Add(new(pair.Key, Convert.ToString(pair.Value, CultureInfo.InvariantCulture) ?? string.Empty));
                }
            }

            // The exception is dumped now, with every accessor a sink could read (see ExceptionDump).
            entries.Enqueue(new CapturedLog(category, logLevel, eventId, formatter(state, exception), pairs, ExceptionDump.Of(exception)));
        }
    }
}
