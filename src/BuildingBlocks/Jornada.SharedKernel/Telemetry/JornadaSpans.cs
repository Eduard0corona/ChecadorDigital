using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Jornada.SharedKernel.Telemetry;

/// <summary>
/// The approved way for a module to emit a span or to enrich the one that is current (PRV-002, SEC-047): it starts a span on
/// <see cref="JornadaTelemetry.ActivitySource"/> with a name that must be a compile-time constant, attaches only the allow-listed tags
/// (to its own span and to the server span of the request, <see cref="Current"/>) and marks a failure with a stable code and NO text.
/// Everything else that an <see cref="Activity"/> can carry is banned in <c>BannedSymbols.txt</c> (RS0030, an error):
/// <c>Activity.AddException</c>, <c>Activity.AddEvent</c>, <c>Activity.AddLink</c>, <c>Activity.SetStatus</c> (it takes a description),
/// <c>Activity.DisplayName</c>, <c>Activity.SetTag</c>, <c>Activity.AddTag</c>, <c>Activity.AddBaggage</c>, <c>Activity.SetBaggage</c>,
/// <c>Activity.TraceStateString</c>, <c>ActivitySource.StartActivity</c>/<c>CreateActivity</c> and <c>new Activity(...)</c>. The trace API of OpenTelemetry
/// (<c>OpenTelemetry.Api</c>, which only the hosts can reach) is the same door under other names and is banned as well: <c>Tracer.StartSpan</c>,
/// <c>StartActiveSpan</c>, <c>StartRootSpan</c>, <c>TelemetrySpan.SetAttribute</c>, <c>AddEvent</c>, <c>AddLink</c>, <c>RecordException</c>, <c>SetStatus</c>,
/// <c>UpdateName</c>, <c>Status.WithDescription</c>, the <c>ActivityExtensions</c> of OpenTelemetry and the writers of <c>Baggage</c>.
/// </summary>
/// <remarks>
/// <para>
/// Why a ban and not only a filter: the span pipeline (<c>TelemetryTagFilterProcessor</c> in <c>Jornada.ServiceDefaults</c>) can remove
/// tags, reset the status description and the display name of a span of the <c>Jornada</c> source, but an <see cref="ActivityEvent"/>
/// (and so the <c>exception</c> event that <c>AddException</c> creates, with the message and the stack of the exception) cannot be
/// removed once it is on the <see cref="Activity"/>: the type offers no way to do it, and every exporter (OTLP, Azure Monitor) reads
/// the list when the span ends. The only reliable control is not to create events, which is what the ban and this helper do.
/// </para>
/// <para>
/// Why the name must be a constant (round 4, V3-PRIV 5): the name of a span (<see cref="Start"/>) and the name of a tag (<see cref="WithTag"/>) are the one thing that
/// the pipeline cannot filter or check, so the only control is that they are never built at run time. <see cref="ConstantExpectedAttribute"/> makes the
/// analyzer CA1857 an error (the repository compiles with warnings as errors) when a caller passes anything but a constant. Two tests keep that control from being
/// removed: one reads the attribute by reflection from every string parameter of the public API of this namespace
/// (<c>PRV_002_EveryStringParameterOfTheTelemetryApiIsConstantExpectedOrReviewed</c>) and one compiles a caller with a name built from data and a caller with a
/// constant name and asserts that CA1857 breaks exactly the first one (<c>PRV_002_ANameBuiltAtRunTimeBreaksTheBuildOfTheCaller</c>).
/// </para>
/// <para>
/// What this does NOT cover: a call that suppresses RS0030 (<c>#pragma warning disable RS0030</c> is the visible mark that a reviewer
/// must question), code that reaches the <see cref="Activity"/> through reflection, and an event or a status description that a
/// THIRD-PARTY instrumentation adds to its own spans (the status description is reset by the pipeline for every span; the events of
/// other sources are not touched, the stock instrumentations are configured with <c>RecordException = false</c>). Two cases of that
/// last kind, both declared: the RUNTIME's own HttpClient activity adds an <c>exception</c> event (type, message and stack) to the client
/// span of a call that failed, and an event written by the runtime or a library to the server span (<c>Activity.AddEvent</c> from code that
/// is not ours) cannot be removed by any processor. The values of the free-text tags (<c>channel</c>, <c>method</c>, <c>status</c>,
/// <c>risk.code</c>, <c>command.type</c>, <c>query.type</c>) are the emitter's responsibility: the allow-list restricts names, not text.
/// </para>
/// <para>
/// Enriching the server span: <c>Activity.Current</c> inside a handler is the span of the ASP.NET Core server, not a span of this source.
/// <c>JornadaSpans.Current.WithTag(JornadaTelemetry.Tags.TenantId, id)</c> is the way; <c>Activity.Current?.SetTag("employee.email", ...)</c>
/// does not compile (RS0030) and, if a ban were suppressed, the pipeline drops every tag of a span of ANY source that is not on its allow-list
/// (<c>TelemetryTagFilterProcessor</c>). <c>Activity.Current</c> itself is not banned: it is a read-only handle once its mutators are banned
/// (the trace id of the request is read from it).
/// </para>
/// </remarks>
public static class JornadaSpans
{
    /// <summary>Stable error code of <see cref="MarkException"/> when the type name of the exception is not a stable code (for example a generic type).</summary>
    public const string UnexpectedErrorCode = "UnexpectedError";

