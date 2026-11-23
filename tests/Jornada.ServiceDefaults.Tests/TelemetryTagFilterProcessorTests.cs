using System.Diagnostics;
using Jornada.SharedKernel.Telemetry;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// Unit tests of the span tag filter on synthetic spans (PRV-002). The end-to-end behavior with the real instrumentations is in
/// <see cref="TelemetrySchemaTests"/>; these cover what a given instrumentation version may or may not do by itself, such as
/// naming a request that matched no route after its concrete path, opting in to the legacy (pre-stable) semantic conventions, or
/// emitting a tag that today's instrumentation version does not (the caller address and port, the peer, the end-user id). Round 3 (V2-PRIV 2 and 4):
/// the spans of other sources are filtered by an ALLOW-list (with the block-list kept as a second net, which is proven on its own by widening the allow-list
/// in a test), and each entry of the block-list has its test.
/// </summary>
public sealed class TelemetryTagFilterProcessorTests
{
    private const string WorkerId = "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b";

    private static readonly ActivitySource Source = new("Jornada.ServiceDefaults.Tests.Synthetic");

    [Fact]
    public void A_server_span_that_matched_no_route_is_named_after_the_method_and_not_after_the_concrete_path()
    {
        using var listener = Listen();
        using var activity = Start($"GET /employees/{WorkerId}", ActivityKind.Server);
        activity.RawSetTag("http.request.method", "GET");
        activity.RawSetTag("url.path", $"/employees/{WorkerId}");

        new TelemetryTagFilterProcessor().OnEnd(activity);

        SpanDump.NameOf(activity).ShouldBe("GET");
        activity.GetTagItem("url.path").ShouldBeNull();
    }

    [Fact]
    public void A_server_span_that_matched_a_route_is_named_after_the_route_template()
    {
        using var listener = Listen();
        using var activity = Start($"GET /employees/{WorkerId}", ActivityKind.Server);
        activity.RawSetTag("http.request.method", "GET");
        activity.RawSetTag("http.route", "/employees/{id}");
        activity.RawSetTag("url.path", $"/employees/{WorkerId}");

        new TelemetryTagFilterProcessor().OnEnd(activity);

        SpanDump.NameOf(activity).ShouldBe("GET /employees/{id}");
        activity.GetTagItem("http.route").ShouldBe("/employees/{id}");
    }

    [Fact]
    public void Legacy_semantic_convention_tags_that_carry_the_path_or_the_caller_are_removed_or_reduced()
    {
        // A host may opt in to the pre-stable conventions (OTEL_SEMCONV_STABILITY_OPT_IN=http/dup): both spellings are covered.
        using var listener = Listen();
        using var server = Start("legacy server", ActivityKind.Server);
        server.RawSetTag("http.method", "POST");
        server.RawSetTag("http.route", "/employees/{id}");
        server.RawSetTag("http.target", $"/employees/{WorkerId}?token=abc");
        server.RawSetTag("http.client_ip", "203.0.113.42");
        server.RawSetTag("http.user_agent", "JornadaTests/1.0 (worker.test@example.com)");
        server.RawSetTag("net.peer.ip", "203.0.113.42");
        server.RawSetTag("net.sock.peer.addr", "203.0.113.42");

        using var client = Start("legacy client", ActivityKind.Client);
        client.RawSetTag("http.url", $"https://user:secret@api.example.test:8443/employees/{WorkerId}?token=abc");

        var processor = new TelemetryTagFilterProcessor();
        processor.OnEnd(server);
        processor.OnEnd(client);

        server.TagObjects.Select(tag => tag.Key).Order().ShouldBe(["http.method", "http.route"]);
        SpanDump.NameOf(server).ShouldBe("POST /employees/{id}");
        client.GetTagItem("http.url").ShouldBe("https://api.example.test:8443");
    }

    [Theory]
    [InlineData("https://api.example.test/employees/0190a1b2/punches?x=1", "https://api.example.test")]
    [InlineData("https://api.example.test:443/employees", "https://api.example.test")]
    [InlineData("http://127.0.0.1:5000/a/b", "http://127.0.0.1:5000")]
    [InlineData("https://user:password@api.example.test/a", "https://api.example.test")]
    public void A_client_url_is_reduced_to_scheme_host_and_a_non_default_port(string url, string expected)
    {
        using var listener = Listen();
        using var activity = Start("client", ActivityKind.Client);
        activity.RawSetTag("url.full", url);

        new TelemetryTagFilterProcessor().OnEnd(activity);

        activity.GetTagItem("url.full").ShouldBe(expected);
    }

