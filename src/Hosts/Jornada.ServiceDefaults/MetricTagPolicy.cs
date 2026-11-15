using System.Collections.Frozen;
using System.Diagnostics.Metrics;
using Jornada.SharedKernel.Telemetry;
using OpenTelemetry.Metrics;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Which tag NAMES a metric instrument may carry on its way to an exporter (PRV-002, SEC-047, TST-076): the view that <c>AddServiceDefaults</c>
/// registers for every instrument of every meter the pipeline listens to. The instruments of the <c>Jornada</c> meter keep the names of
/// <see cref="JornadaTelemetry.AllowedTagNames"/>; every other instrument (ASP.NET Core, Kestrel, routing, HttpClient, DNS, the runtime, anything a host
/// subscribes to later) keeps only the names of <see cref="Allowed"/>, the ones that the stock instrumentations emit, each with its reason.
/// </summary>
/// <remarks>
/// <para>
/// WHY (round 4, V3-PRIV 1): the twin of the span filter. The stock instruments take tags from the application: an endpoint that does
/// <c>Features.Get&lt;IHttpMetricsTagsFeature&gt;().Tags.Add(new("employee.email", email))</c> adds a dimension to <c>http.server.request.duration</c>, and a call
/// that registers <c>HttpMetricsEnrichmentContext.AddCallback(request, c =&gt; c.AddCustomTag("worker.email", email))</c> adds one to
/// <c>http.client.request.duration</c>, with any name and any value; they are the documented idioms of ASP.NET Core and HttpClient for "one more dimension"
/// (a tenant, an employee id), and the metrics pipeline has no processor: a view is the only place where a tag can be dropped. Without this view the
/// tag reached the exported metrics, the OTLP wire and the Azure Monitor wire (test
/// <c>PRV_002_ACustomTagOnTheStockHttpMetricsNeverReachesAnyExporterAndTheControlShowsItDoes</c>).
/// </para>
/// <para>
/// WHERE THE LIST COMES FROM: evidence, not memory. <c>StockMetricTagTests</c> runs a host with the stock instrumentations of this pipeline under
/// the traffic that makes each of them emit (requests that match, do not match, fail, are rate limited and are handled by an exception handler; outgoing
/// calls that work, fail and need a DNS lookup; the runtime) and compares what the instruments RAW emit with this list, so a name that a newer version
/// of an instrumentation adds fails that test (a diagnostic is lost first, which is the safe direction: add the name here, with its reason, after reading
/// what it holds). <see cref="Dropped"/> lists the names that the instruments do emit and that stay out on purpose.
/// </para>
/// <para>
/// WHAT THIS DOES NOT COVER (declared; the controls are in the next paragraph): the VALUES of the allowed names. A view keeps or drops a key and cannot look at a value, and
/// a tag that repeats an allowed name (<c>Tags.Add(new("http.route", email))</c>) is kept with whatever text it carries (test
/// <c>PRV_002_ResidueTheValueOfAnAllowedNameOnAStockMetricIsNotFiltered</c> pins it). The stock instrumentations write protocol data under those names (the
/// route TEMPLATE, the status code, a method already normalized to the known ones or <c>_OTHER</c>, a type name, a host name chosen by the platform); the
/// meters of the metrics of the Azure Monitor distro that live in its own provider (standard metrics, performance counters, statsbeat) do not go through this
/// view and get their dimensions from the spans, which the span filter has already reduced. The tag names of a SignalR, TLS or authentication meter
/// that a later block turns on are not in the list on purpose (no evidence yet): the block adds them with the sweep that shows what they hold.
/// </para>
/// <para>
/// CONTROLS FOR THE VALUES: (1) <c>BannedSymbols.txt</c> bans the two ways to add a tag to a stock metric (<c>IHttpMetricsTagsFeature.Tags</c>,
/// <c>HttpMetricsEnrichmentContext.AddCustomTag</c> and <c>AddCallback</c>; RS0030 is an error), with a message that points to <see cref="JornadaTelemetry"/>;
/// (2) a meter that nobody registered with <c>AddMeter</c> reaches no exporter (test
/// <c>PRV_002_AMeterNobodyRegisteredNeverReachesAnExporterAndOneRegisteredOnlyKeepsTheListedNames</c> shows it), and the creation of a <c>Meter</c> outside SharedKernel
/// is an architecture rule (<c>TelemetryOwnership</c>); (3) code review for what a call that suppresses the ban writes.
/// </para>
/// </remarks>
internal static class MetricTagPolicy
{
    /// <summary>A tag name and why it is (or is not) on the list.</summary>
    /// <param name="Name">The tag name, exactly as the instrumentation writes it.</param>
    /// <param name="Reason">What it holds and why that is protocol or framework data and never the data of a person.</param>
    internal readonly record struct Entry(string Name, string Reason);

