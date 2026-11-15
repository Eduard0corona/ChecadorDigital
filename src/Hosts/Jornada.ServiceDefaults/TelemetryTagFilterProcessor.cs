using System.Collections.Frozen;
using System.Diagnostics;
using Jornada.SharedKernel.Telemetry;
using OpenTelemetry;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Last line of defense for spans (PRV-002, TST-076): for every span it clears the status description and the trace state and removes
/// every tag that is not on an allow-list; for the spans of the <c>Jornada</c> source the list is <see cref="JornadaTelemetry.AllowedTagNames"/>
/// (and the value must have the shape the tag promises) and the display name is restored to the operation name; for the spans of every other source
/// (ASP.NET Core server, HttpClient client, a library) the list is the names that the stock instrumentations emit plus the ones of
/// <c>Jornada</c>, a block-list of the tags that identify the caller stays as a second net, and the tags that hold a URL keep only its
/// origin. Runs before the exporters, so no exporter (Application Insights, OTLP) ever receives what it removes.
/// </summary>
/// <remarks>
/// <para>
/// The path of a request is personal data in waiting: a route such as <c>/employees/{id}</c> carries the identifier of a worker
/// in the concrete URL. Server spans therefore keep only the route TEMPLATE (<c>http.route</c>, and a span name built from it);
/// client spans keep only scheme, host and port of the URL they called (the path of an outgoing call can hold the same ids).
/// </para>
/// <para>
/// WHAT IT COVERS: the tags of every span (allow-list for every source; round 3, V2-PRIV 2: <c>Activity.Current</c> inside a handler is the
/// SERVER span, not a <c>Jornada</c> one, so <c>Activity.Current?.SetTag("employee.email", email)</c> used to reach the exporters with the
/// block-list of round 2), the values of the closed-value tags (<see cref="JornadaTelemetry.IsValidTagValue"/>), the status description of every
/// span (<c>SetStatus(Error, ex.Message)</c> is the usual way an exception message reaches a span), the trace state (the <c>tracestate</c> header
/// that the CLIENT sends arrives as the trace state of the server span and OTLP exports it as <c>trace_state</c>; it is the caller's text), the own
/// baggage of the span (neither real exporter reads it; the getter of <see cref="Activity.Baggage"/> also walks the parents, whose baggage stays), the
/// display name of a <c>Jornada</c> span (reset to the operation name, so a later assignment of <c>DisplayName</c> does not survive) and the display
/// name of a server span (built from the method and the route template).
/// </para>
/// <para>
/// WHAT THE ALLOW-LIST LEAVES OUT ON PURPOSE (checked against the tags that the instrumentations emit and the tags that the Azure Monitor exporter
/// reads): the names the exporter consumes to OVERRIDE a field of its telemetry (<c>microsoft.client.ip</c> becomes the client IP,
/// <c>microsoft.user.account_id</c>, <c>microsoft.session.id</c>, <c>microsoft.request.url</c>, <c>microsoft.dependency.data</c>...), which is why
/// there is no <c>microsoft.*</c> prefix on it; <c>http.request.method_original</c> and the captured headers (<c>http.request.header.*</c>), which are
/// text of the caller (a method is a token: a CURP is a valid one); and everything the instrumentation of a later version adds that is not named here
/// (a diagnostic tag that is lost is added to the list with evidence; a tag that leaks cannot be taken back). The one <c>microsoft.*</c> name that stays is
/// <c>microsoft.sample_rate</c>, only as a number between 0 and 100: the sampler of the Azure Monitor distro writes it on every span and its exporter
/// divides the counts of Application Insights by it.
/// </para>
/// <para>
/// WHAT IT CANNOT COVER (honest limits, verified): the EVENTS of a span (<see cref="ActivityEvent"/> and its tags, including the
/// <c>exception</c> event that <c>Activity.AddException</c> creates with the message and the stack of the exception) and the LINKS of a
/// span. <see cref="Activity"/> has no way to remove or change an event once it was added, and the exporters read them when the span
/// ends, so no processor can filter them. The same goes for the operation name given when a span is started (it is also the
/// default display name and is exported as the span name) and for the VALUES of the tags that are allowed: an allowed name keeps what its
/// emitter wrote (the stock instrumentations write protocol data; a call that suppresses RS0030 could put text under an allowed name). The control
/// for the first group is not in this class: <c>BannedSymbols.txt</c> bans <c>Activity.AddEvent</c>, <c>AddException</c>, <c>AddLink</c>, <c>SetStatus</c>,
/// <c>DisplayName</c>, <c>SetTag</c>, <c>AddTag</c>, <c>AddBaggage</c>, <c>SetBaggage</c>, <c>TraceStateString</c> and <c>ActivitySource.StartActivity</c> (RS0030,
/// an error) and, round 4 (V3-PRIV 4), the same things through the trace API of OpenTelemetry that the hosts can reach (<c>Tracer.StartSpan</c>/<c>StartActiveSpan</c>/<c>StartRootSpan</c>,
/// <c>TelemetrySpan.SetAttribute</c>/<c>AddEvent</c>/<c>AddLink</c>/<c>RecordException</c>/<c>SetStatus</c>/<c>UpdateName</c>, <c>Status.WithDescription</c>, the <c>ActivityExtensions</c> of
/// OpenTelemetry, <c>Baggage.SetBaggage</c>/<c>Create</c>/<c>Current</c>): a span opened there has a free name and events that this processor cannot remove, exactly like one opened with
/// <c>StartActivity</c>. The approved way to emit a span or to enrich the current one is <see cref="JornadaSpans"/> (constant name, allow-listed tags, errors
/// by stable code and without text). A call that suppresses the ban, or an event added by a third-party instrumentation or by the runtime, would reach the
/// exporters: the stock instrumentations are configured with <c>RecordException = false</c> and the tests read the spans they produce.
/// </para>
/// <para>
/// A KNOWN CASE OF THAT RESIDUE, found by the privacy review of round 2: the RUNTIME's own HttpClient activity (source <c>System.Net.Http</c>,
/// .NET 9 and later) adds an <c>exception</c> event with the type, the message and the stack of the exception to the client span of a call that
/// failed, whatever <c>RecordException</c> says. For the stock handler that is a network failure (<c>Connection refused (host:port)</c>): host and port,
/// which the span carries anyway, and nothing of the path, query or headers (tested). An exception raised by a component of the handler chain BELOW
/// the diagnostics handler (a <c>ConnectCallback</c>, a <c>PlaintextStreamFilter</c>) travels with its message (tested as a declared residue).
/// </para>
/// </remarks>
internal sealed class TelemetryTagFilterProcessor : BaseProcessor<Activity>
{
    private const string HttpRouteTag = "http.route";
    private const string HttpMethodTag = "http.request.method";
    private const string LegacyHttpMethodTag = "http.method";

