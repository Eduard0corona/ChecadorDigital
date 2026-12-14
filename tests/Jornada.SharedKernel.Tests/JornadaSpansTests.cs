using System.Diagnostics;
using Jornada.SharedKernel.Telemetry;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// The approved way to emit a span (PRV-002, SEC-047, review finding V-PRIV 1 of round 2): constant name, allow-listed tags, failures by stable
/// code and without text. The pipeline that filters what a span carries is tested in Jornada.ServiceDefaults.Tests; here, what the helper itself
/// puts on the <see cref="Activity"/>.
/// </summary>
public sealed class JornadaSpansTests
{
    private const string Email = "worker.test@example.com";

    [Fact]
    public void A_span_started_without_a_listener_is_null_and_every_helper_accepts_it()
    {
        // Nobody listens to the source in this test: the span is null and none of the helpers fails (callers use ?. or the helper directly).
        using var listener = Listen("another source, so that nothing listens to Jornada");

        var span = JornadaSpans.Start("punch.record");

        span.ShouldBeNull();
        span.WithTag(JornadaTelemetry.Tags.Channel, "mobile").ShouldBeNull();
        span.MarkFailure(Error.Failure("PunchOutOfWindow", "mensaje")).ShouldBeNull();
        span.MarkException(new InvalidOperationException(Email)).ShouldBeNull();
    }

    [Fact]
    public void A_span_is_started_on_the_platform_source_with_the_given_constant_name()
    {
        using var listener = Listen(JornadaTelemetry.ActivitySourceName);

        using var span = JornadaSpans.Start("punch.record", ActivityKind.Server);

        span.ShouldNotBeNull();
        span.Source.ShouldBeSameAs(JornadaTelemetry.ActivitySource);
        span.OperationName.ShouldBe("punch.record");
        span.Kind.ShouldBe(ActivityKind.Server);
    }

