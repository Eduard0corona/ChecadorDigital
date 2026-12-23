using System.Collections.Frozen;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Jornada.SharedKernel.Telemetry;

/// <summary>
/// The single source of the platform telemetry vocabulary (05 §16, PRV-002): the <c>Jornada</c> meter and activity source, the
/// tag names they may carry and the closed list that the host pipeline enforces. Everything that emits metrics or spans
/// (the dispatcher decorators in <c>Jornada.Application</c>, the modules) and everything that filters them
/// (<c>Jornada.ServiceDefaults</c>) takes names from here, so the emitter and the filter cannot drift apart.
/// </summary>
/// <remarks>
/// Adding a tag name is a privacy review item: update <see cref="AllowedTagNames"/> and the fixed whitelist of the
/// <c>PRV_002_TelemetryEventSchemaHasNoPersonalData</c> test in the same change. The OpenTelemetry pipeline configured by
/// <c>AddServiceDefaults</c> drops, from the <c>Jornada</c> meter and source, any tag that is not in the list (and, from the spans of every other source,
/// any tag that is neither in this list nor one of the protocol names of the stock instrumentations; and from every other metric instrument, any tag whose
/// NAME the stock instrumentations do not emit, see <c>MetricTagPolicy</c> in <c>Jornada.ServiceDefaults</c>). It lives in
/// SharedKernel (and not in a host project) because modules may not reference hosts (05 §3.4 rule 1) and there must be exactly
/// one <see cref="System.Diagnostics.Metrics.Meter"/> named <c>Jornada</c> in the process.
/// <para>
/// SUPUESTO (what the list does NOT guarantee): it restricts tag NAMES, not tag VALUES. On <b>metrics</b> the pipeline cannot look at
/// a value at all (a view keeps or drops a key; there is no processor for metrics), so <c>status</c>, <c>channel</c>, <c>method</c>,
/// <c>risk.code</c>, <c>notification.event</c>, <c>command.type</c>, <c>query.type</c> and even <c>outcome</c> accept any string, and <c>tenant.id</c> accepts any
/// UUID (it is a valid dimension, 05 §16, so a worker id placed there is indistinguishable from a tenant id). Keeping personal data
/// out of the VALUES of a tag is the emitter's job, enforced by code review and by the architecture rule that bans creating
/// meters outside SharedKernel (a second <c>new Meter("Jornada")</c> would not even pass through this class). On <b>spans</b> the pipeline
/// does check the closed-value tags with <see cref="IsValidTagValue"/> (<c>outcome</c> must be one of <see cref="Outcomes"/>,
/// <c>tenant.id</c> a UUID, <c>error.code</c> and <c>notification.event</c> stable codes) and drops the tag otherwise; the free-text ones (<c>channel</c>,
/// <c>method</c>, <c>status</c>, <c>risk.code</c>, <c>command.type</c>, <c>query.type</c>) are not checked. The approved way to emit spans is
/// <see cref="JornadaSpans"/>, which only accepts constant names and these tags (see its remarks for what the pipeline cannot remove).
/// </para>
/// <para>
/// WHAT THE STOCK METRICS ADD TO THAT LIMIT (round 4, V3-PRIV 1): the instruments of ASP.NET Core and HttpClient (<c>http.server.request.duration</c>,
/// <c>http.client.request.duration</c>) take extra tags from the application, through <c>IHttpMetricsTagsFeature.Tags</c> and
/// <c>HttpMetricsEnrichmentContext.AddCallback(...AddCustomTag)</c>. The view drops every name that those instruments do not emit on their own, but a tag that
/// REPEATS an allowed name (<c>http.route</c>) keeps whatever text it carries, because a view cannot look at a value. The control is that both APIs are banned
/// (<c>BannedSymbols.txt</c>, RS0030): business dimensions go on the <c>Jornada</c> meter, with the names above and values that are never data of a person. A
/// meter that nobody registered with <c>AddMeter</c> reaches no exporter, and creating a <see cref="System.Diagnostics.Metrics.Meter"/> outside this assembly is an
/// architecture rule; neither is a control for the values of a tag on <see cref="Meter"/> itself.
/// </para>
/// </remarks>
public static class JornadaTelemetry
{
    /// <summary>Name of the platform meter (stable). Hosts subscribe to it with <c>AddMeter</c>.</summary>
    public const string MeterName = "Jornada";

    /// <summary>Name of the platform activity source (stable). Hosts subscribe to it with <c>AddSource</c>.</summary>
    public const string ActivitySourceName = "Jornada";

    private const string Version = "1.0.0";

