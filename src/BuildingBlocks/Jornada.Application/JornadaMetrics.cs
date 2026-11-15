using System.Diagnostics.Metrics;
using Jornada.SharedKernel.Telemetry;

namespace Jornada.Application;

/// <summary>
/// The instruments of the dispatcher (05 §3.5, §16), created on the one platform meter that SharedKernel owns
/// (<see cref="JornadaTelemetry.Meter"/>): this type only declares what the dispatcher measures and creates no meter of its own.
/// Tag names and outcome values come from <see cref="JornadaTelemetry"/>, the same vocabulary the host pipeline uses to filter
/// the exported tags (PRV-002), so the two cannot drift apart. Modules create their own instruments on
/// <see cref="JornadaTelemetry.Meter"/> (<c>punch.received</c>, <c>ledger.append.duration</c>...).
/// </summary>
internal static class JornadaMetrics
{
    /// <summary><c>command.handled</c> counter and <c>command.duration</c> histogram (milliseconds), tagged <c>command.type</c> and <c>outcome</c>.</summary>
    internal static RequestInstruments Commands { get; } = new(JornadaTelemetry.Meter, "command", JornadaTelemetry.Tags.CommandType);

    /// <summary><c>query.handled</c> counter and <c>query.duration</c> histogram (milliseconds), tagged <c>query.type</c> and <c>outcome</c>.</summary>
    internal static RequestInstruments Queries { get; } = new(JornadaTelemetry.Meter, "query", JornadaTelemetry.Tags.QueryType);

    /// <summary>The pair of instruments of one request kind, and the name of the tag that carries the request type.</summary>
    internal sealed class RequestInstruments(Meter meter, string kind, string typeTag)
    {
        /// <summary>Name of the tag with the full name of the request type (<c>command.type</c> or <c>query.type</c>).</summary>
        public string TypeTag { get; } = typeTag;

        public Counter<long> Handled { get; } = meter.CreateCounter<long>($"{kind}.handled", description: $"Number of {kind}s handled, by type and outcome.");

        public Histogram<double> Duration { get; } = meter.CreateHistogram<double>($"{kind}.duration", unit: "ms", description: $"Duration of {kind} handling, by type and outcome.");
    }
}
