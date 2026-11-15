using System.Diagnostics.Metrics;
using System.Globalization;
using Jornada.SharedKernel.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// PRV-002 / SEC-047 / TST-076, review finding V3-PRIV 1 (round 4): the metrics of ASP.NET Core and HttpClient take tags from the application
/// (<c>IHttpMetricsTagsFeature.Tags</c>, <c>HttpMetricsEnrichmentContext.AddCallback(...AddCustomTag)</c>) with any name and value, and the view of the pipeline only covered the
/// <c>Jornada</c> meter. These tests run a real host wired like a deployed one, with the real OTLP and Azure Monitor exporters pointed at loopback endpoints, and
/// look for the planted personal data in EVERY sink; the controls show that the data does reach the wires when the view is not there.
/// </summary>
public sealed class StockMetricTagTests
{
    private static readonly string[] PlantedNames = ["employee.email", "employee.id", "employee.curp", "worker.email", "worker.curp"];

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ACustomTagOnTheStockHttpMetricsNeverReachesAnyExporterAndTheControlShowsItDoes()
    {
        var marker = Marker.New();
        var secrets = marker.Forbidden;

        var result = await SinkProbe.RunAsync(
            new ProbeOptions { AzureMonitor = true, Configure = MetricTraffic.AddServices, Map = app => MetricTraffic.Map(app, enrich: true) },
            app => MetricTraffic.EnrichmentAsync(app, marker, enrich: true));

        // Control 1: both instruments were measured and left the pipeline with the names that diagnose a request and a call, so the absence below is the
        // view's doing and not a pipeline that exported nothing.
        var server = Named(result, "http.server.request.duration");
        var client = Named(result, "http.client.request.duration");
        TagNames(server).ShouldContain("http.route");
        TagNames(server).ShouldContain("http.request.method");
        TagNames(server).ShouldContain("http.response.status_code");
        TagValues(server, "http.route").ShouldContain("/m/{id}");
        TagNames(client).ShouldContain("http.request.method");
        TagNames(client).ShouldContain("server.address");
        TagNames(client).ShouldContain("server.port");
        TagNames(client).ShouldContain("http.response.status_code");
        result.Sinks[SinkNames.Otlp].ShouldContain("http.server.request.duration", customMessage: "control: the server metric reached the OTLP wire");
        result.Sinks[SinkNames.Otlp].ShouldContain("http.client.request.duration", customMessage: "control: the client metric reached the OTLP wire");
        result.Sinks[SinkNames.Otlp].ShouldContain("http.route", customMessage: "control: the route name reached the OTLP wire");
        result.Sinks[SinkNames.Otlp].ShouldContain("/m/{id}", customMessage: "control: the route template reached the OTLP wire");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("http.server.request.duration", customMessage: "control: the metric reached the Azure Monitor wire");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("/m/{id}", customMessage: "control: the route template reached the Azure Monitor wire");

        // The tags that the endpoint and the call added are on no exported metric, in no name and no value, nor on any wire.
        TagNames(result.Metrics).Intersect(PlantedNames).ShouldBeEmpty("an exported metric kept a tag that the application added");

        result.ShouldNotContainAny([.. secrets, .. PlantedNames], "the tags that an endpoint and a call added to the stock metrics");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ControlTheSameTagsReachTheExportedMetricsAndBothWiresWhenNoViewFiltersThem()
    {
        // The control that makes the test above mean something: the stock instrumentations and the REAL exporters, with no view.
        var marker = Marker.New();
        var result = await SinkProbe.RunAsync(
            new ProbeOptions
            {
                ServiceDefaults = false,
                AzureMonitor = true,
                Configure = builder =>
                {
                    StockTelemetry.Add(builder);
                    MetricTraffic.AddServices(builder);
                },
                Map = app => MetricTraffic.Map(app, enrich: true),
            },
            app => MetricTraffic.EnrichmentAsync(app, marker, enrich: true));

        var otlp = result.Sinks[SinkNames.Otlp];
        var azure = result.Sinks[SinkNames.AzureMonitor];
        foreach (var name in new[] { "employee.email", "employee.id", "worker.email" })
        {
            otlp.ShouldContain(name, customMessage: $"OTLP carries the tag {name} that the application added to the stock metrics");
        }

        otlp.ShouldContain(Marker.Email, Case.Insensitive, "OTLP carries the e-mail that the endpoint and the call added");
        otlp.ShouldContain(marker.WorkerId.ToString("D"), Case.Insensitive, "OTLP carries the worker id that the endpoint added");
        azure.ShouldContain(Marker.Email, Case.Insensitive, "Azure Monitor carries the e-mail that the endpoint and the call added to the metrics");
        azure.ShouldContain("worker.email", customMessage: "Azure Monitor carries the tag name of the outgoing call");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ResidueTheValueOfAnAllowedNameOnAStockMetricIsNotFiltered()
    {
        // Characterization, on purpose: it pins what a view cannot do. It keeps or drops a KEY; a tag that repeats an allowed name keeps its text. What keeps
        // the text out is the ban of IHttpMetricsTagsFeature.Tags and AddCustomTag (RS0030, see BannedSymbolsWiringTests), which this test suppresses to show what a
        // suppression costs. If it ever fails because the value stopped reaching the exporters, the residue is gone: update the remarks of MetricTagPolicy.
        var marker = Marker.New();
        var result = await SinkProbe.RunAsync(
            new ProbeOptions
            {
                AzureMonitor = true,
                Configure = MetricTraffic.AddServices,
                Map = app => app.MapGet("/r/{id}", (string id, Microsoft.AspNetCore.Http.HttpContext context) =>
                {
                    context.RawAddServerTag("http.route", Marker.Curp);
                    return id.Length;
                }),
            },
            async app =>
            {
                using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
                using var response = await client.GetAsync(new Uri($"/r/{marker.WorkerId}", UriKind.Relative), TestContext.Current.CancellationToken);
                response.EnsureSuccessStatusCode();
            });

        var server = Named(result, "http.server.request.duration");
        TagValues(server, "http.route").ShouldContain(Marker.Curp, "RESIDUE: the value of an allowed name that the application writes reaches the exporters");
        TagValues(server, "http.route").ShouldContain("/r/{id}", "control: the real route template is there too");
        result.Sinks[SinkNames.Otlp].ShouldContain(Marker.Curp, Case.Insensitive, "RESIDUE: and the OTLP wire");
        result.Sinks[SinkNames.ExportedMetrics].ShouldNotContain(marker.WorkerId.ToString("D"), Case.Insensitive, "the concrete path never reaches a metric");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_TheTagNamesThatStockInstrumentsEmitAreTheListedOnesAndNothingElseIsExported()
    {
        // The evidence behind MetricTagPolicy.Allowed: the traffic makes every stock instrumentation of the pipeline emit, and the names that the instruments write RAW
        // (before the view) are compared with the list. A name that a newer version of an instrumentation adds fails the first assertion: a diagnostic is lost before
        // data leaks, and the name is added to the list (with its reason) after reading what it holds.
        var marker = Marker.New();
        using var recorder = new MeterTagRecorder();

        var result = await SinkProbe.RunAsync(
            new ProbeOptions { AzureMonitor = true, Configure = MetricTraffic.AddServices, Map = app => MetricTraffic.Map(app, enrich: false) },
            async app =>
            {
                await MetricTraffic.RunAsync(app, marker, enrich: false);
                await Task.Delay(500, TestContext.Current.CancellationToken); // Kestrel records the duration of a connection when it sees it closed
                recorder.RecordObservableInstruments();
            });

        var allowed = MetricTagPolicy.AllowedTagNames.ToHashSet(StringComparer.Ordinal);
        var dropped = MetricTagPolicy.Dropped.Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);

        // The instruments that the pipeline exports (by meter and name) and what they emitted raw.
        var exported = result.Metrics.Select(metric => $"{metric.MeterName}|{metric.Name}").ToHashSet(StringComparer.Ordinal);
        var raw = recorder.TagsByInstrument.Where(pair => exported.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        raw.Keys.ShouldContain("Microsoft.AspNetCore.Hosting|http.server.request.duration", "control: the server instrument was measured");
        raw.Keys.ShouldContain("System.Net.Http|http.client.request.duration", "control: the client instrument was measured");
        raw.Keys.ShouldContain("Microsoft.AspNetCore.Server.Kestrel|kestrel.connection.duration", "control: Kestrel was measured");
        raw.Keys.ShouldContain("System.Runtime|dotnet.gc.collections", "control: the runtime was measured");

        var emitted = raw.Values.SelectMany(names => names).ToHashSet(StringComparer.Ordinal);
        emitted.Except(allowed).Except(dropped).ShouldBeEmpty("a stock instrument emits a tag name that MetricTagPolicy neither allows nor drops on purpose: read what it holds and list it with its reason");
        allowed.Except(emitted).ShouldBeEmpty("MetricTagPolicy.Allowed names something that the traffic never made a stock instrument emit: the entry has no evidence");

        // What leaves the pipeline: only the listed names, and the diagnostic ones are there.
        var exportedNames = TagNames(result.Metrics).ToHashSet(StringComparer.Ordinal);
        exportedNames.Except(allowed).ShouldBeEmpty("an exported metric keeps a tag name that is not on the list");
        dropped.Intersect(exportedNames).ShouldBeEmpty("a name that the policy drops on purpose was exported");
        foreach (var name in new[] { "http.route", "http.request.method", "http.response.status_code", "error.type", "server.address", "server.port", "url.scheme" })
        {
            exportedNames.ShouldContain(name, "the view blinded the operator: a diagnostic name stopped going out");
        }

        // The values that stock instruments write under those names are protocol data: the planted personal data is in no sink and a method that is not a known one is '_OTHER'.
        TagValues(Named(result, "http.server.request.duration"), "http.request.method").ShouldContain("_OTHER");
        result.Sinks[SinkNames.ExportedMetrics].ShouldNotContain(Marker.Curp, Case.Insensitive, "a method with the text of a CURP became _OTHER");
        result.ShouldNotContainAny(marker.Forbidden, "the stock metrics under hostile traffic");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_AMeterNobodyRegisteredNeverReachesAnExporterAndOneRegisteredOnlyKeepsTheListedNames()
    {
        // The evidence for the remarks of MetricTagPolicy: only the meters that the pipeline subscribes to (AddMeter) reach an exporter. A module that created a meter of its
        // own (the architecture rule TelemetryOwnership forbids it) would be heard by nobody; one that a host registers goes through the same view as the stock ones.
        const string unregistered = "Jornada.Tests.NobodyListens";
        const string registered = "Jornada.Tests.AHostRegistered";
        var emitted = 0;

        var result = await SinkProbe.RunAsync(
            new ProbeOptions { AzureMonitor = true, Configure = builder => builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(registered)) },
            _ =>
            {
                using var listener = new MeterListener();
                listener.InstrumentPublished = (instrument, meterListener) =>
                {
                    if (instrument.Meter.Name == unregistered)
                    {
                        meterListener.EnableMeasurementEvents(instrument);
                    }
                };
                listener.SetMeasurementEventCallback<long>((_, _, _, _) => emitted++);
                listener.Start();

                using var nobody = new Meter(unregistered);
                var never = nobody.CreateCounter<long>("tests.never.exported");
                never.Add(1, new KeyValuePair<string, object?>("employee.email", Marker.Email), new KeyValuePair<string, object?>("http.route", Marker.Curp));

                using var host = new Meter(registered);
                var counter = host.CreateCounter<long>("tests.exported.punches");
                counter.Add(1, new KeyValuePair<string, object?>("employee.email", Marker.Email), new KeyValuePair<string, object?>("http.route", "/registered"));
                return Task.CompletedTask;
            });

        // Control: the unregistered meter did measure (a listener heard it), so its absence below is not an empty test.
        emitted.ShouldBe(1);
        result.Metrics.ShouldNotContain(metric => metric.Name == "tests.never.exported" || metric.MeterName == unregistered);
        result.Sinks[SinkNames.Otlp].ShouldNotContain("tests.never.exported");
        result.Sinks[SinkNames.AzureMonitor].ShouldNotContain("tests.never.exported");
        result.Sinks[SinkNames.ExportedMetrics].ShouldNotContain("tests.never.exported");

        // The registered one reaches the exporters through the view of the stock meters: only the listed name stays.
        var exported = Named(result, "tests.exported.punches");
        TagNames(exported).ShouldBe(["http.route"], "the e-mail name is not on the list");
        TagValues(exported, "http.route").ShouldBe(["/registered"]);
        result.Sinks[SinkNames.Otlp].ShouldContain("tests.exported.punches", customMessage: "control: the registered meter reached the OTLP wire");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("tests.exported.punches", customMessage: "control: the registered meter reached the Azure Monitor wire");
        result.ShouldNotContainAny([Marker.Email, "round2.marker", "employee.email", Marker.Curp], "the meters of the test");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_TheListOfStockMetricTagNamesIsWellFormedAndNeverHoldsNamesOfTheCallerOrOfTheSpanBlockList()
    {
        var names = MetricTagPolicy.Allowed.Select(entry => entry.Name).ToList();
        var dropped = MetricTagPolicy.Dropped.Select(entry => entry.Name).ToList();

        names.Distinct(StringComparer.Ordinal).Count().ShouldBe(names.Count, "no name twice");
        names.Intersect(dropped).ShouldBeEmpty("a name is either allowed or dropped");
        MetricTagPolicy.Allowed.ShouldAllBe(entry => entry.Reason.Length > 40, "each entry says what the tag holds and why it is not data of a person");
        MetricTagPolicy.Dropped.ShouldAllBe(entry => entry.Reason.Length > 40);
        names.ShouldAllBe(name => System.Text.RegularExpressions.Regex.IsMatch(name, @"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)), "dotted lower-case names, as the instrumentations write them");

        // The names that identify the caller are blocked on spans and must never be allowed on metrics, and the free-text names of the platform belong to its own meter.
        names.Intersect(TelemetryTagFilterProcessor.BlockedNames).ShouldBeEmpty("a name that the span filter blocks (the address of the caller, the user agent, the query...)");
        names.Intersect(JornadaTelemetry.AllowedTagNames).ShouldBeEmpty("the names of the platform meter are not stock names");
        names.ShouldNotContain(name => name.Contains("email", StringComparison.Ordinal) || name.Contains("user", StringComparison.Ordinal) || name.Contains("client", StringComparison.Ordinal) || name.Contains("employee", StringComparison.Ordinal));
        names.Count.ShouldBeLessThanOrEqualTo(40, "the list is the names of a few instrumentations, not an open list");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_EveryInstrumentGetsAViewThatKeepsItsOwnListOfNamesAndNeverTheDefaultStream()
    {
        using var jornada = new Meter(JornadaTelemetry.MeterName);
        using var stock = new Meter("Microsoft.AspNetCore.Hosting");
        using var other = new Meter("Some.Other.Library");
        using var lookalike = new Meter("jornada"); // the pipeline listens ignoring case, the view compares exactly: the stricter list applies

        var jornadaKeys = MetricTagPolicy.ViewFor(jornada.CreateCounter<long>("punch.received")).TagKeys;
        jornadaKeys.ShouldNotBeNull();
        jornadaKeys.OrderBy(name => name, StringComparer.Ordinal).ShouldBe(JornadaTelemetry.AllowedTagNames.OrderBy(name => name, StringComparer.Ordinal));

        foreach (var meter in new[] { stock, other, lookalike })
        {
            var keys = MetricTagPolicy.ViewFor(meter.CreateCounter<long>("anything")).TagKeys;
            keys.ShouldNotBeNull($"{meter.Name}: a view without TagKeys keeps every tag");
            keys.OrderBy(name => name, StringComparer.Ordinal).ShouldBe(MetricTagPolicy.AllowedTagNames.OrderBy(name => name, StringComparer.Ordinal));
        }

        MetricTagPolicy.AllowedTagNames.ShouldNotContain("tenant.id", "the stock list does not carry the names of the platform");
    }

    /// <summary>Every snapshot of the instrument: the in-memory exporter keeps one per export (the flush, the periodic read and the shutdown).</summary>
    private static List<MetricSnapshot> Named(ProbeResult result, string name)
    {
        var snapshots = result.Metrics.Where(metric => metric.Name == name).ToList();
        snapshots.ShouldNotBeEmpty($"the pipeline exported no {name}");
        return snapshots;
    }

    private static List<string> TagNames(IEnumerable<MetricSnapshot> metrics) =>
        [.. metrics.SelectMany(metric => metric.MetricPoints).SelectMany(point => TagsOf(point)).Select(tag => tag.Key).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static List<string> TagValues(IEnumerable<MetricSnapshot> metrics, string name) =>
        [.. metrics.SelectMany(metric => metric.MetricPoints).SelectMany(point => TagsOf(point)).Where(tag => tag.Key == name).Select(tag => Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static List<KeyValuePair<string, object?>> TagsOf(MetricPoint point)
    {
        var tags = new List<KeyValuePair<string, object?>>();
        foreach (var tag in point.Tags)
        {
            tags.Add(tag);
        }

        return tags;
    }
}
