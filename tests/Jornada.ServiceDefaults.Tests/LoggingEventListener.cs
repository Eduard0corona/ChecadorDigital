using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Globalization;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// What any in-process <see cref="EventListener"/> (and so a dotnet-trace or dotnet-monitor session) receives from the event-source
/// logging provider (<c>Microsoft-Extensions-Logging</c>) when it asks for every category at Trace level. That provider does not obey
/// the logging filter rules of the host, which is why a deployed host must not register it (SEC-047). Create it BEFORE the host.
/// </summary>
internal sealed class LoggingEventListener : EventListener
{
    private readonly ConcurrentQueue<string> _payloads = new();
    private EventSource? _source;

    /// <summary>The text of every event received, one line per event.</summary>
    public string Text => string.Join('\n', _payloads);

    /// <summary>Number of events received (0 when the provider is not registered, which is the point).</summary>
    public int Count => _payloads.Count;

    /// <summary>
    /// Asks the event source again for every category at Trace. The first listener of a process can be enabled before the logging provider
    /// of the host exists, and then it hears nothing: call this after the host started so the answer does not depend on the order.
    /// </summary>
    public void Enable()
    {
        if (_source is { } source)
        {
            // Keywords: Message (1), FormattedMessage (2), JsonMessage (4). FilterSpecs "*:Trace" asks for every category at Trace.
            EnableEvents(source, EventLevel.LogAlways, (EventKeywords)7, new Dictionary<string, string?> { ["FilterSpecs"] = "*:Trace" });
        }
    }

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        ArgumentNullException.ThrowIfNull(eventSource);

        if (eventSource.Name == "Microsoft-Extensions-Logging")
        {
            _source = eventSource;
            Enable();
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);

        if (eventData.EventSource.Name != "Microsoft-Extensions-Logging")
        {
            return;
        }

        _payloads.Enqueue(string.Join(" | ", (eventData.Payload ?? []).Select(item => Convert.ToString(item, CultureInfo.InvariantCulture))));
    }
}