    // The Azure Monitor sampler writes this tag on every span when it starts it (observed in the tests: 100 when everything is kept) and its exporter
    // divides the counts of Application Insights by it. It is the one microsoft.* tag that is data of the SDK and not an override of a field: kept,
    // when it is a number between 0 and 100, on the spans of every source (without it a sampled system would under-count its requests).
    private const string SampleRateTag = "microsoft.sample_rate";

    // Names (exact) that the stock instrumentations emit on server and client spans, which are protocol data and never the data of a person:
    // where the call went (server.address and port: for an outgoing call the host that was called, for a request the host the client asked for),
    // how it went (method, status code, error type, protocol, scheme) and the route TEMPLATE. url.full and http.url are listed because the processor
    // reduces them to their origin. The legacy (pre-stable) spellings are included in case a host opts in to the old conventions
    // (OTEL_SEMCONV_STABILITY_OPT_IN). The names of Jornada (JornadaTelemetry.AllowedTagNames) are allowed too, with the shape check of their values.
    private static readonly FrozenSet<string> AllowedForeignTagNames = new[]
    {
        "server.address",
        "server.port",
        "url.scheme",
        "url.full",
        "http.request.method",
        "http.response.status_code",
        "http.route",
        "http.request.resend_count",
        "network.protocol.name",
        "network.protocol.version",
        "network.transport",
        "error.type",
        "otel.status_code",
        "http.method",
        "http.status_code",
        "http.scheme",
        "http.flavor",
        "http.url",
        "http.request_content_length",
        "http.response_content_length",
        "net.host.name",
        "net.host.port",
        "net.peer.name",
        "net.protocol.name",
        "net.protocol.version",
    }.ToFrozenSet(StringComparer.Ordinal);