    [Fact]
    public void A_url_that_cannot_be_parsed_is_removed_instead_of_exported_as_it_is()
    {
        using var listener = Listen();
        using var activity = Start("client", ActivityKind.Client);
        activity.RawSetTag("url.full", $"/employees/{WorkerId}");

        new TelemetryTagFilterProcessor().OnEnd(activity);

        activity.GetTagItem("url.full").ShouldBeNull();
    }

    [Theory]
    [InlineData("client.address", "203.0.113.42")]
    [InlineData("client.port", 51234)]
    [InlineData("network.peer.address", "203.0.113.42")]
    [InlineData("network.peer.port", 51234)]
    [InlineData("net.sock.peer.port", 51234)]
    [InlineData("net.sock.peer.addr", "203.0.113.42")]
    [InlineData("net.peer.ip", "203.0.113.42")]
    [InlineData("http.client_ip", "203.0.113.42")]
    [InlineData("http.user_agent", "JornadaTests/1.0 (worker.test@example.com)")]
    [InlineData("user_agent.original", "JornadaTests/1.0 (worker.test@example.com)")]
    [InlineData("url.query", "?email=worker.test@example.com")]
    [InlineData("url.path", "/employees/0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b")]
    [InlineData("http.target", "/employees/0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b?x=1")]
    [InlineData("http.request.method_original", "RTWO800101HDFXYZ09")]
    [InlineData("enduser.id", "worker.test@example.com")]
    [InlineData("otel.status_description", "No se pudo registrar a worker.test@example.com")]
    public void Tags_that_identify_the_caller_are_removed_from_server_and_client_spans_even_if_this_instrumentation_version_does_not_emit_them(string tag, object value)
    {
        // The 1.15 instrumentation does not emit these tags today, so no end-to-end test can show the removal: a newer version, a different
        // instrumentation or an opt-in to other semantic conventions could. The kept tags prove the filter is not removing everything.
        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        using var client = Start("client", ActivityKind.Client);
        foreach (var span in new[] { server, client })
        {
            span.RawSetTag(tag, value);
            span.RawSetTag("http.request.method", "GET");
        }

        var processor = new TelemetryTagFilterProcessor();
        processor.OnEnd(server);
        processor.OnEnd(client);

        server.GetTagItem(tag).ShouldBeNull($"server span kept {tag}");
        client.GetTagItem(tag).ShouldBeNull($"client span kept {tag}");
        server.GetTagItem("http.request.method").ShouldBe("GET");
        client.GetTagItem("http.request.method").ShouldBe("GET");
    }

    [Fact]
    public void The_description_of_the_status_is_dropped_from_every_span_and_the_status_code_stays()
    {
        using var listener = Listen();
        using var foreign = Start("foreign", ActivityKind.Server);
        using var platform = StartPlatform();
        SetFailure(foreign, "Cannot register worker.test@example.com");
        SetFailure(platform, "Cannot register worker.test@example.com");

        var processor = new TelemetryTagFilterProcessor();
        processor.OnEnd(foreign);
        processor.OnEnd(platform);

        foreach (var span in new[] { foreign, platform })
        {
            span.Status.ShouldBe(ActivityStatusCode.Error, "only what explains the status is dropped");
            span.StatusDescription.ShouldBeNull();
        }
    }

    [Fact]
    public void The_display_name_of_a_platform_span_is_restored_to_its_operation_name()
    {
        using var listener = Listen();
        using var platform = StartPlatform();
        SetName(platform, "operation for worker.test@example.com");

        new TelemetryTagFilterProcessor().OnEnd(platform);

        SpanDump.NameOf(platform).ShouldBe("punch.record");
    }

