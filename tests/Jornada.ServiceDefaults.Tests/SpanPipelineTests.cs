using System.Diagnostics;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Jornada.SharedKernel.Telemetry;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// PRV-002 / SEC-047, review finding V-PRIV 1 (round 2): the span filter used to cover only the tags of a span. The spans of the <c>Jornada</c>
/// source (the API meant for the modules) also carry a status description, a display name, events (including the <c>exception</c> event that
/// <c>Activity.AddException</c> creates) and links. These tests drive spans through the real pipeline and read the wire of the REAL OTLP and
/// Azure Monitor exporters. What a processor can remove is removed (and tested); what it cannot (events, links, the operation name given at
/// start) is made impossible by the ban in BannedSymbols.txt and by <see cref="JornadaSpans"/>, and the residue is pinned by a test that says so.
/// Round 3 (V2-PRIV 2) added the spans of OTHER sources: <c>Activity.Current</c> inside a handler is the span of the ASP.NET Core server, and a tag written
/// on it with any name (<c>Activity.Current?.SetTag("employee.email", email)</c>) used to reach OTLP and Azure Monitor; so did the <c>tracestate</c> that the
/// client sends.
/// </summary>
public sealed class SpanPipelineTests
{
    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_StatusDescriptionDisplayNameAndFreeValuesOfAPlatformSpanNeverReachTheWire()
    {
        var marker = Marker.New();
        var result = await SinkProbe.RunAsync(new ProbeOptions { AzureMonitor = true }, _ =>
        {
            using (var span = JornadaSpans.Start("punch.record"))
            {
                span.ShouldNotBeNull();
#pragma warning disable RS0030 // The test needs the banned calls: a careless module (or a suppressed ban) makes exactly these.
                span.SetStatus(ActivityStatusCode.Error, $"No se pudo registrar a {Marker.Email}, CURP {Marker.Curp}, id {marker.WorkerId} en {Marker.Coordinates}");
                span.DisplayName = $"operation for {Marker.Email}";
#pragma warning restore RS0030
                span.RawSetTag("employee.email", Marker.Email);
                span.RawSetTag("employee.curp", Marker.Curp);
                span.RawSetTag(JornadaTelemetry.Tags.Outcome, Marker.Email);
                span.RawSetTag(JornadaTelemetry.Tags.TenantId, Marker.Email);
                span.RawSetTag(JornadaTelemetry.Tags.ErrorCode, "no es un código estable");
                span.RawSetTag(JornadaTelemetry.Tags.Channel, "mobile");
            }

            return Task.CompletedTask;
        });

        // Control: the span did leave the pipeline, failed, and kept what is allowed.
        var exported = result.Spans.Single(activity => activity.OperationName == "punch.record");
        exported.Status.ShouldBe(ActivityStatusCode.Error);
        exported.StatusDescription.ShouldBeNull();
        SpanDump.NameOf(exported).ShouldBe("punch.record");
        AllowedAndForeignTags(exported).ShouldBe(["channel"], "only the allowed tag with a valid value is left (the Azure Monitor exporter adds its own _MS.* tags after the filter)");
        exported.GetTagItem("microsoft.sample_rate").ShouldNotBeNull("the sampler's rate is data of the SDK (a number), and without it Application Insights would under-count a sampled system");
        result.Sinks[SinkNames.Otlp].ShouldContain("punch.record", customMessage: "control: the span reached the OTLP wire");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("punch.record", customMessage: "control: the span reached the Azure Monitor wire");

        result.ShouldNotContainAny(marker.Forbidden);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_TheApprovedHelperMarksAFailureWithAStableCodeAndNoTextNoDescriptionAndNoEvents()
    {
        var marker = Marker.New();
        var result = await SinkProbe.RunAsync(new ProbeOptions { AzureMonitor = true }, _ =>
        {
            using (var failed = JornadaSpans.Start("punch.record"))
            {
                try
                {
                    throw new InvalidOperationException($"No se pudo registrar a {Marker.Email}, CURP {Marker.Curp}, id {marker.WorkerId} en {Marker.Coordinates}");
                }
                catch (InvalidOperationException exception)
                {
                    failed.MarkException(exception);
                }
            }

            using (var rejected = JornadaSpans.Start("punch.validate"))
            {
                rejected.MarkFailure(Error.Failure("PunchOutOfWindow", $"La checada de {Marker.Email} está fuera de ventana"));
            }

            return Task.CompletedTask;
        });

        var exception = result.Spans.Single(activity => activity.OperationName == "punch.record");
        exception.Status.ShouldBe(ActivityStatusCode.Error);
        exception.StatusDescription.ShouldBeNull();
        exception.Events.ShouldBeEmpty("the helper never creates an event, so there is nothing a processor cannot remove");
        Tags(exception).ShouldBe(
            new Dictionary<string, string?> { ["outcome"] = "error", ["error.code"] = nameof(InvalidOperationException) },
            ignoreOrder: true);

        var failure = result.Spans.Single(activity => activity.OperationName == "punch.validate");
        failure.Status.ShouldBe(ActivityStatusCode.Error);
        failure.Events.ShouldBeEmpty();
        Tags(failure).ShouldBe(
            new Dictionary<string, string?> { ["outcome"] = "failure", ["error.code"] = "PunchOutOfWindow" },
            ignoreOrder: true);

        result.Sinks[SinkNames.Otlp].ShouldContain("InvalidOperationException", customMessage: "control: the error code reached the OTLP wire");
        result.ShouldNotContainAny(marker.Forbidden);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ResidueEventsOfASpanCannotBeFilteredSoOnlyTheBanKeepsThemOutOfTheExporters()
    {
        // Characterization, on purpose: it pins what the design cannot do. An ActivityEvent has no removal API and the exporters read the events
        // when the span ends, so neither the processor nor anything else of the pipeline can filter them. What keeps them out is that nobody
        // creates them: Activity.AddEvent and Activity.AddException are banned (RS0030, see BannedSymbolsWiringTests) and JornadaSpans offers
        // no way to add one. This test suppresses the ban to show what a suppression costs. If it ever fails because the data stopped
        // reaching the wire, the residue is gone: update the remarks of TelemetryTagFilterProcessor and JornadaSpans.
        var marker = Marker.New();
        var result = await SinkProbe.RunAsync(new ProbeOptions(), _ =>
        {
            using (var span = JornadaSpans.Start("punch.record"))
            {
#pragma warning disable RS0030 // Suppressed on purpose: this is the residue the ban exists to prevent.
                span!.AddEvent(new ActivityEvent("punch.checked", tags: new ActivityTagsCollection { ["email"] = Marker.Email, ["curp"] = Marker.Curp }));
                span.AddException(new InvalidOperationException($"No se pudo registrar a {Marker.Email} en {Marker.Coordinates} ({marker.WorkerId})"));
#pragma warning restore RS0030
            }

            return Task.CompletedTask;
        });

        var exported = result.Spans.Single(activity => activity.OperationName == "punch.record");
        exported.Events.Select(item => item.Name).ShouldBe(["punch.checked", "exception"], "the processor cannot remove events");
        result.Sinks[SinkNames.Otlp].ShouldContain(Marker.Email, Case.Insensitive, "RESIDUE: an event created by a suppressed ban reaches the exporters");
        result.Sinks[SinkNames.Otlp].ShouldContain(Marker.Curp, Case.Insensitive, "RESIDUE: the tags of the event too");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_TheServerSpanOfAFailedRequestKeepsItsStatusWithoutDescriptionOrData()
    {
        // The description of the status of a span of ANY source is dropped: the span of an unhandled exception is the case that matters.
        var marker = Marker.New();
        var options = new ProbeOptions
        {
            AzureMonitor = true,
            Map = app => app.MapGet("/employees/{id}/fail", (string id) =>
            {
                throw new InvalidOperationException($"No se pudo registrar a {Marker.Email}, CURP {Marker.Curp}, id {id}");
#pragma warning disable CS0162 // The lambda must have a return type for the endpoint to compile.
                return "unreachable";
#pragma warning restore CS0162
            }),
        };

        var result = await SinkProbe.RunAsync(options, async app =>
        {
            using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
            using var response = await client.GetAsync(new Uri($"/employees/{marker.WorkerId}/fail", UriKind.Relative), TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(System.Net.HttpStatusCode.InternalServerError);
        });

        result.Spans.ShouldContain(activity => activity.Kind == ActivityKind.Server && activity.Status == ActivityStatusCode.Error, "control: the failed request produced an error span");
        result.Spans.ShouldAllBe(activity => activity.StatusDescription == null);
        result.ShouldNotContainAny(marker.Forbidden, "the failure of the request", SinkNames.Provider, SinkNames.Console);
    }

    /// <summary>Everything an author could plant on the server span from inside a handler, with every banned member and every kind of name.</summary>
    private static void PlantOnTheServerSpan(Activity? span, string id)
    {
        span.ShouldNotBeNull("control: inside a handler Activity.Current is the server span");
        span.Source.Name.ShouldBe("Microsoft.AspNetCore", "control: it is NOT a span of the Jornada source");

        span.RawSetTag("employee.email", Marker.Email);
        span.RawSetTag("employee.id", id);
        span.RawAddTag("employee.curp", Marker.Curp);
        span.RawAddTag("employee.name", (object)"Juan Perez Lopez");
        span.RawSetTag("employee.latitude", Marker.Latitude);
        span.RawSetTag("microsoft.client.ip", "203.0.113.42");
        span.RawSetTag("microsoft.user.account_id", Marker.Email);
        span.RawSetTag("microsoft.session.id", Marker.Curp);
        span.RawSetTag("microsoft.request.url", $"https://ejemplo.test/employees/{id}");
        span.RawSetTag("http.request.method_original", Marker.Curp);
        span.RawSetTag("http.request.header.x-worker-email", Marker.Email);
        span.RawAddBaggage("round2.baggage", Marker.Email);
        span.RawSetBaggage("round2.baggage.curp", Marker.Curp);

        // The legitimate way: the approved helper, with a name of the closed list.
        JornadaSpans.Current.WithTag(JornadaTelemetry.Tags.TenantId, "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b");
        JornadaSpans.Current.WithTag("employee.email", Marker.Email); // the helper refuses a name outside the list
    }

    private static void MapEnrichment(WebApplication app) =>
        app.MapGet("/employees/{id}/enrich", (string id) =>
        {
            PlantOnTheServerSpan(Activity.Current, id);
            return "ok";
        });

    private static IReadOnlyList<string> PlantedSecrets(Marker marker) => [.. marker.Forbidden, "203.0.113.42", "Juan Perez Lopez", "round2.baggage"];

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_AnEndpointThatEnrichesTheServerSpanWithAnyTagNeverGetsItToTheWire()
    {
        var marker = Marker.New();
        var result = await SinkProbe.RunAsync(
            new ProbeOptions { AzureMonitor = true, Map = MapEnrichment },
            async app =>
            {
                using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
                using var response = await client.GetAsync(new Uri($"/employees/{marker.WorkerId}/enrich", UriKind.Relative), TestContext.Current.CancellationToken);
                response.EnsureSuccessStatusCode();
            });

        // Control: the span left the pipeline with the diagnostic names of the request and with the allowed platform tag the helper wrote.
        var server = result.Spans.Single(activity => activity.Kind == ActivityKind.Server && activity.GetTagItem("http.route") as string == "/employees/{id}/enrich");
        server.GetTagItem("http.request.method").ShouldBe("GET");
        server.GetTagItem("http.response.status_code").ShouldBe(200);
        server.GetTagItem(JornadaTelemetry.Tags.TenantId).ShouldBe("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b", "the approved helper does enrich the server span");
        Tags(server).Keys.ShouldNotContain(name => name.StartsWith("employee.", StringComparison.Ordinal));
        Tags(server).Keys.ShouldNotContain(name => name.StartsWith("microsoft.", StringComparison.Ordinal));
        server.GetTagItem("http.request.method_original").ShouldBeNull();
        result.Sinks[SinkNames.Otlp].ShouldContain("/employees/{id}/enrich", customMessage: "control: the span reached the OTLP wire");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("/employees/{id}/enrich", customMessage: "control: the span reached the Azure Monitor wire");

        result.ShouldNotContainAny(PlantedSecrets(marker), "the tags planted on the server span");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ControlTheSameEnrichmentReachesBothWiresWhenNoProcessorFiltersTheSpan()
    {
        // The control that makes the test above mean something: the stock instrumentation and the REAL exporters, without the processor of the platform.
        var marker = Marker.New();
        var result = await SinkProbe.RunAsync(
            new ProbeOptions { ServiceDefaults = false, AzureMonitor = true, Configure = StockTelemetry.Add, Map = MapEnrichment },
            async app =>
            {
                using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
                using var response = await client.GetAsync(new Uri($"/employees/{marker.WorkerId}/enrich", UriKind.Relative), TestContext.Current.CancellationToken);
                response.EnsureSuccessStatusCode();
            });

        var otlp = result.Sinks[SinkNames.Otlp];
        var azure = result.Sinks[SinkNames.AzureMonitor];
        otlp.ShouldContain("employee.email", customMessage: "OTLP carries the planted tag name");
        otlp.ShouldContain(Marker.Email, Case.Insensitive, "OTLP carries the planted e-mail");
        otlp.ShouldContain(Marker.Curp, Case.Insensitive, "OTLP carries the planted CURP");
        azure.ShouldContain(Marker.Email, Case.Insensitive, "Azure Monitor carries the planted e-mail as a property or as the account of the user");
        azure.ShouldContain("203.0.113.42", Case.Insensitive, "the exporter reads microsoft.client.ip as the client IP of its telemetry");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_TheTracestateTheClientSendsNeverReachesTheWireAndTheControlShowsItDoes()
    {
        const string traceId = "0af7651916cd43dd8448eb211c80319c";
        const string request = "GET /ping HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\ntraceparent: 00-" + traceId + "-b7ad6b7169203331-01\r\ntracestate: v=round2.marker-at-ejemplo.test\r\n\r\n";

        async Task<ProbeResult> RunAsync(ProbeOptions options) =>
            await SinkProbe.RunAsync(options, async app =>
            {
                var answer = await RawHttp.SendAsync(TestApp.BaseAddress(app), request, TestContext.Current.CancellationToken);
                answer.ShouldStartWith("HTTP/1.1 200");
            });

        // Control first, with the stock instrumentation and the real exporters: the trace state of the client travels as trace_state in OTLP.
        var control = await RunAsync(new ProbeOptions { ServiceDefaults = false, Configure = StockTelemetry.Add, Map = app => app.MapGet("/ping", () => "ok") });
        control.Sinks[SinkNames.Otlp].ShouldContain("round2.marker-at-ejemplo.test", Case.Insensitive, "control: the tracestate header reached the OTLP wire");

        var result = await RunAsync(new ProbeOptions { AzureMonitor = true, Map = app => app.MapGet("/ping", () => "ok") });

        var server = result.Spans.Single(activity => activity.Kind == ActivityKind.Server && activity.GetTagItem("http.route") as string == "/ping");
        server.TraceId.ToHexString().ShouldBe(traceId, "control: the traceparent of the client was honored, so its tracestate was there to be exported");
        server.RawTraceState().ShouldBeNullOrEmpty();
        result.ShouldNotContainAny(["round2.marker", "ejemplo.test"], "the trace state of the client");
        result.Sinks[SinkNames.Otlp].ShouldContain("GET /ping", customMessage: "control: the server span reached the OTLP wire");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_TheStockNamesThatDiagnoseARequestAndACallKeepGoingOutToEveryWire()
    {
        // The allow-list of the spans of other sources must not blind the operator: these are the names that the stock instrumentations emit on the
        // spans of a request that worked, one that failed and an outgoing call that could not connect (checked against the real dump of the tags).
        var result = await SinkProbe.RunAsync(
            new ProbeOptions
            {
                AzureMonitor = true,
                Map = app =>
                {
                    app.MapGet("/ok/{id}", (string id) => id.Length);
                    app.MapGet("/fail", (Func<string>)(() => throw new InvalidOperationException("boom")));
                },
            },
            async app =>
            {
                using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
                _ = await client.GetAsync(new Uri("/ok/abc", UriKind.Relative), TestContext.Current.CancellationToken);
                _ = await client.GetAsync(new Uri("/fail", UriKind.Relative), TestContext.Current.CancellationToken);
                _ = await client.GetAsync(new Uri("/missing", UriKind.Relative), TestContext.Current.CancellationToken);
                using var dead = new HttpClient();
                await Should.ThrowAsync<HttpRequestException>(() => dead.GetAsync(new Uri("http://127.0.0.1:1/x"), TestContext.Current.CancellationToken));
            });

        // (The exporters' own collectors are hosts of this process too: only the spans of the requests above are looked at.)
        var servers = result.Spans.Where(activity => activity.Kind == ActivityKind.Server && activity.GetTagItem("http.route") is "/ok/{id}" or "/fail").ToList();
        var clients = result.Spans.Where(activity => activity.Kind == ActivityKind.Client && activity.Source.Name == "System.Net.Http" && activity.GetTagItem("server.port") is not null).ToList();
        servers.Count.ShouldBe(2, "control: the two requests that matched a route produced a server span each");
        foreach (var name in new[] { "server.address", "server.port", "http.request.method", "url.scheme", "network.protocol.version", "http.response.status_code" })
        {
            servers.ShouldAllBe(span => span.GetTagItem(name) != null, $"server spans keep {name}");
        }

        servers.Select(span => span.GetTagItem("http.route") as string).ShouldContain("/ok/{id}");
        servers.Select(span => span.GetTagItem("error.type") as string).ShouldContain("System.InvalidOperationException");
        foreach (var name in new[] { "http.request.method", "server.address", "server.port", "url.full" })
        {
            clients.ShouldAllBe(span => span.GetTagItem(name) != null, $"client spans keep {name}");
        }

        clients.Select(span => span.GetTagItem("error.type") as string).ShouldContain("connection_error");
        clients.Select(span => span.GetTagItem("error.type") as string).ShouldContain("500");

        // No span carries a name that is neither on the allow-list nor one of the SDK's own.
        var allowed = TelemetryTagFilterProcessor.AllowedForeignNames.Concat(JornadaTelemetry.AllowedTagNames).Append("microsoft.sample_rate").ToHashSet(StringComparer.Ordinal);
        var exportedNames = result.Spans.SelectMany(span => span.TagObjects).Select(tag => tag.Key)
            .Where(name => !name.StartsWith("_MS.", StringComparison.Ordinal) && !name.StartsWith("aspnetcore.", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        exportedNames.Except(allowed).ShouldBeEmpty("a tag outside the allow-list was exported");

        // ... and what the Azure Monitor exporter builds from them is on its wire.
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("GET /ok/{id}");
        result.Sinks[SinkNames.Otlp].ShouldContain("http.route");
        result.Sinks[SinkNames.Otlp].ShouldContain("error.type");
    }

    /// <summary>
    /// The tags of a span without the <c>_MS.*</c> ones that the Azure Monitor distro adds in its own processor, after ours, and without the sampling rate
    /// that its sampler writes when the span starts (a number the platform keeps on purpose: see <c>TelemetryTagFilterProcessor</c>).
    /// </summary>
    private static Dictionary<string, string?> Tags(Activity activity) =>
        activity.TagObjects
            .Where(tag => !tag.Key.StartsWith("_MS.", StringComparison.Ordinal) && tag.Key != "microsoft.sample_rate")
            .ToDictionary(tag => tag.Key, tag => tag.Value as string);

    private static List<string> AllowedAndForeignTags(Activity activity) => [.. Tags(activity).Keys];
}