    /// <summary>
    /// Starts a span on the platform activity source. The name must be a constant (CA1857 makes the build fail otherwise): the name of
    /// a span is exported as it is, so it can never be built from data (<c>"punch " + employee.Email</c>).
    /// </summary>
    /// <param name="name">Low-cardinality operation name, for example <c>punch.record</c>.</param>
    /// <param name="kind">Kind of the span.</param>
    /// <returns>The span, or <c>null</c> when nobody listens (so callers use <c>?.</c>).</returns>
    public static Activity? Start([ConstantExpected] string name, ActivityKind kind = ActivityKind.Internal)
    {
        ArgumentNullException.ThrowIfNull(name);

#pragma warning disable RS0030 // The one approved caller of StartActivity: the name is constant (see above), so it cannot hold data.
        return JornadaTelemetry.ActivitySource.StartActivity(name, kind);
#pragma warning restore RS0030
    }

    /// <summary>
    /// The span that is current: inside a request handler, the server span of ASP.NET Core. The legitimate use is to enrich it with an
    /// allow-listed tag, <c>JornadaSpans.Current.WithTag(JornadaTelemetry.Tags.TenantId, id)</c>: <c>Activity.SetTag</c> and
    /// <c>Activity.AddTag</c> are banned (RS0030) because they accept any name and value, and the pipeline drops the tags of a span of any
    /// source that are not on its allow-list anyway.
    /// </summary>
    /// <value>The current <see cref="Activity"/>, or <c>null</c> when there is none (so callers use <c>?.</c> or this class's extensions).</value>
    public static Activity? Current => Activity.Current;

    /// <summary>
    /// Attaches an allow-listed tag (<see cref="JornadaTelemetry.Tags"/>) to a span: one started with <see cref="Start"/> or the current one
    /// (<see cref="Current"/>, the server span of the request). A name that is not on the list, or a value that does not have the shape
    /// the tag promises (<see cref="JornadaTelemetry.IsValidTagValue"/>), is ignored: the pipeline would drop it anyway.
    /// </summary>
    /// <param name="activity">The span (<c>null</c> when nobody listens).</param>
    /// <param name="tagName">One of the constants of <see cref="JornadaTelemetry.Tags"/>.</param>
    /// <param name="value">Value: low-cardinality, never data of a person.</param>
    /// <returns>The same span, to chain calls.</returns>
    public static Activity? WithTag(this Activity? activity, [ConstantExpected] string tagName, string? value)
    {
        ArgumentNullException.ThrowIfNull(tagName);

        if (activity is not null && JornadaTelemetry.AllowedTagNames.Contains(tagName) && JornadaTelemetry.IsValidTagValue(tagName, value))
        {
#pragma warning disable RS0030 // The one approved caller of SetTag: the name comes from the closed list and the value has the shape the tag promises.
            activity.SetTag(tagName, value);
#pragma warning restore RS0030
        }

        return activity;
    }

    /// <summary>
    /// Marks the span as failed because of an expected business failure (a failed <see cref="Result"/>): outcome <c>failure</c>, the stable
    /// code of the error and status Error with NO description. The message of the error is never attached.
    /// </summary>
    /// <param name="activity">The span (<c>null</c> when nobody listens).</param>
    /// <param name="error">The failure.</param>
    /// <returns>The same span, to chain calls.</returns>
    public static Activity? MarkFailure(this Activity? activity, Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return Mark(activity, JornadaTelemetry.Outcomes.Failure, error.Code);
    }

    /// <summary>
    /// Marks the span as failed because of an unexpected exception: outcome <c>error</c>, status Error with NO description, and as error code
    /// the NAME of the exception type (a type name is code, not data) or <see cref="UnexpectedErrorCode"/>. The message, the data and the
    /// call stack of the exception are never attached; the exception itself goes to the logs, where the pipeline redacts it.
    /// </summary>
    /// <param name="activity">The span (<c>null</c> when nobody listens).</param>
    /// <param name="exception">The exception; only its type name is read.</param>
    /// <returns>The same span, to chain calls.</returns>
    public static Activity? MarkException(this Activity? activity, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var typeName = exception.GetType().Name;
        return Mark(activity, JornadaTelemetry.Outcomes.Error, Error.IsStableCode(typeName) ? typeName : UnexpectedErrorCode);
    }

    private static Activity? Mark(Activity? activity, string outcome, string errorCode)
    {
        if (activity is null)
        {
            return null;
        }

        activity.WithTag(JornadaTelemetry.Tags.Outcome, outcome);
        activity.WithTag(JornadaTelemetry.Tags.ErrorCode, errorCode);

#pragma warning disable RS0030 // The one approved caller of SetStatus: it never passes a description, so the status cannot hold text.
        activity.SetStatus(ActivityStatusCode.Error);
#pragma warning restore RS0030

        return activity;
    }
}