    [Theory]
    [InlineData("outcome", "success", true)]
    [InlineData("outcome", "failure", true)]
    [InlineData("outcome", "canceled", true)]
    [InlineData("outcome", "error", true)]
    [InlineData("outcome", "worker.test@example.com", false)]
    [InlineData("outcome", "Success", false)]
    [InlineData("tenant.id", "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b", true)]
    [InlineData("tenant.id", "worker.test@example.com", false)]
    [InlineData("tenant.id", "0190a1b2c3d47e5f8a9b0c1d2e3f4a5b", false)]
    [InlineData("error.code", "PunchOutOfWindow", true)]
    [InlineData("error.code", "worker.test@example.com", false)]
    [InlineData("error.code", "punch out of window", false)]
    [InlineData("channel", "mobile", true)]
    public void A_platform_span_keeps_a_closed_value_tag_only_if_the_value_has_the_promised_shape(string tag, string value, bool kept)
    {
        using var listener = Listen();
        using var platform = StartPlatform();
        platform.RawSetTag(tag, value);

        new TelemetryTagFilterProcessor().OnEnd(platform);

        platform.GetTagItem(tag).ShouldBe(kept ? value : null);
    }

    [Fact]
    public void A_platform_span_keeps_exactly_the_allowed_tags_and_loses_the_rest_whatever_their_value()
    {
        using var listener = Listen();
        using var platform = StartPlatform();
        platform.RawSetTag("tenant.id", WorkerId);
        platform.RawSetTag("employee.email", "worker.test@example.com");
        platform.RawSetTag("employee.curp", "TEST800101HDFABC09");

        new TelemetryTagFilterProcessor().OnEnd(platform);

        platform.TagObjects.Select(tag => tag.Key).ShouldBe(["tenant.id"]);
    }


    /// <summary>
    /// The names of the block-list, written out here on purpose: a test that iterated the production list would shrink with it and never notice a removed
    /// entry. Each one must be in the list, and the second net must drop it even when the allow-list is widened to let EVERYTHING through.
    /// </summary>
    private static readonly string[] ExpectedBlockedNames =
    [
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
    ];

    public static TheoryData<string> BlockedNames => [.. ExpectedBlockedNames];

    [Theory]
    [MemberData(nameof(BlockedNames))]
    public void The_block_list_is_a_second_net_that_holds_even_if_the_allow_list_is_widened_by_mistake(string tag)
    {
        TelemetryTagFilterProcessor.BlockedNames.ShouldContain(tag, $"the block-list lost {tag}");

        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        server.RawSetTag(tag, "203.0.113.42");
        server.RawSetTag("employee.email", "worker.test@example.com");
        server.RawSetTag("http.request.method", "GET");

        // The allow-list widened to everything (a prefix that covers the name, a name added to the list by mistake): the block-list still drops the name.
        new TelemetryTagFilterProcessor(alsoAllowed: static _ => true).OnEnd(server);

        server.GetTagItem(tag).ShouldBeNull($"{tag} survived a widened allow-list");
        server.GetTagItem("employee.email").ShouldBe("worker.test@example.com", "control: the widening is real, so the allow-list alone had dropped this one");
        server.GetTagItem("http.request.method").ShouldBe("GET");
    }

    [Fact]
    public void A_block_list_entry_is_never_on_the_allow_list_and_the_block_list_has_no_unlisted_entries()
    {
        TelemetryTagFilterProcessor.BlockedNames.Intersect(TelemetryTagFilterProcessor.AllowedForeignNames).ShouldBeEmpty("a name cannot be allowed and blocked");
        TelemetryTagFilterProcessor.BlockedNames.Except(ExpectedBlockedNames).ShouldBeEmpty("a name of the block-list that this file does not cover: add it to BlockedNames");
    }