    // Prefix families of the stock instrumentations whose names are all protocol or framework data: aspnetcore.* (the routing, rate limiting and
    // diagnostics attributes of ASP.NET Core). There is NO microsoft.* or _MS.* family: the Azure Monitor exporter reads microsoft.* tags to
    // override fields of its own telemetry (microsoft.client.ip becomes the client IP), and _MS.* are added by its own processor after this one.
    private static readonly string[] AllowedForeignTagPrefixes = ["aspnetcore."];

    // SECOND NET (the allow-list above is the control): tags that identify a person or carry text of the caller, which a widening of the allow-list (a
    // prefix, a name added by mistake) must never let through. Caller address and port (IP is personal data), user agent, query string, end-user
    // identity, the concrete request path, and the names that the Azure Monitor exporter reads to override its client IP, user and URL. The legacy
    // (pre-stable) names are included in case a host opts in to the old conventions (OTEL_SEMCONV_STABILITY_OPT_IN).
    private static readonly FrozenSet<string> BlockedTagNames = new[]
    {
        "client.address",
        "client.port",
        "network.peer.address",
        "network.peer.port",
        "user_agent.original",
        "url.query",
        "enduser.id",
        "url.path",
        "http.target",
        "http.client_ip",
        "http.user_agent",
        "net.peer.ip",
        "net.sock.peer.addr",
        "net.sock.peer.port",
        "otel.status_description",
        "http.request.method_original",
        "microsoft.client.ip",
        "microsoft.user.account_id",
        "microsoft.session.id",
        "microsoft.request.url",
        "microsoft.dependency.data",
    }.ToFrozenSet(StringComparer.Ordinal);

    // Tags that hold a whole URL: only its origin survives.
    private static readonly FrozenSet<string> UrlTagNames = new[] { "url.full", "http.url" }.ToFrozenSet(StringComparer.Ordinal);

    private readonly Func<string, bool>? _alsoAllowed;

    /// <summary>Creates the processor with the allow-list of the platform.</summary>
    public TelemetryTagFilterProcessor()
        : this(alsoAllowed: null)
    {
    }

    /// <summary>
    /// Creates the processor with a wider allow-list. Only the tests use it, to show that the block-list holds even when the allow-list is widened
    /// by mistake (a prefix that covers a blocked name, a name added to the list): the production list never goes through here.
    /// </summary>
    /// <param name="alsoAllowed">Names that are allowed in addition to the platform allow-list, or <c>null</c>.</param>
    internal TelemetryTagFilterProcessor(Func<string, bool>? alsoAllowed) => _alsoAllowed = alsoAllowed;

    /// <summary>The names of the block-list, for the tests that prove each of them is covered.</summary>
    internal static IReadOnlyCollection<string> BlockedNames => BlockedTagNames;

