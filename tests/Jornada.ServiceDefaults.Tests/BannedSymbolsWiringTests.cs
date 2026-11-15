using System.Diagnostics;
using System.Reflection;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// SEC-047 / PRV-002 (round 2, V-PRIV 1 and 6): the things a processor cannot remove from a span (events, links, the name given at start) and the
/// outputs that skip the log pipeline (Console, Debug, Trace) are prevented at compile time by <c>BannedSymbols.txt</c> and
/// <c>BannedSymbols.Production.txt</c> (RS0030 is an error). The real proof is that a file calling them breaks the build (verified by hand against
/// every entry when the rule was added); these tests keep the wiring from being removed or weakened. Round 3 (V2-PRIV 2) adds the writers of tags, baggage and
/// trace state, and a test that enumerates the public surface of <see cref="Activity"/> and <see cref="ActivitySource"/> by reflection, so that a
/// member that a newer .NET adds cannot slip in unclassified.
/// </summary>
public sealed class BannedSymbolsWiringTests
{
    private static readonly string Root = FindRepositoryRoot();

    public static TheoryData<string> SpanSymbols =>
    [
        "M:System.Diagnostics.Activity.AddEvent(",
        "M:System.Diagnostics.Activity.AddException(",
        "M:System.Diagnostics.Activity.AddLink(",
        "M:System.Diagnostics.Activity.SetStatus(",
        "M:System.Diagnostics.Activity.SetTag(System.String,System.Object)",
        "M:System.Diagnostics.Activity.AddTag(System.String,System.String)",
        "M:System.Diagnostics.Activity.AddTag(System.String,System.Object)",
        "M:System.Diagnostics.Activity.AddBaggage(System.String,System.String)",
        "M:System.Diagnostics.Activity.SetBaggage(System.String,System.String)",
        "P:System.Diagnostics.Activity.TraceStateString;",
        "P:System.Diagnostics.Activity.DisplayName;",
        "M:System.Diagnostics.Activity.#ctor(System.String)",
        "M:System.Diagnostics.ActivitySource.StartActivity(System.String,System.Diagnostics.ActivityKind)",
        "M:System.Diagnostics.ActivitySource.StartActivity(System.Diagnostics.ActivityKind,",
        "M:System.Diagnostics.ActivitySource.CreateActivity(System.String,System.Diagnostics.ActivityKind)",
    ];

    public static TheoryData<string> ProductionSymbols =>
    [
        "T:System.Console;",
        "T:System.Diagnostics.Trace;",
        "M:System.Diagnostics.Debug.Write(System.String)",
        "M:System.Diagnostics.Debug.WriteLine(System.String)",
        "M:System.Diagnostics.Debug.WriteLine(System.String,System.Object[])",
        "M:System.Diagnostics.Debug.WriteIf(System.Boolean,System.String)",
        "M:System.Diagnostics.Debug.WriteLineIf(System.Boolean,System.String)",
        "M:System.Diagnostics.Debug.Print(System.String)",
    ];

    [Theory]
    [MemberData(nameof(SpanSymbols))]
    [Trait("TST", "TST-076")]
    public void PRV_002_TheCallsThatCreateWhatNoProcessorCanRemoveFromASpanAreBanned(string symbol)
    {
        Entries("BannedSymbols.txt").ShouldContain(entry => entry.StartsWith(symbol, StringComparison.Ordinal), $"BannedSymbols.txt must ban {symbol}");
    }

    [Theory]
    [MemberData(nameof(ProductionSymbols))]
    [Trait("TST", "TST-076")]
    public void SEC_047_TheOutputsThatSkipTheLogPipelineAreBannedInSource(string symbol)
    {
        Entries("BannedSymbols.Production.txt").ShouldContain(entry => entry.StartsWith(symbol, StringComparison.Ordinal), $"BannedSymbols.Production.txt must ban {symbol}");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void SEC_047_TheBansOfSpansAndOutputsAreWiredIntoTheBuildTheSecondOnlyForSourceProjects()
    {
        var props = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));