    [Theory]
    [InlineData("employee.email", "worker.test@example.com")]
    [InlineData("employee.id", "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b")]
    [InlineData("employee.curp", "TEST800101HDFABC09")]
    [InlineData("custom.tag", "anything")]
    [InlineData("microsoft.client.ip", "203.0.113.42")]
    [InlineData("microsoft.request.url", "https://ejemplo.test/employees/0190a1b2")]
    [InlineData("microsoft.operation_name", "GET /employees/0190a1b2")]
    [InlineData("_MS.links", "[{\"operation_Id\":\"x\"}]")]
    [InlineData("http.request.header.x-worker-email", "worker.test@example.com")]
    [InlineData("http.response.header.location", "/employees/0190a1b2")]
    [InlineData("exception.message", "No se pudo registrar a worker.test@example.com")]
    [InlineData("db.statement", "select * from people where email = 'worker.test@example.com'")]
    [InlineData("enduser.pseudo.id", "worker.test@example.com")]
    public void A_tag_that_is_not_on_the_allow_list_is_removed_from_the_spans_of_every_other_source(string tag, string value)
    {
        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        using var client = Start("client", ActivityKind.Client);
        using var internalSpan = Start("internal", ActivityKind.Internal);
        var processor = new TelemetryTagFilterProcessor();
        foreach (var span in new[] { server, client, internalSpan })
        {
            span.RawSetTag(tag, value);
            span.RawAddTag("http.request.method", "GET");
            processor.OnEnd(span);

            span.GetTagItem(tag).ShouldBeNull($"{span.OperationName} span kept {tag}");
            span.GetTagItem("http.request.method").ShouldBe("GET", "control: what is allowed stays");
        }
    }

    [Fact]
    public void Every_name_of_the_allow_list_and_the_prefix_of_aspnetcore_are_kept_on_server_and_client_spans()
    {
        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        using var client = Start("client", ActivityKind.Client);
        var processor = new TelemetryTagFilterProcessor();
        foreach (var span in new[] { server, client })
        {
            foreach (var name in TelemetryTagFilterProcessor.AllowedForeignNames.Where(name => name is not ("url.full" or "http.url")))
            {
                span.RawSetTag(name, "value");
            }

            span.RawSetTag("aspnetcore.request.is_unhandled", true);
            span.RawSetTag("aspnetcore.rate_limiting.policy", "policy");
            processor.OnEnd(span);

            foreach (var name in TelemetryTagFilterProcessor.AllowedForeignNames.Where(name => name is not ("url.full" or "http.url")))
            {
                span.GetTagItem(name).ShouldBe("value", $"{span.OperationName} span lost {name}");
            }

            span.GetTagItem("aspnetcore.request.is_unhandled").ShouldBe(true);
            span.GetTagItem("aspnetcore.rate_limiting.policy").ShouldBe("policy");
        }
    }

    [Theory]
    [InlineData("server.address", "api.ejemplo.test")]
    [InlineData("server.port", 8443)]
    [InlineData("url.scheme", "https")]
    [InlineData("http.request.method", "POST")]
    [InlineData("http.response.status_code", 201)]
    [InlineData("http.route", "/employees/{id}")]
    [InlineData("network.protocol.version", "1.1")]
    [InlineData("network.protocol.name", "http")]
    [InlineData("network.transport", "tcp")]
    [InlineData("http.request.resend_count", 1)]
    [InlineData("error.type", "System.InvalidOperationException")]
    [InlineData("otel.status_code", "ERROR")]
    [InlineData("http.method", "POST")]
    [InlineData("http.status_code", 201)]
    [InlineData("http.scheme", "https")]
    [InlineData("http.flavor", "1.1")]
    [InlineData("http.request_content_length", 120)]
    [InlineData("http.response_content_length", 340)]
    [InlineData("net.host.name", "api.ejemplo.test")]
    [InlineData("net.host.port", 8443)]
    [InlineData("net.peer.name", "api.ejemplo.test")]
    [InlineData("net.protocol.name", "http")]
    [InlineData("net.protocol.version", "1.1")]
    [InlineData("tenant.id", "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b")]
    [InlineData("outcome", "success")]
    [InlineData("error.code", "PunchOutOfWindow")]
    public void The_names_that_diagnose_a_request_are_kept_with_their_value_on_a_server_span_one_by_one(string tag, object value)
    {
        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        server.RawSetTag(tag, value);

        new TelemetryTagFilterProcessor().OnEnd(server);

        server.GetTagItem(tag).ShouldBe(value);
    }

