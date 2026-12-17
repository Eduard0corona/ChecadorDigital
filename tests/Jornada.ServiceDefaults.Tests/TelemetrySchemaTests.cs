using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using Jornada.SharedKernel.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// PRV-002 (product telemetry holds no personal data) and the metrics/traces half of TST-076: a closed whitelist of tag names
/// for what the platform emits, enforced by the test and by the OpenTelemetry pipeline.
/// </summary>
/// <remarks>
/// The "Jornada" meter and activity source are process-wide: the raw-schema checks need no other host (whose own pipeline strips
/// tags from the shared <see cref="Activity"/> objects) alive at the same time, so the assembly runs its tests sequentially
/// (see AssemblyInfo.cs).
/// </remarks>
public sealed class TelemetrySchemaTests
{
    // The instrument of Jornada.Modules.Notifications (NotificationDeliveryMetrics.LatencyName, 05 §16), which this assembly does not reference.
    private const string NotificationLatency = "notification.delivery.latency";

    /// <summary>
    /// The whitelist, fixed here on purpose. Widening it is a privacy review item: change this list and
    /// <see cref="JornadaTelemetry.AllowedTagNames"/> (Jornada.SharedKernel.Telemetry) together (never only the latter) and explain why
    /// in the PR.
    /// </summary>
    private static readonly string[] Whitelist =
    [
        "tenant.id", "command.type", "query.type", "outcome", "error.code", "channel", "method", "status", "risk.code",

        // BLK-F1-021 part 21f: the event of the catalog of a notification (notification.delivery.latency, 05 §10.2 step 6, RNF-021), a stable code of 09 §7.2.
        "notification.event",
    ];

    // Tags a careless emitter could add and that the pipeline must never export.
    private static readonly string[] RogueTags = ["employee.name", "employee.id", "worker.email", "curp", "latitude", "client.address"];

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_TelemetryEventSchemaHasNoPersonalData()
    {
        // 1. The product list equals the fixed whitelist: nobody can widen the schema without touching this test. The names
        // live in SharedKernel (Jornada.SharedKernel.Telemetry), the one source of the emitters and of this pipeline's filter.
        JornadaTelemetry.AllowedTagNames.OrderBy(name => name, StringComparer.Ordinal)
            .ShouldBe(Whitelist.OrderBy(name => name, StringComparer.Ordinal));

        // ... and every tag constant is on both lists with the exact fixed spelling (including the ones the dispatcher emits).
        typeof(JornadaTelemetry.Tags).GetFields().Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ShouldBe(Whitelist.OrderBy(name => name, StringComparer.Ordinal));
        Whitelist.ShouldContain("command.type");
        Whitelist.ShouldContain("query.type");
        Whitelist.ShouldContain("outcome");

        // 2. What the platform meter and activity source emit (as the block's instrumentation would): only whitelisted keys.
        var raw = CaptureRawSchema(() => EmitRepresentativeTelemetry(extraTags: []));
        raw.MetricKeys.ShouldNotBeEmpty("the representative emission must reach the meter");
        raw.SpanKeys.ShouldNotBeEmpty("the representative emission must reach the activity source");
        raw.MetricKeys.Except(Whitelist).ShouldBeEmpty("metric tag outside the whitelist");
        raw.SpanKeys.Except(Whitelist).ShouldBeEmpty("span tag outside the whitelist");

        // 3. What the exporters of the real pipeline receive: still only whitelisted keys.
        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(capture: capture));
        EmitRepresentativeTelemetry(extraTags: []);
        capture.Flush(app.Services);

        var exportedMetricKeys = ExportedPlatformMetricKeys(capture);
        var exportedSpanKeys = ExportedPlatformSpanKeys(capture);
        exportedMetricKeys.ShouldNotBeEmpty();
        exportedSpanKeys.ShouldNotBeEmpty();
        exportedMetricKeys.Except(Whitelist).ShouldBeEmpty("exported metric tag outside the whitelist");
        exportedSpanKeys.Except(Whitelist).ShouldBeEmpty("exported span tag outside the whitelist");