        props.ShouldContain("BannedSymbols.txt", customMessage: "the general file reaches every project");
        var production = props.Split("<ItemGroup").Single(group => group.Contains("BannedSymbols.Production.txt", StringComparison.Ordinal));
        production.ShouldContain("Condition=", customMessage: "the Console/Debug/Trace ban applies to src/ only");
        production.ShouldContain("MSBuildThisFileDirectory)src", customMessage: "... and the condition is the src/ folder");
        production.ShouldContain("AdditionalFiles", customMessage: "BannedApiAnalyzers reads its symbols from additional files");
    }


    // What an Activity lets a caller WRITE that an exporter reads (tags, baggage, events, links, status, name, trace state), by method name: every one is banned.
    private static readonly string[] ActivityMethodsThatCarryData =
        ["AddBaggage", "SetBaggage", "AddEvent", "AddException", "AddLink", "AddTag", "SetTag", "SetStatus"];

    private static readonly string[] ActivityPropertiesThatCarryData = ["DisplayName", "TraceStateString"];

    // The public instance methods and the writable properties that carry NO text to an exporter, and why. A member of neither list fails the test below.
    private static readonly string[] ActivityMethodsThatCarryNothing =
    [
        "Dispose", "Start", "Stop", // life cycle
        "SetStartTime", "SetEndTime", // timestamps
        "SetIdFormat", "SetParentId", // the ids: parsed as hex ids by the exporters (a free string is not exported as text in the W3C format)
        "SetCustomProperty", "GetCustomProperty", // in-process only, no exporter reads them
        "GetTagItem", "GetBaggageItem", "EnumerateTagObjects", "EnumerateEvents", "EnumerateLinks", // readers
        "ToString", "Equals", "GetHashCode", "GetType", "Finalize", "MemberwiseClone", // object
    ];

    private static readonly string[] ActivityWritablePropertiesThatCarryNothing =
    [
        "Current", // read-only handle once the writers above are banned (the trace id of the request is read from it): see the remarks of JornadaSpans
        "IsAllDataRequested", "ActivityTraceFlags", "TraceFlags", // sampling flags
        "DefaultIdFormat", "ForceDefaultIdFormat", "TraceIdGenerator", // process-wide id format and generator (ids are hex)
    ];

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_EveryWriterOfActivityThatPutsDataOnASpanIsBannedAndNoNewMemberOfANewerRuntimeIsUnclassified()
    {
        var banned = Entries("BannedSymbols.txt");

        // 1. Every writer that carries data is banned, overload by overload (the count of entries is at least the count of public overloads).
        foreach (var name in ActivityMethodsThatCarryData)
        {
            var overloads = typeof(Activity).GetMethods(BindingFlags.Public | BindingFlags.Instance).Count(method => method.Name == name);
            overloads.ShouldBeGreaterThan(0, $"Activity.{name} no longer exists: update this list");
            banned.Count(entry => entry.StartsWith($"M:System.Diagnostics.Activity.{name}(", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(overloads, $"every overload of Activity.{name} must be banned");
        }

        foreach (var name in ActivityPropertiesThatCarryData)
        {
            banned.ShouldContain(entry => entry.StartsWith($"P:System.Diagnostics.Activity.{name};", StringComparison.Ordinal), $"Activity.{name} must be banned");
        }

        // 2. The creation of spans: every public overload of StartActivity and CreateActivity, and the public constructors of Activity.
        foreach (var name in new[] { "StartActivity", "CreateActivity" })
        {
            var overloads = typeof(ActivitySource).GetMethods(BindingFlags.Public | BindingFlags.Instance).Count(method => method.Name == name);
            banned.Count(entry => entry.StartsWith($"M:System.Diagnostics.ActivitySource.{name}(", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(overloads, $"every overload of ActivitySource.{name} must be banned");
        }

        // 3. Nothing the runtime offers today is unclassified, and nothing it adds tomorrow can be: a new method or writable property fails here until a reviewer
        //    puts it in a list above with its reason (or bans it). Fix the lists, not the assertion.
        var methods = typeof(Activity).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method => method.Name)
            .Distinct(StringComparer.Ordinal);
        methods.Except(ActivityMethodsThatCarryData).Except(ActivityMethodsThatCarryNothing).ShouldBeEmpty("public method of Activity that nobody classified (does it put text on what an exporter reads?)");

        var writable = typeof(Activity).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(property => property.SetMethod is { IsPublic: true })
            .Select(property => property.Name)
            .Distinct(StringComparer.Ordinal);
        writable.Except(ActivityPropertiesThatCarryData).Except(ActivityWritablePropertiesThatCarryNothing).ShouldBeEmpty("writable property of Activity that nobody classified");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_ActivityCurrentIsNotBannedOnPurposeAndTheWritersThatMakeItDangerousAre()
    {
        // Documented decision (BannedSymbols.txt and the remarks of JornadaSpans): the property is a read-only handle (the Api reads the trace id of the
        // request from it) and, with every writer banned, it cannot put anything on a span. If it is ever banned, JornadaSpans.Current is the replacement.
        Entries("BannedSymbols.txt").ShouldNotContain(entry => entry.StartsWith("P:System.Diagnostics.Activity.Current", StringComparison.Ordinal));
        ActivityWritablePropertiesThatCarryNothing.ShouldContain("Current");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_EveryBanOfTheSpanChannelPointsToTheApprovedHelper()
    {
        // The message is what a developer reads when the build breaks: it must say what to do instead.
        var banned = Entries("BannedSymbols.txt").Where(entry => entry.Contains("System.Diagnostics.Activity", StringComparison.Ordinal)).ToList();

        banned.ShouldNotBeEmpty();
        banned.ShouldAllBe(entry => entry.Contains("JornadaSpans", StringComparison.Ordinal), "every ban of the span channel names JornadaSpans");
    }

    private static List<string> Entries(string file) =>
    [
        .. File.ReadAllLines(Path.Combine(Root, file))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal)),
    ];

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Jornada.slnx was not found above " + AppContext.BaseDirectory);
    }
}