    [Theory]
    [InlineData("outcome", "worker.test@example.com")]
    [InlineData("tenant.id", "worker.test@example.com")]
    [InlineData("error.code", "no es un codigo estable")]
    public void A_closed_value_tag_of_the_platform_is_dropped_from_a_server_span_if_its_value_has_not_the_promised_shape(string tag, string value)
    {
        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        server.RawSetTag(tag, value);

        new TelemetryTagFilterProcessor().OnEnd(server);

        server.GetTagItem(tag).ShouldBeNull();
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(100.0, true)]
    [InlineData(12.5f, true)]
    [InlineData(20L, true)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    [InlineData(101, false)]
    [InlineData(0L, false)]
    [InlineData(101L, false)]
    [InlineData(0.0f, false)]
    [InlineData(150f, false)]
    [InlineData(-1.5f, false)]
    [InlineData(100.5, false)]
    [InlineData(0.0, false)]
    [InlineData(double.NaN, false)]
    [InlineData("worker.test@example.com", false)]
    [InlineData("100", false)]
    public void The_sampling_rate_of_the_azure_sampler_is_kept_only_as_a_number_between_0_and_100_on_the_spans_of_every_source(object value, bool kept)
    {
        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        using var platform = StartPlatform();
        var processor = new TelemetryTagFilterProcessor();
        foreach (var span in new[] { server, platform })
        {
            span.RawSetTag("microsoft.sample_rate", value);
            processor.OnEnd(span);

            span.GetTagItem("microsoft.sample_rate").ShouldBe(kept ? value : null, $"{span.OperationName} span");
        }
    }

    [Fact]
    public void The_trace_state_that_the_client_sent_is_cleared_on_every_span_and_not_inherited_from_the_parent()
    {
        using var listener = Listen();
        using var parent = Start("server", ActivityKind.Server);
        parent.RawSetTraceState("v=round2.marker-at-ejemplo.test");
        using var child = Start("client", ActivityKind.Client); // started while the parent is current: it inherits the trace state
        child.RawTraceState().ShouldBe("v=round2.marker-at-ejemplo.test", "control: the child inherits the trace state of its parent");
        using var platform = StartPlatform();
        var processor = new TelemetryTagFilterProcessor();

        // A client span ends BEFORE its server span: when the exporter reads the child the parent still holds the text, and the getter of a null trace state
        // walks to the parent. The child must be clean on its own (an empty value, not a null one).
        processor.OnEnd(platform);
        processor.OnEnd(child);
        child.RawTraceState().ShouldBeNullOrEmpty("the client span still shows the trace state of its parent, which has not ended yet");
        parent.RawTraceState().ShouldBe("v=round2.marker-at-ejemplo.test", "control: the parent has not been processed yet");
        processor.OnEnd(parent);

        foreach (var span in new[] { parent, child, platform })
        {
            span.RawTraceState().ShouldBeNullOrEmpty($"{span.OperationName} span still has the trace state of the client");
        }
    }

    [Fact]
    public void The_baggage_of_a_span_is_cleared()
    {
        using var listener = Listen();
        using var server = Start("server", ActivityKind.Server);
        server.RawAddBaggage("round2.baggage", "worker.test@example.com");
        server.RawSetBaggage("round2.baggage.curp", "TEST800101HDFABC09");
        server.Baggage.Count().ShouldBe(2, "control: the baggage is there");

        new TelemetryTagFilterProcessor().OnEnd(server);

        server.Baggage.ShouldBeEmpty();
    }

    private static Activity StartPlatform()
    {
        // The platform source, started the approved way: this is what a module does (the name must be a constant).
        return JornadaSpans.Start("punch.record")!;
    }

    private static void SetFailure(Activity activity, string description)
    {
#pragma warning disable RS0030 // The tests need the banned call to prove that the pipeline removes what it can.
        activity.SetStatus(ActivityStatusCode.Error, description);
#pragma warning restore RS0030
    }

    private static void SetName(Activity activity, string name)
    {
#pragma warning disable RS0030 // The tests need the banned call to prove that the pipeline removes what it can.
        activity.DisplayName = name;
#pragma warning restore RS0030
    }

    /// <summary>Starts a span on the synthetic source. Names are built from data on purpose: the processor must cope with what a source puts in them.</summary>
    private static Activity Start(string name, ActivityKind kind)
    {
#pragma warning disable RS0030 // Synthetic spans with arbitrary names are the input of these tests; production code uses JornadaSpans.Start.
        return Source.StartActivity(name, kind)!;
#pragma warning restore RS0030
    }

    private static ActivityListener Listen()
    {
        // Read the source BEFORE registering the listener: creating it (static initialization) from inside the callback of
        // AddActivityListener would let the first test miss its own source.
        var own = Source;
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source == own || source.Name == JornadaTelemetry.ActivitySourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }
}