    /// <summary>The names that stock instruments may carry, each with its reason. Adding one needs the evidence of <c>StockMetricTagTests</c>.</summary>
    internal static IReadOnlyList<Entry> Allowed { get; } =
    [
        new("http.request.method", "Method of the request or of the call, already normalized by the instrumentations to the known methods or '_OTHER' (a CURP sent as a method becomes '_OTHER')."),
        new("http.response.status_code", "Status code of the response (200, 404, 500): a number, never text."),
        new("http.route", "Route TEMPLATE of the endpoint ('/employees/{id}/punches'), never the concrete path; absent when no route matched."),
        new("url.scheme", "'http' or 'https': the scheme of the request or of the call, a closed set."),
        new("network.protocol.name", "Protocol of the connection ('http'); Kestrel connection metrics."),
        new("network.protocol.version", "HTTP version ('1.1', '2'); server, client and Kestrel metrics."),
        new("network.transport", "Transport of the connection ('tcp', 'unix'); Kestrel metrics."),
        new("network.type", "Address family of the connection ('ipv4', 'ipv6'); Kestrel metrics."),
        new("server.address", "Where the call went (client metrics: the host that the platform calls, as in the spans) or the address the host listens on (Kestrel); never the address of the caller."),
        new("server.port", "Port of the host that is called or of the listener."),
        new("error.type", "Name of the exception type ('System.InvalidOperationException'), 'connection_error' or the status code that made the operation fail: a type name or a code, not a message."),
        new("http.connection.state", "'active' or 'idle': state of an outgoing connection."),
        new("aspnetcore.request.is_unhandled", "Whether the request ended in an unhandled exception: a boolean."),
        new("aspnetcore.routing.is_fallback", "Whether the matched endpoint was a fallback: a boolean."),
        new("aspnetcore.routing.match_status", "Outcome of the route matching ('success', 'failure'): a closed set."),
        new("aspnetcore.memory_pool.owner", "Name of the component that owns a memory pool ('kestrel'): a closed set."),
        new("aspnetcore.diagnostics.exception.result", "What the exception handler did with an exception ('handled', 'unhandled', 'skipped', 'aborted'): a closed set."),
        new("aspnetcore.diagnostics.handler.type", "Type name of the exception handler that dealt with the exception: a type name of the code."),
        new("aspnetcore.rate_limiting.policy", "Name of the rate-limiting policy, chosen in code when the host is configured, never taken from a request."),
        new("aspnetcore.rate_limiting.result", "What the limiter decided ('acquired', 'request_canceled', ...): a closed set."),
        new("dns.question.name", "Host name that the HttpClient resolves: the host that the platform calls (the same text as server.address of the call), never taken from a request."),
        new("gc.heap.generation", "Generation of the garbage collector heap ('gen0', 'gen1', 'gen2', 'loh', 'poh'): a closed set; runtime metrics."),
        new("cpu.mode", "'user' or 'system': which kind of processor time the runtime metric counts, a closed set."),
    ];

    /// <summary>Names that the stock instruments emit and that are NOT exported, each with the reason.</summary>
    internal static IReadOnlyList<Entry> Dropped { get; } =
    [
        new("network.peer.address", "IP address of the peer of a connection (http.client.connection.duration, http.client.open_connections): for the instruments of a server it is the address of the CALLER, an IP is personal data (the span filter blocks it too), and the host that a client called is already in server.address."),
    ];

    private static readonly FrozenSet<string> AllowedNames = Allowed.Select(static entry => entry.Name).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The allowed names, for the tests that prove each of them against the instruments.</summary>
    internal static IReadOnlyCollection<string> AllowedTagNames => AllowedNames;

    /// <summary>
    /// The view of an instrument: the tag names of <see cref="JornadaTelemetry.AllowedTagNames"/> for the <c>Jornada</c> meter and <see cref="Allowed"/>
    /// for every other. It never returns <c>null</c>: no instrument keeps tags that nobody listed (a default stream would keep all of them).
    /// </summary>
    /// <param name="instrument">The instrument that the pipeline is about to aggregate.</param>
    /// <returns>The configuration of its metric stream.</returns>
    internal static MetricStreamConfiguration ViewFor(Instrument instrument)
    {
        ArgumentNullException.ThrowIfNull(instrument);

        return new MetricStreamConfiguration
        {
            TagKeys = string.Equals(instrument.Meter.Name, JornadaTelemetry.MeterName, StringComparison.Ordinal)
                ? [.. JornadaTelemetry.AllowedTagNames]
                : [.. AllowedNames],
        };
    }
}
