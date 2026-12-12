using System.Diagnostics;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The only place of the tests that calls the mutators of <see cref="Activity"/> that <c>BannedSymbols.txt</c> bans (SetTag, AddTag, AddBaggage,
/// SetBaggage, TraceStateString; RS0030, an error in every project, tests included). The tests need them to PLANT what a careless module, a
/// suppressed ban or an instrumentation of a newer version would put on a span, and then show that the pipeline drops it; no other file of the tests
/// suppresses the ban, so a reviewer finds every use here.
/// </summary>
internal static class RawSpanTags
{
    /// <summary>Plants a tag with any name and value, as <c>Activity.Current?.SetTag(...)</c> does inside a handler.</summary>
    public static Activity RawSetTag(this Activity activity, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Planting a tag that no module may write is the input of these tests (see the summary of the class).
        return activity.SetTag(name, value);
#pragma warning restore RS0030
    }

    /// <summary>Plants a tag with <c>Activity.AddTag</c> (string value overload).</summary>
    public static Activity RawAddTag(this Activity activity, string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Planting a tag that no module may write is the input of these tests (see the summary of the class).
        return activity.AddTag(name, value);
#pragma warning restore RS0030
    }

    /// <summary>Plants a tag with <c>Activity.AddTag</c> (object value overload).</summary>
    public static Activity RawAddTag(this Activity activity, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Planting a tag that no module may write is the input of these tests (see the summary of the class).
        return activity.AddTag(name, value);
#pragma warning restore RS0030
    }

    /// <summary>Plants baggage (it is propagated to the called services in the <c>baggage</c> header).</summary>
    public static Activity RawAddBaggage(this Activity activity, string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Planting baggage that no module may write is the input of these tests (see the summary of the class).
        return activity.AddBaggage(name, value);
#pragma warning restore RS0030
    }

    /// <summary>Plants baggage with <c>Activity.SetBaggage</c>.</summary>
    public static Activity RawSetBaggage(this Activity activity, string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Planting baggage that no module may write is the input of these tests (see the summary of the class).
        return activity.SetBaggage(name, value);
#pragma warning restore RS0030
    }

    /// <summary>Writes the trace state of a span, as the <c>tracestate</c> header of a client does.</summary>
    public static void RawSetTraceState(this Activity activity, string? value)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Planting a trace state that no module may write is the input of these tests (see the summary of the class).
        activity.TraceStateString = value;
#pragma warning restore RS0030
    }

    /// <summary>Reads the trace state of a span, which the OTLP exporter writes as <c>trace_state</c>.</summary>
    public static string? RawTraceState(this Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Reading the trace state is what the tests assert on (the property is banned as a whole).
        return activity.TraceStateString;
#pragma warning restore RS0030
    }
}
