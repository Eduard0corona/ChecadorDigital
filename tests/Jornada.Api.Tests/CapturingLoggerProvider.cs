using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Jornada.Api.Tests;

/// <summary>One log entry as a provider receives it: the formatted message and the full text of the exception, if any.</summary>
internal sealed record CapturedLog(string Category, LogLevel Level, string Message, string? ExceptionText);

/// <summary>Records everything the logging pipeline hands to a provider, so tests can assert what reaches the logs (SEC-047).</summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<CapturedLog> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            entries.Enqueue(new CapturedLog(category, logLevel, formatter(state, exception), exception?.ToString()));
        }
    }
}