    private static readonly FrozenSet<string> ClosedOutcomes = new[]
    {
        Outcomes.Success,
        Outcomes.Failure,
        Outcomes.Canceled,
        Outcomes.Error,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Names of the tags that platform metrics and spans may carry.</summary>
    public static class Tags
    {
        /// <summary>Tenant identifier: an opaque UUID, not personal data, and a valid dimension (05 §16).</summary>
        public const string TenantId = "tenant.id";

        /// <summary>Full name of the command type being handled (never its content).</summary>
        public const string CommandType = "command.type";

        /// <summary>Full name of the query type being handled (never its content).</summary>
        public const string QueryType = "query.type";

        /// <summary>
        /// Result of an operation: <c>success</c>, <c>failure</c> (a failed result), <c>canceled</c> or <c>error</c> (an
        /// exception). See <see cref="Outcomes"/>.
        /// </summary>
        public const string Outcome = "outcome";

        /// <summary>Stable error code of a failed operation (never the error message).</summary>
        public const string ErrorCode = "error.code";

        /// <summary>
        /// Capture channel of a punch (for example <c>mobile</c>, <c>kiosk</c>, <c>web</c>), or channel of a notification (<c>email</c>; BLK-F1-021 part 21f).
        /// </summary>
        public const string Channel = "channel";

        /// <summary>Verification method of a punch (for example <c>gps</c>, <c>qr</c>).</summary>
        public const string Method = "method";

        /// <summary>Processing status of an item (enumeration value).</summary>
        public const string Status = "status";

        /// <summary>Stable code of a risk signal.</summary>
        public const string RiskCode = "risk.code";

        /// <summary>
        /// Event of the catalog of notifications a delivery belongs to (09 §7.2: <c>CorrectionProposed</c>, <c>MissingPunchDetected</c>; BLK-F1-021 part
        /// 21f): a stable code of the catalog, never what the notification says nor whom it is for.
        /// </summary>
        public const string NotificationEvent = "notification.event";
    }

    /// <summary>Values of the <see cref="Tags.Outcome"/> tag.</summary>
    public static class Outcomes
    {
        /// <summary>The operation returned a successful result.</summary>
        public const string Success = "success";

        /// <summary>The operation returned a failed result (an expected, business failure).</summary>
        public const string Failure = "failure";

        /// <summary>The operation was cancelled by its caller.</summary>
        public const string Canceled = "canceled";

        /// <summary>The operation threw an unexpected exception.</summary>
        public const string Error = "error";
    }

    /// <summary>
    /// The one meter of the platform (<c>punch.received</c>, <c>command.handled</c>, ...). Tags must be low-cardinality and
    /// never carry personal data: only types, channels and outcomes.
    /// </summary>
    public static Meter Meter { get; } = new(MeterName, Version);

    /// <summary>The one activity source of the platform; it carries the platform spans.</summary>
    public static ActivitySource ActivitySource { get; } = new(ActivitySourceName, Version);

    /// <summary>
    /// Whether <paramref name="value"/> has the shape that the closed-value tags promise: <see cref="Tags.Outcome"/> is one of
    /// <see cref="Outcomes"/>, <see cref="Tags.TenantId"/> is a UUID, <see cref="Tags.ErrorCode"/> and <see cref="Tags.NotificationEvent"/> are stable codes
    /// (PascalCase made of ASCII letters and digits, as <see cref="Error"/> requires). Free-text tags are always valid here: this is a shape check,
    /// not a privacy guarantee (a worker UUID in <c>tenant.id</c> passes it, and a CURP is a perfectly valid stable code), see the
    /// remarks of the class.
    /// </summary>
    /// <param name="tagName">The tag name.</param>
    /// <param name="value">The value the emitter wants to attach.</param>
    /// <returns><c>true</c> if the value may be attached.</returns>
    public static bool IsValidTagValue(string tagName, object? value)
    {
        ArgumentNullException.ThrowIfNull(tagName);

        if (value is null)
        {
            return false;
        }

        var text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return tagName switch
        {
            Tags.Outcome => ClosedOutcomes.Contains(text),
            Tags.TenantId => Guid.TryParseExact(text, "D", out _),
            Tags.ErrorCode => Error.IsStableCode(text),
            Tags.NotificationEvent => Error.IsStableCode(text),
            _ => true,
        };
    }

    /// <summary>The closed list of tag names allowed on <see cref="Meter"/> instruments and <see cref="ActivitySource"/> spans.</summary>
    public static FrozenSet<string> AllowedTagNames { get; } = new[]
    {
        Tags.TenantId,
        Tags.CommandType,
        Tags.QueryType,
        Tags.Outcome,
        Tags.ErrorCode,
        Tags.Channel,
        Tags.Method,
        Tags.Status,
        Tags.RiskCode,
        Tags.NotificationEvent,
    }.ToFrozenSet(StringComparer.Ordinal);
}
