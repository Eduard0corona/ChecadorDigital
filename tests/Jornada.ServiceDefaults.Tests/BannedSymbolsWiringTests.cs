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
/// member that a newer .NET adds cannot slip in unclassified. Round 4 adds the other doors to the same data: the two ways of the framework to add a tag to a stock
/// metric (V3-PRIV 1), the trace API of OpenTelemetry (V3-PRIV 4: <c>Tracer</c>, <c>TelemetrySpan</c>, <c>Status</c>, the extensions on <see cref="Activity"/>, <c>Baggage</c>) and
/// the log enrichers of Microsoft.Extensions.Telemetry, each with the same reflection test that fails on a member nobody classified.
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

    public static TheoryData<string> MetricSymbols =>
    [
        "P:Microsoft.AspNetCore.Http.Features.IHttpMetricsTagsFeature.Tags;",
        "M:System.Net.Http.Metrics.HttpMetricsEnrichmentContext.AddCustomTag(System.String,System.Object)",
        "M:System.Net.Http.Metrics.HttpMetricsEnrichmentContext.AddCallback(System.Net.Http.HttpRequestMessage,System.Action{System.Net.Http.Metrics.HttpMetricsEnrichmentContext})",
    ];

    public static TheoryData<string> OpenTelemetrySymbols =>
    [
        "M:OpenTelemetry.Trace.Tracer.StartSpan(",
        "M:OpenTelemetry.Trace.Tracer.StartActiveSpan(",
        "M:OpenTelemetry.Trace.Tracer.StartRootSpan(",
        "M:OpenTelemetry.Trace.TelemetrySpan.SetAttribute(System.String,System.String)",
        "M:OpenTelemetry.Trace.TelemetrySpan.AddEvent(System.String)",
        "M:OpenTelemetry.Trace.TelemetrySpan.AddLink(",
        "M:OpenTelemetry.Trace.TelemetrySpan.RecordException(System.Exception)",
        "M:OpenTelemetry.Trace.TelemetrySpan.SetStatus(OpenTelemetry.Trace.Status)",
        "M:OpenTelemetry.Trace.TelemetrySpan.UpdateName(System.String)",
        "M:OpenTelemetry.Trace.Status.WithDescription(System.String)",
        "M:OpenTelemetry.Trace.ActivityExtensions.SetStatus(",
        "M:OpenTelemetry.Trace.ActivityExtensions.RecordException(",
        "M:OpenTelemetry.Baggage.SetBaggage(System.String,System.String)",
        "M:OpenTelemetry.Baggage.Create(",
        "P:OpenTelemetry.Baggage.Current;",
    ];

    public static TheoryData<string> EnricherSymbols =>
    [
        "T:Microsoft.Extensions.Diagnostics.Enrichment.ILogEnricher;",
        "T:Microsoft.Extensions.Diagnostics.Enrichment.IStaticLogEnricher;",
        "M:Microsoft.Extensions.Diagnostics.Enrichment.IEnrichmentTagCollector.Add(System.String,System.Object)",
        "M:Microsoft.Extensions.DependencyInjection.EnrichmentServiceCollectionExtensions.AddLogEnricher``1(",
        "M:Microsoft.Extensions.DependencyInjection.EnrichmentServiceCollectionExtensions.AddLogEnricher(",
        "M:Microsoft.Extensions.DependencyInjection.EnrichmentServiceCollectionExtensions.AddStaticLogEnricher``1(",
        "M:Microsoft.Extensions.DependencyInjection.EnrichmentServiceCollectionExtensions.AddStaticLogEnricher(",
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
    [MemberData(nameof(MetricSymbols))]
    [Trait("TST", "TST-076")]
    public void PRV_002_TheCallsThatAddATagToAStockMetricAreBanned(string symbol)
    {
        Entries("BannedSymbols.txt").ShouldContain(entry => entry.StartsWith(symbol, StringComparison.Ordinal), $"BannedSymbols.txt must ban {symbol}");
        Entries("BannedSymbols.txt").Where(entry => entry.StartsWith(symbol, StringComparison.Ordinal)).ShouldAllBe(entry => entry.Contains("JornadaTelemetry", StringComparison.Ordinal), "the message points to the meter of the platform");
    }

    [Theory]
    [MemberData(nameof(OpenTelemetrySymbols))]
    [Trait("TST", "TST-076")]
    public void PRV_002_TheTraceApiOfOpenTelemetryCannotOpenASpanOrWriteOnOne(string symbol)
    {
        Entries("BannedSymbols.txt").ShouldContain(entry => entry.StartsWith(symbol, StringComparison.Ordinal), $"BannedSymbols.txt must ban {symbol}");
    }

    [Theory]
    [MemberData(nameof(EnricherSymbols))]
    [Trait("TST", "TST-076")]
    public void PRV_002_TheLogEnrichersThatAddTagsToEveryLogRecordAreBanned(string symbol)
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


    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_TheAnalyzerThatDemandsAConstantNameIsAnErrorInTheBuildOfEveryProject()
    {
        // V3-PRIV 5 of round 4: [ConstantExpected] on JornadaSpans.Start and WithTag only protects the name of a span or a tag if CA1857 breaks the build of the caller. The repository gets that
        // from AnalysisMode=Recommended (the rule is a warning there) and TreatWarningsAsErrors; neither may be dropped, and no .editorconfig line may lower the rule.
        var props = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));
        props.ShouldContain("<AnalysisMode>Recommended</AnalysisMode>");
        props.ShouldContain("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>");
        props.ShouldNotContain("CA1857", customMessage: "the rule is not switched off in the props of the build");

        var editorconfig = File.ReadAllLines(Path.Combine(Root, ".editorconfig"));
        editorconfig.Where(line => line.Contains("CA1857", StringComparison.Ordinal) && !line.TrimStart().StartsWith('#'))
            .ShouldAllBe(line => line.Contains("= error", StringComparison.Ordinal) || line.Contains("= warning", StringComparison.Ordinal), "a line of .editorconfig lowers CA1857");
        editorconfig.ShouldNotContain(line => line.Contains("dotnet_analyzer_diagnostic.category-Performance", StringComparison.Ordinal) && (line.Contains("= none", StringComparison.Ordinal) || line.Contains("= silent", StringComparison.Ordinal) || line.Contains("= suggestion", StringComparison.Ordinal)), "the whole Performance category of the analyzers (CA1857 is one) is lowered");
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

    // The public API that a host or a module could use to put a tag on a stock metric, by member name, and what it does: a member of neither list fails the test below.
    private static readonly string[] MetricApiMembersThatWriteATag = ["Tags", "AddCustomTag", "AddCallback"];

    private static readonly string[] MetricApiMembersThatWriteNothing =
    [
        "MetricsDisabled", // turns the metrics of ONE request off: it adds nothing, it removes
        "Request", "Response", "Exception", // what the enrichment callback reads
    ];

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_EveryMemberThatAddsATagToAStockMetricIsBannedAndNoNewMemberIsUnclassified()
    {
        var banned = Entries("BannedSymbols.txt");
        var types = new[] { typeof(Microsoft.AspNetCore.Http.Features.IHttpMetricsTagsFeature), typeof(System.Net.Http.Metrics.HttpMetricsEnrichmentContext) };
        foreach (var type in types)
        {
            var members = type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(member => member is MethodInfo { IsSpecialName: false } or PropertyInfo)
                .Select(member => member.Name)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            members.ShouldNotBeEmpty();
            members.Except(MetricApiMembersThatWriteATag).Except(MetricApiMembersThatWriteNothing).Where(name => name is not ("ToString" or "Equals" or "GetHashCode" or "GetType"))
                .ShouldBeEmpty($"public member of {type.Name} that nobody classified (does it add a tag to a stock metric?)");
            foreach (var name in members.Intersect(MetricApiMembersThatWriteATag))
            {
                banned.ShouldContain(
                    entry => entry.Contains($"{type.FullName}.{name}", StringComparison.Ordinal),
                    $"{type.FullName}.{name} adds a tag to a stock metric and must be banned");
            }
        }
    }

    // The writers of the trace API of OpenTelemetry (OpenTelemetry.Api), by type and method name: every overload of each is banned. Methods that write nothing are classified too.
    private static readonly (Type Type, string[] Writers, string[] Harmless)[] OpenTelemetryTraceApi =
    [
        (typeof(OpenTelemetry.Trace.Tracer), ["StartSpan", "StartActiveSpan", "StartRootSpan"], ["WithSpan"]),
        (typeof(OpenTelemetry.Trace.TelemetrySpan), ["SetAttribute", "AddEvent", "AddLink", "RecordException", "SetStatus", "UpdateName"], ["End", "Dispose"]),
        (typeof(OpenTelemetry.Trace.Status), ["WithDescription"], []),
        (typeof(OpenTelemetry.Trace.ActivityExtensions), ["SetStatus", "RecordException"], ["GetStatus"]),
        (typeof(OpenTelemetry.Baggage), ["SetBaggage", "Create"], ["RemoveBaggage", "ClearBaggage", "GetBaggage", "GetEnumerator", "Equals", "GetHashCode"]),
    ];

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_EveryWriterOfTheTraceApiOfOpenTelemetryIsBannedOverloadByOverloadAndNoNewMemberIsUnclassified()
    {
        var banned = Entries("BannedSymbols.txt");
        var objectMembers = new[] { "ToString", "Equals", "GetHashCode", "GetType", "Finalize", "MemberwiseClone" };
        foreach (var (type, writers, harmless) in OpenTelemetryTraceApi)
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(method => !method.IsSpecialName).ToList();
            foreach (var writer in writers)
            {
                var overloads = methods.Count(method => method.Name == writer);
                overloads.ShouldBeGreaterThan(0, $"{type.Name}.{writer} no longer exists: update this list");
                banned.Count(entry => entry.StartsWith($"M:{type.FullName}.{writer}(", StringComparison.Ordinal))
                    .ShouldBeGreaterThanOrEqualTo(overloads, $"every overload of {type.Name}.{writer} must be banned");
            }

            methods.Select(method => method.Name).Distinct(StringComparer.Ordinal).Except(writers).Except(harmless).Except(objectMembers)
                .ShouldBeEmpty($"public method of {type.Name} that nobody classified (does it open a span or put text on one?)");
        }

        banned.ShouldContain(entry => entry.StartsWith("P:OpenTelemetry.Baggage.Current;", StringComparison.Ordinal), "the property that assigns the baggage of the context");
        banned.Where(entry => entry.Contains("OpenTelemetry.", StringComparison.Ordinal) && !entry.StartsWith("//", StringComparison.Ordinal))
            .ShouldAllBe(entry => entry.Contains("JornadaSpans", StringComparison.Ordinal) || entry.Contains("OpenTelemetry.Baggage", StringComparison.Ordinal) || entry.Contains("PRV-002", StringComparison.Ordinal), "the messages say what to do instead");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_TheEnrichersThatAddTagsToEveryLogRecordAreBannedAndTheOnesOfThePackageThatAddNoTextAreNot()
    {
        // ILogEnricher and IStaticLogEnricher are in Microsoft.Extensions.Telemetry.Abstractions, which every module sees (SharedKernel references it for the logging generator). An enricher registered with
        // one line of DI adds tags with any text to EVERY log record of the process, after the classification and redaction of parameters (reproduced in the review of round 4).
        var banned = Entries("BannedSymbols.txt");
        banned.ShouldContain(entry => entry.StartsWith("T:Microsoft.Extensions.Diagnostics.Enrichment.ILogEnricher;", StringComparison.Ordinal));
        banned.ShouldContain(entry => entry.StartsWith("T:Microsoft.Extensions.Diagnostics.Enrichment.IStaticLogEnricher;", StringComparison.Ordinal));

        var collector = typeof(Microsoft.Extensions.Diagnostics.Enrichment.IEnrichmentTagCollector).GetMethods().Where(method => method.Name == "Add").ToList();
        collector.ShouldNotBeEmpty();
        banned.Count(entry => entry.StartsWith("M:Microsoft.Extensions.Diagnostics.Enrichment.IEnrichmentTagCollector.Add(", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(collector.Count);

        var registration = typeof(Microsoft.Extensions.DependencyInjection.EnrichmentServiceCollectionExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static).Select(method => method.Name).Distinct().Order(StringComparer.Ordinal);
        registration.ToList().ShouldBe(["AddLogEnricher", "AddStaticLogEnricher"], "a new way to register an enricher in the abstractions package must be classified and banned");
        foreach (var name in new[] { "AddLogEnricher", "AddStaticLogEnricher" })
        {
            var overloads = typeof(Microsoft.Extensions.DependencyInjection.EnrichmentServiceCollectionExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static).Count(method => method.Name == name);
            banned.Count(entry => entry.StartsWith($"M:Microsoft.Extensions.DependencyInjection.EnrichmentServiceCollectionExtensions.{name}", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(overloads);
        }

        // The enrichers of the package add the name of the service, the environment and the process: not banned.
        banned.Select(entry => entry.Split(';')[0]).ShouldNotContain(symbol => symbol.Contains("AddServiceLogEnricher", StringComparison.Ordinal) || symbol.Contains("AddApplicationLogEnricher", StringComparison.Ordinal) || symbol.Contains("AddProcessLogEnricher", StringComparison.Ordinal));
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