        // 4. Positive control of the dimension by event of RNF-021 (BLK-F1-021 part 21f; review of #423): the latency of a notification leaves the real
        // pipeline with exactly its channel and its event, names and values. The view keeps or drops NAMES only: the value of notification.event is kept
        // because the emitter writes a code of the closed catalog of 09 §7.2, not because the pipeline checks it (residue declared in JornadaTelemetry).
        var latency = ExportedHistogramPoints(capture, NotificationLatency);
        latency.ShouldNotBeEmpty("the latency of the notifications must reach the exporter");
        foreach (var (tags, count, sum) in latency)
        {
            tags.OrderBy(static tag => tag.Key, StringComparer.Ordinal).ShouldBe(
            [
                new KeyValuePair<string, string?>(JornadaTelemetry.Tags.Channel, "email"),
                new KeyValuePair<string, string?>(JornadaTelemetry.Tags.NotificationEvent, "CorrectionProposed"),
            ]);
            count.ShouldBe(1L);
            sum.ShouldBe(3_000d);
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_PipelineDropsTagsOutsideTheWhitelistFromMetricsAndSpans()
    {
        // A future emitter that adds a personal-data tag must not reach Application Insights: the pipeline drops it.
        // Control first, with no pipeline running yet (its processor would strip the tags before a raw listener saw them):
        // the emitter really sends the rogue tags, so the test cannot pass vacuously.
        var raw = CaptureRawSchema(() => EmitRepresentativeTelemetry(extraTags: RogueTags));
        RogueTags.Except(raw.MetricKeys).ShouldBeEmpty("the emitter must really send the rogue tags to the meter");
        RogueTags.Except(raw.SpanKeys).ShouldBeEmpty("the emitter must really send the rogue tags to the activity source");

        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(capture: capture));
        EmitRepresentativeTelemetry(extraTags: RogueTags);
        capture.Flush(app.Services);

        // ... and none of them came out of the pipeline.
        ExportedPlatformMetricKeys(capture).Intersect(RogueTags).ShouldBeEmpty();
        ExportedPlatformSpanKeys(capture).Intersect(RogueTags).ShouldBeEmpty();
        ExportedPlatformMetricKeys(capture).ShouldNotBeEmpty();
        ExportedPlatformSpanKeys(capture).ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_BuiltInHttpSpansDoNotCarryCallerAddressUserAgentOrQueryString()
    {
        const string secret = "span-secret-value-456";
        const string userAgent = "JornadaTests/1.0 (worker.test@example.com)";
        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(capture: capture), application => application.MapGet("/echo", () => "ok"));
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);

        using var response = await client.GetAsync(new Uri($"/echo?token={secret}", UriKind.Relative), TestContext.Current.CancellationToken);
        await WaitForServerSpansAsync(capture, app.Services, expected: 1); // a server span ends AFTER the client got the response (found under CPU noise, round 4)
        capture.Flush(app.Services);