    [Fact]
    public void WithTag_attaches_allowed_tags_and_ignores_names_outside_the_list_and_values_without_the_promised_shape()
    {
        using var listener = Listen(JornadaTelemetry.ActivitySourceName);
        using var span = JornadaSpans.Start("punch.record");

        span
            .WithTag(JornadaTelemetry.Tags.Channel, "mobile")
            .WithTag(JornadaTelemetry.Tags.Outcome, JornadaTelemetry.Outcomes.Success)
            .WithTag(JornadaTelemetry.Tags.TenantId, "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b")
            .WithTag("employee.email", Email) // not on the list
            .WithTag(JornadaTelemetry.Tags.Method, null) // no value
            .WithTag(JornadaTelemetry.Tags.ErrorCode, Email); // not a stable code

        span!.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value as string).ShouldBe(
            new Dictionary<string, string?>
            {
                ["channel"] = "mobile",
                ["outcome"] = "success",
                ["tenant.id"] = "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b",
            },
            ignoreOrder: true);
    }

    [Fact]
    public void Current_is_the_span_that_is_current_and_WithTag_enriches_it_with_allowed_tags_only()
    {
        // The legitimate enrichment of the server span of a request (review finding V2-PRIV 2 of round 3): inside a handler, Activity.Current is the span of
        // ASP.NET Core, not one of the Jornada source. Here a span of another source plays that role.
        using var listener = Listen("Jornada.SharedKernel.Tests.ServerLike");
        using var source = new ActivitySource("Jornada.SharedKernel.Tests.ServerLike");
#pragma warning disable RS0030 // The test needs a span of ANOTHER source than Jornada's, with a name that does not matter.
        using var server = source.StartActivity("server-like", ActivityKind.Server);
#pragma warning restore RS0030
        server.ShouldNotBeNull();

        JornadaSpans.Current.ShouldBeSameAs(server);
        JornadaSpans.Current
            .WithTag(JornadaTelemetry.Tags.TenantId, "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b")
            .WithTag("employee.email", Email) // not on the list: the helper refuses it, whatever the source of the span
            .WithTag(JornadaTelemetry.Tags.Outcome, Email); // not the shape of the tag

        server.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value as string).ShouldBe(
            new Dictionary<string, string?> { ["tenant.id"] = "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b" },
            ignoreOrder: true);
    }

    [Fact]
    public void Current_is_null_when_there_is_no_current_span_and_the_helpers_accept_it()
    {
        Activity.Current = null;

        JornadaSpans.Current.ShouldBeNull();
        JornadaSpans.Current.WithTag(JornadaTelemetry.Tags.Channel, "mobile").ShouldBeNull();
    }

    [Fact]
    public void MarkFailure_sets_status_error_without_description_and_the_code_but_never_the_message_of_the_error()
    {
        using var listener = Listen(JornadaTelemetry.ActivitySourceName);
        using var span = JornadaSpans.Start("punch.validate");

        span.MarkFailure(Error.Failure("PunchOutOfWindow", $"La checada de {Email} está fuera de ventana"));

        span!.Status.ShouldBe(ActivityStatusCode.Error);
        span.StatusDescription.ShouldBeNull();
        span.Events.ShouldBeEmpty();
        span.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value as string).ShouldBe(
            new Dictionary<string, string?> { ["outcome"] = "failure", ["error.code"] = "PunchOutOfWindow" },
            ignoreOrder: true);
        string.Join('\n', span.TagObjects.Select(tag => tag.Value)).ShouldNotContain(Email);
    }

    [Fact]
    public void MarkException_sets_status_error_without_description_and_only_the_type_name_as_code_never_the_message_the_data_or_an_event()
    {
        using var listener = Listen(JornadaTelemetry.ActivitySourceName);
        using var span = JornadaSpans.Start("punch.record");
        var exception = new InvalidOperationException($"No se pudo registrar a {Email}") { Data = { ["curp"] = "TEST800101HDFABC09" } };

        span.MarkException(exception);

        span!.Status.ShouldBe(ActivityStatusCode.Error);
        span.StatusDescription.ShouldBeNull();
        span.Events.ShouldBeEmpty("an exception event would carry the message and the stack, and no processor can remove it");
        span.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value as string).ShouldBe(
            new Dictionary<string, string?> { ["outcome"] = "error", ["error.code"] = "InvalidOperationException" },
            ignoreOrder: true);
    }

    [Fact]
    public void MarkException_falls_back_to_a_generic_code_when_the_type_name_is_not_a_stable_code()
    {
        using var listener = Listen(JornadaTelemetry.ActivitySourceName);
        using var span = JornadaSpans.Start("punch.record");

        span.MarkException(new GenericFailure<string>());

        span!.GetTagItem(JornadaTelemetry.Tags.ErrorCode).ShouldBe(JornadaSpans.UnexpectedErrorCode);
    }

    [Theory]
    [InlineData("outcome", "success", true)]
    [InlineData("outcome", "error", true)]
    [InlineData("outcome", "worker.test@example.com", false)]
    [InlineData("outcome", "SUCCESS", false)]
    [InlineData("tenant.id", "0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b", true)]
    [InlineData("tenant.id", "0190a1b2c3d47e5f8a9b0c1d2e3f4a5b", false)]
    [InlineData("tenant.id", "worker.test@example.com", false)]
    [InlineData("error.code", "ValidationFailed", true)]
    [InlineData("error.code", "validation failed", false)]
    [InlineData("error.code", "", false)]
    [InlineData("notification.event", "CorrectionProposed", true)]
    [InlineData("notification.event", "worker.test@example.com", false)]
    [InlineData("channel", "mobile", true)]
    [InlineData("channel", "", false)]
    public void IsValidTagValue_checks_the_shape_of_the_closed_value_tags_and_nothing_of_the_free_text_ones(string tag, string value, bool valid)
    {
        JornadaTelemetry.IsValidTagValue(tag, value).ShouldBe(valid);
    }

    [Fact]
    public void IsValidTagValue_rejects_a_null_value_and_reads_other_types_as_invariant_text()
    {
        JornadaTelemetry.IsValidTagValue(JornadaTelemetry.Tags.Channel, null).ShouldBeFalse();
        JornadaTelemetry.IsValidTagValue(JornadaTelemetry.Tags.TenantId, Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b")).ShouldBeTrue();
        JornadaTelemetry.IsValidTagValue(JornadaTelemetry.Tags.Status, 42).ShouldBeTrue();
    }

    private static ActivityListener Listen(string sourceName)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == sourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private sealed class GenericFailure<T> : Exception;
}