    /// <summary>The exact names of the allow-list of foreign spans, for the tests that prove each of them is covered.</summary>
    internal static IReadOnlyCollection<string> AllowedForeignNames => AllowedForeignTagNames;

    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);

        // The description of the status is free text and the usual carrier of an exception message (SetStatus(Error, ex.Message)).
        // The status code stays: only what explains it is dropped. Done for every span, whatever its source.
        ClearStatusDescription(data);

        // The tracestate header is sent by the client and arrives as the trace state of the server span; OTLP exports it as trace_state.
        ClearTraceState(data);

        // Baggage is not exported by the OTLP or the Azure Monitor exporters, but it is text that the Activity keeps and that any exporter could read.
        ClearBaggage(data);

        if (string.Equals(data.Source.Name, JornadaTelemetry.ActivitySourceName, StringComparison.Ordinal))
        {
            RemoveTags(data, static (name, value) => !IsAllowedJornadaTag(name, value));
            RestoreOperationName(data);
            return;
        }

        RemoveTags(data, (name, value) => !IsAllowedForeignTag(name, value));
        ReduceUrlsToTheirOrigin(data);
        NameServerSpanAfterItsRoute(data);
    }

    private static bool IsAllowedJornadaTag(string name, object? value) =>
        JornadaTelemetry.AllowedTagNames.Contains(name)
            ? JornadaTelemetry.IsValidTagValue(name, value)
            : IsSampleRate(name, value);

    private static bool IsSampleRate(string name, object? value) =>
        string.Equals(name, SampleRateTag, StringComparison.Ordinal)
        && value switch
        {
            float rate => rate is > 0 and <= 100,
            double rate => rate is > 0 and <= 100,
            int rate => rate is > 0 and <= 100,
            long rate => rate is > 0 and <= 100,
            _ => false,
        };

    private bool IsAllowedForeignTag(string name, object? value)
    {
        if (BlockedTagNames.Contains(name))
        {
            return false;
        }

        if (JornadaTelemetry.AllowedTagNames.Contains(name) || string.Equals(name, SampleRateTag, StringComparison.Ordinal))
        {
            return IsAllowedJornadaTag(name, value);
        }

        return AllowedForeignTagNames.Contains(name)
            || AllowedForeignTagPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))
            || _alsoAllowed?.Invoke(name) == true;
    }

    private static void RemoveTags(Activity activity, Func<string, object?, bool> remove)
    {
        List<string>? toRemove = null;
        foreach (var tag in activity.TagObjects)
        {
            if (remove(tag.Key, tag.Value))
            {
                (toRemove ??= []).Add(tag.Key);
            }
        }

        if (toRemove is null)
        {
            return;
        }

        foreach (var key in toRemove)
        {
#pragma warning disable RS0030 // The processor is the approved remover of tags: a null value removes the tag from the activity.
            activity.SetTag(key, null);
#pragma warning restore RS0030
        }
    }

    private static void ClearStatusDescription(Activity activity)
    {
        if (activity.StatusDescription is null)
        {
            return;
        }

#pragma warning disable RS0030 // The processor is the other approved caller of SetStatus: it keeps the code and passes no description.
        activity.SetStatus(activity.Status, null);
#pragma warning restore RS0030
    }

    private static void ClearTraceState(Activity activity)
    {
        // An empty (not null) value on the span itself: the getter of a null one falls back to the trace state of the parent.
#pragma warning disable RS0030 // The processor is the only writer of TraceStateString: it drops what the caller sent and keeps nothing.
        if (!string.IsNullOrEmpty(activity.TraceStateString))
        {
            activity.TraceStateString = string.Empty;
        }
#pragma warning restore RS0030
    }

    private static void ClearBaggage(Activity activity)
    {
        // Only the baggage of the span itself: the getter walks the parents too, and the parent is not ours to touch (and neither real exporter reads baggage).
        // Nothing allocates on the path of a span without baggage.
        if (!activity.Baggage.Any())
        {
            return;
        }

        foreach (var key in activity.Baggage.Select(static item => item.Key).Distinct(StringComparer.Ordinal).ToList())
        {
#pragma warning disable RS0030 // The processor is the approved remover of baggage: a null value removes the item from the activity.
            activity.SetBaggage(key, null);
#pragma warning restore RS0030
        }
    }

    private static void RestoreOperationName(Activity activity)
    {
#pragma warning disable RS0030 // The processor is the approved writer of DisplayName: it only ever sets the operation name or a method + route template.
        if (!string.Equals(activity.DisplayName, activity.OperationName, StringComparison.Ordinal))
        {
            activity.DisplayName = activity.OperationName;
        }
#pragma warning restore RS0030
    }

    private static void ReduceUrlsToTheirOrigin(Activity activity)
    {
        foreach (var name in UrlTagNames)
        {
            if (activity.GetTagItem(name) is not string url)
            {
                continue;
            }

            // Uri.Host never includes user-info, and the port is added only when it is not the default of the scheme. A string
            // that is not a URL with a host (on Unix a bare "/path" even parses as a file URI) is not exported at all.
#pragma warning disable RS0030 // The processor is the approved rewriter of tags: it only ever writes the origin of a URL (or removes the tag).
            activity.SetTag(
                name,
                Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Host.Length > 0
                    ? uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}" : $"{uri.Scheme}://{uri.Host}:{uri.Port}"
                    : null);
#pragma warning restore RS0030
        }
    }

    private static void NameServerSpanAfterItsRoute(Activity activity)
    {
        if (activity.Kind != ActivityKind.Server)
        {
            return;
        }

        var method = activity.GetTagItem(HttpMethodTag) as string ?? activity.GetTagItem(LegacyHttpMethodTag) as string;
        if (method is null)
        {
            return;
        }

        // Low-cardinality name by convention ("GET /employees/{id}"): never the concrete path, which some instrumentation
        // versions use as the name of a request that matched no route.
#pragma warning disable RS0030 // The processor is the approved writer of DisplayName (see RestoreOperationName).
        activity.DisplayName = activity.GetTagItem(HttpRouteTag) is string { Length: > 0 } route ? $"{method} {route}" : method;
#pragma warning restore RS0030
    }
}