        response.EnsureSuccessStatusCode();
        var serverSpans = capture.Activities.Where(activity => activity.Source.Name == "Microsoft.AspNetCore").ToList();
        serverSpans.ShouldNotBeEmpty("the request must have produced a server span");
        var tags = capture.Activities.SelectMany(activity => activity.TagObjects).ToList();
        tags.Select(tag => tag.Key).ShouldNotContain("client.address");
        tags.Select(tag => tag.Key).ShouldNotContain("user_agent.original");
        tags.Select(tag => tag.Key).ShouldNotContain("url.query");
        tags.ShouldAllBe(tag => !(Convert.ToString(tag.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty).Contains(secret, StringComparison.Ordinal));
        tags.ShouldAllBe(tag => !(Convert.ToString(tag.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty).Contains("worker.test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Probe_endpoints_are_not_traced()
    {
        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(capture: capture), application => application.MapGet("/echo", () => "ok"));
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);
        using var control = await client.GetAsync("/echo", TestContext.Current.CancellationToken);
        await WaitForServerSpansAsync(capture, app.Services, expected: 1); // the control request's server span ends AFTER its response arrives
        capture.Flush(app.Services);

        health.EnsureSuccessStatusCode();
        alive.EnsureSuccessStatusCode();
        control.EnsureSuccessStatusCode();

        // Server spans are identified by their route template: the concrete path is not exported (see the next test), so the
        // control request proves that requests ARE traced and the probes are the only ones missing.
        var serverRoutes = capture.Activities
            .Where(activity => activity.Source.Name == "Microsoft.AspNetCore")
            .Select(activity => activity.GetTagItem("http.route") as string)
            .ToList();
        serverRoutes.ShouldContain("/echo", "control: an ordinary request must produce a server span");
        serverRoutes.ShouldNotContain("/health");
        serverRoutes.ShouldNotContain("/alive");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_WorkerIdInTheRequestPathNeverReachesAnExporter()
    {
        // The route template ("/employees/{id}") is low-cardinality and safe; the concrete URL carries the id of a worker, which
        // is pseudonymized everywhere else (PRV-002). A server span used to export it in url.path (and a client span in url.full).
        var workerId = Guid.NewGuid();

        // Control, run FIRST and alone (a host with the platform filter alive would strip the tags of the shared Activity objects):
        // the same instrumentation WITHOUT the platform filter does export the id, so it is the filter that removes it.
        (await UnfilteredSpanTextAsync(workerId)).ShouldContain(workerId.ToString("D"), Case.Insensitive, "control: the raw instrumentation exports the path");

        var capture = new TelemetryCapture();
        var builder = TestApp.CreateBuilder(capture: capture);
        builder.Services.AddHttpClient("self");
        await using var app = await TestApp.StartAsync(builder, application => application.MapGet("/employees/{id}", (string id) => "ok"));
        using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("self");
        client.BaseAddress = TestApp.BaseAddress(app);

        using var matched = await client.GetAsync(new Uri($"/employees/{workerId}", UriKind.Relative), TestContext.Current.CancellationToken);
        using var matchedWithQuery = await client.GetAsync(new Uri($"/employees/{workerId}?expand=punches", UriKind.Relative), TestContext.Current.CancellationToken);
        using var unmatched = await client.GetAsync(new Uri($"/employees/{workerId}/punches/today", UriKind.Relative), TestContext.Current.CancellationToken);
        await WaitForServerSpansAsync(capture, app.Services, expected: 3); // a server span ends AFTER the client got the response
        capture.Flush(app.Services);

        matched.EnsureSuccessStatusCode();
        matchedWithQuery.EnsureSuccessStatusCode();
        unmatched.StatusCode.ShouldBe(System.Net.HttpStatusCode.NotFound); // a path that matches no route (control for the name of such spans)

        // Control: the spans exist and are identified by the template, so the test is not vacuous.
        var serverSpans = capture.Activities.Where(activity => activity.Kind == ActivityKind.Server).ToList();
        var clientSpans = capture.Activities.Where(activity => activity.Kind == ActivityKind.Client).ToList();
        serverSpans.Count.ShouldBe(3);
        clientSpans.Count.ShouldBe(3);
        serverSpans.Select(activity => activity.GetTagItem("http.route") as string).Count(route => route == "/employees/{id}").ShouldBe(2);
        serverSpans.Select(SpanDump.NameOf).Distinct().Order().ShouldBe(["GET", "GET /employees/{id}"]);
        clientSpans.SelectMany(activity => activity.TagObjects).Where(tag => tag.Key == "url.full").Select(tag => tag.Value as string)
            .ShouldAllBe(url => url == TestApp.BaseAddress(app).GetLeftPart(UriPartial.Authority).TrimEnd('/'), "a client span keeps scheme, host and port only");

        // The id appears nowhere an exporter can read it: not in a tag (url.path, url.full, http.target, ...), not in the span name,
        // not in the status description, not in an event, and in no spelling.
        foreach (var activity in capture.Activities)
        {
            var text = SpanDump.Of(activity);
            foreach (var spelling in new[] { workerId.ToString("D"), workerId.ToString("N"), workerId.ToString("B"), workerId.ToString("D").ToUpperInvariant() })
            {
                text.ShouldNotContain(spelling, Case.Insensitive, $"span '{SpanDump.NameOf(activity)}' leaked the worker id");
            }

            text.ShouldNotContain("expand=punches", Case.Insensitive, $"span '{SpanDump.NameOf(activity)}' leaked the query string");
        }

        var tagKeys = capture.Activities.SelectMany(activity => activity.TagObjects).Select(tag => tag.Key).ToList();
        tagKeys.ShouldNotContain("url.path");
        tagKeys.ShouldNotContain("http.target");
        tagKeys.ShouldNotContain("url.query");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ClientSpansDoNotKeepUserInfoPathOrQueryOfTheCalledUrl()
    {
        var workerId = Guid.NewGuid();
        var capture = new TelemetryCapture();
        var builder = TestApp.CreateBuilder(capture: capture);
        builder.Services.AddHttpClient("self");
        await using var app = await TestApp.StartAsync(builder, application => application.MapGet("/employees/{id}", (string id) => "ok"));
        using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("self");
        var origin = TestApp.BaseAddress(app);
        var url = new UriBuilder(origin) { UserName = "svc-user", Password = "svc-password", Path = $"/employees/{workerId}", Query = "token=abc" }.Uri;

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        capture.Flush(app.Services);

        var clientSpan = capture.Activities.Single(activity => activity.Kind == ActivityKind.Client);
        var text = SpanDump.Of(clientSpan);
        text.ShouldNotContain(workerId.ToString("D"), Case.Insensitive);
        text.ShouldNotContain("svc-user", Case.Insensitive);
        text.ShouldNotContain("svc-password", Case.Insensitive);
        text.ShouldNotContain("token=abc", Case.Insensitive);
        (clientSpan.GetTagItem("url.full") as string).ShouldBe(origin.GetLeftPart(UriPartial.Authority).TrimEnd('/'));
    }

    /// <summary>Waits (bounded) until the server spans of the requests already answered have ended and been exported.</summary>
    private static async Task WaitForServerSpansAsync(TelemetryCapture capture, IServiceProvider services, int expected)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(10))
        {
            capture.Flush(services);
            if (capture.Activities.ToArray().Count(activity => activity.Kind == ActivityKind.Server) >= expected)
            {
                return;
            }

            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// What the stock instrumentations export when NOTHING of the platform filters them: a host with only the ASP.NET Core and
    /// HttpClient instrumentation and an in-memory exporter, so the test can show that the id is there to be removed.
    /// </summary>
    private static async Task<string> UnfilteredSpanTextAsync(Guid workerId)
    {
        var activities = new List<Activity>();
        var builder = TestApp.CreateBuilder(addServiceDefaults: false);
        builder.Services.AddHttpClient("self");
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddInMemoryExporter(activities));
        await using var app = builder.Build();
        app.MapGet("/employees/{id}", (string id) => "ok");
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("self");
        client.BaseAddress = TestApp.BaseAddress(app);
        using var response = await client.GetAsync(new Uri($"/employees/{workerId}", UriKind.Relative), TestContext.Current.CancellationToken);
        app.Services.GetRequiredService<TracerProvider>().ForceFlush(10_000);
        return string.Join('\n', activities.Select(SpanDump.Of));
    }

    private static List<string> ExportedPlatformMetricKeys(TelemetryCapture capture)
    {
        var keys = new List<string>();
        foreach (var metric in capture.Metrics.Where(metric => metric.Name.StartsWith("punch.", StringComparison.Ordinal) ||
                                                        metric.Name.StartsWith("verification.", StringComparison.Ordinal) ||
                                                        metric.Name.StartsWith("risk.", StringComparison.Ordinal) ||
                                                        metric.Name.StartsWith("notification.", StringComparison.Ordinal)))
        {
            foreach (var point in metric.MetricPoints)
            {
                foreach (var tag in point.Tags)
                {
                    keys.Add(tag.Key);
                }
            }
        }

        return [.. keys.Distinct()];
    }

    /// <summary>The exported points of the histogram <paramref name="name"/>: their tags (name to text), count and sum.</summary>
    private static List<(List<KeyValuePair<string, string?>> Tags, long Count, double Sum)> ExportedHistogramPoints(TelemetryCapture capture, string name)
    {
        var points = new List<(List<KeyValuePair<string, string?>> Tags, long Count, double Sum)>();
        foreach (var metric in capture.Metrics.Where(metric => metric.Name == name))
        {
            foreach (var point in metric.MetricPoints)
            {
                var tags = new List<KeyValuePair<string, string?>>();
                foreach (var tag in point.Tags)
                {
                    tags.Add(new(tag.Key, Convert.ToString(tag.Value, CultureInfo.InvariantCulture)));
                }

                points.Add((tags, point.GetHistogramCount(), point.GetHistogramSum()));
            }
        }

        return points;
    }

    private static List<string> ExportedPlatformSpanKeys(TelemetryCapture capture) =>
        [.. capture.Activities
            .Where(activity => activity.Source.Name == JornadaTelemetry.ActivitySourceName)
            .SelectMany(activity => activity.TagObjects)
            .Select(tag => tag.Key)
            .Distinct()];

    /// <summary>
    /// Stand-in for the emitters of the block (05 §16 metrics): a counter, a histogram and a span with the tags production code
    /// is expected to use, plus optional extra tags a careless emitter could add.
    /// </summary>
    private static void EmitRepresentativeTelemetry(IReadOnlyList<string> extraTags)
    {
        var received = JornadaTelemetry.Meter.CreateCounter<long>("punch.received");
        var lag = JornadaTelemetry.Meter.CreateHistogram<double>("punch.sync.lag");
        var failures = JornadaTelemetry.Meter.CreateCounter<long>("verification.failure");

        var tags = new TagList
        {
            { JornadaTelemetry.Tags.TenantId, Guid.NewGuid().ToString() },
            { JornadaTelemetry.Tags.Channel, "mobile" },
            { JornadaTelemetry.Tags.Method, "gps" },
            { JornadaTelemetry.Tags.Status, "recorded" },
        };
        foreach (var extra in extraTags)
        {
            tags.Add(extra, "personal-value");
        }

        received.Add(1, tags);
        lag.Record(1.5, tags);
        failures.Add(1, tags);

        // The latency of a notification with the tags of NotificationDeliveryMetrics.RecordEmail (BLK-F1-021 part 21f): its channel and its event.
        var latency = JornadaTelemetry.Meter.CreateHistogram<double>(NotificationLatency, unit: "ms");
        var notificationTags = new TagList
        {
            { JornadaTelemetry.Tags.Channel, "email" },
            { JornadaTelemetry.Tags.NotificationEvent, "CorrectionProposed" },
        };
        foreach (var extra in extraTags)
        {
            notificationTags.Add(extra, "personal-value");
        }

        latency.Record(3_000, notificationTags);

        using var activity = JornadaSpans.Start("punch.record");
        activity?.RawSetTag(JornadaTelemetry.Tags.TenantId, Guid.NewGuid().ToString());
        activity?.RawSetTag(JornadaTelemetry.Tags.CommandType, "RecordPunchCommand");
        activity?.RawSetTag(JornadaTelemetry.Tags.Outcome, "success");
        activity?.RawSetTag(JornadaTelemetry.Tags.ErrorCode, "None");
        activity?.RawSetTag(JornadaTelemetry.Tags.Channel, "mobile");
        foreach (var extra in extraTags)
        {
            activity?.RawSetTag(extra, "personal-value");
        }
    }

    /// <summary>Records the raw tag keys as emitted by the platform meter and activity source, before any pipeline stage.</summary>
    private static (HashSet<string> MetricKeys, HashSet<string> SpanKeys) CaptureRawSchema(Action emit)
    {
        var metricKeys = new HashSet<string>(StringComparer.Ordinal);
        var spanKeys = new HashSet<string>(StringComparer.Ordinal);

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == JornadaTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((_, _, tags, _) => AddKeys(metricKeys, tags));
        meterListener.SetMeasurementEventCallback<double>((_, _, tags, _) => AddKeys(metricKeys, tags));
        meterListener.Start();

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == JornadaTelemetry.ActivitySourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                foreach (var tag in activity.TagObjects)
                {
                    spanKeys.Add(tag.Key);
                }
            },
        };
        ActivitySource.AddActivityListener(activityListener);

        emit();
        return (metricKeys, spanKeys);

        static void AddKeys(HashSet<string> target, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (var tag in tags)
            {
                target.Add(tag.Key);
            }
        }
    }
}
