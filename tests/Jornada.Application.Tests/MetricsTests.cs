using System.Diagnostics.Metrics;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Shouldly;

namespace Jornada.Application.Tests;

public class MetricsTests
{
    private const string Curp = "GAPA800101HDFRRN09";

    private sealed record MetricOkCommand(string Curp) : ICommand<string>;

    private sealed record MetricFailingCommand(string Curp) : ICommand<string>;

    private sealed record MetricRejectedCommand(string Curp) : ICommand<string>;

    private sealed record MetricThrowingCommand(string Curp) : ICommand<string>;

    private sealed record MetricCancelledCommand(string Curp) : ICommand<string>;

    private sealed record MetricTimedCommand : ICommand<string>;

    private sealed record MetricOkQuery(string Curp) : IQuery<string>;

    private sealed record MetricFailingQuery(string Curp) : IQuery<string>;

    [Fact]
    public async Task A_successful_command_counts_once_tagged_with_its_type_and_success()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<MetricOkCommand, string>((_, _) => Task.FromResult<Result<string>>("ok")));
        using var metrics = new MetricsRecorder(typeof(MetricOkCommand));

        await harness.Dispatcher.Send(new MetricOkCommand(Curp), TestContext.Current.CancellationToken);

        var counter = metrics.Of("command.handled").ShouldHaveSingleItem();
        counter.Value.ShouldBe(1);
        counter.Outcome.ShouldBe("success");
        counter.Type.ShouldBe(typeof(MetricOkCommand).FullName);
    }

    [Fact]
    public async Task A_failed_result_counts_as_failure()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<MetricFailingCommand, string>((_, _) =>
                Task.FromResult<Result<string>>(Error.Conflict("MetricConflict", "Hay un conflicto."))));
        using var metrics = new MetricsRecorder(typeof(MetricFailingCommand));

        await harness.Dispatcher.Send(new MetricFailingCommand(Curp), TestContext.Current.CancellationToken);

        metrics.Of("command.handled").ShouldHaveSingleItem().Outcome.ShouldBe("failure");
    }

    [Fact]
    public async Task A_rejected_command_counts_as_failure()
    {
        using var harness = Harness.Create((services, _) => services
            .AddValidator<MetricRejectedCommand>(_ => [Error.InvalidField("curp", "CurpInvalid", "La CURP no es válida.")])
            .AddCommandHandler<MetricRejectedCommand, string>((_, _) => Task.FromResult<Result<string>>("unreachable")));
        using var metrics = new MetricsRecorder(typeof(MetricRejectedCommand));

        await harness.Dispatcher.Send(new MetricRejectedCommand(Curp), TestContext.Current.CancellationToken);

        metrics.Of("command.handled").ShouldHaveSingleItem().Outcome.ShouldBe("failure");
    }

    [Fact]
    public async Task An_exception_counts_as_error_and_still_propagates()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<MetricThrowingCommand, string>((_, _) => throw new InvalidOperationException("boom")));
        using var metrics = new MetricsRecorder(typeof(MetricThrowingCommand));

        await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Send(new MetricThrowingCommand(Curp), TestContext.Current.CancellationToken));

        metrics.Of("command.handled").ShouldHaveSingleItem().Outcome.ShouldBe("error");
        metrics.Of("command.duration").ShouldHaveSingleItem().Outcome.ShouldBe("error");
    }

    [Fact]
    public async Task A_cancelled_command_counts_as_canceled_not_as_error()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<MetricCancelledCommand, string>(async (_, ct) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return "unreachable";
            }));
        using var metrics = new MetricsRecorder(typeof(MetricCancelledCommand));
        using var cts = new CancellationTokenSource();

        var running = harness.Dispatcher.Send(new MetricCancelledCommand(Curp), cts.Token);
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => running);
        metrics.Of("command.handled").ShouldHaveSingleItem().Outcome.ShouldBe("canceled");
    }

    [Fact]
    public async Task The_duration_histogram_is_measured_in_milliseconds_with_the_time_provider()
    {
        using var harness = Harness.Create((services, context) => services
            .AddCommandHandler<MetricTimedCommand, string>((_, _) =>
            {
                context.Time.Advance(TimeSpan.FromMilliseconds(250));
                return Task.FromResult<Result<string>>("ok");
            }));
        using var metrics = new MetricsRecorder(typeof(MetricTimedCommand));

        await harness.Dispatcher.Send(new MetricTimedCommand(), TestContext.Current.CancellationToken);

        var duration = metrics.Of("command.duration").ShouldHaveSingleItem();
        duration.Unit.ShouldBe("ms");
        duration.Value.ShouldBe(250, 0.001);
        duration.Outcome.ShouldBe("success");
    }

    [Fact]
    public async Task Queries_use_their_own_counter_and_histogram_and_never_the_command_ones()
    {
        using var harness = Harness.Create((services, _) => services
            .AddQueryHandler<MetricOkQuery, string>((_, _) => Task.FromResult<Result<string>>("rows"))
            .AddQueryHandler<MetricFailingQuery, string>((_, _) => Task.FromResult<Result<string>>(Error.NotFound("MetricMissing", "No existe."))));
        using var okMetrics = new MetricsRecorder(typeof(MetricOkQuery));
        using var failingMetrics = new MetricsRecorder(typeof(MetricFailingQuery));

        await harness.Dispatcher.Query(new MetricOkQuery(Curp), TestContext.Current.CancellationToken);
        await harness.Dispatcher.Query(new MetricFailingQuery(Curp), TestContext.Current.CancellationToken);

        okMetrics.Of("query.handled").ShouldHaveSingleItem().Outcome.ShouldBe("success");
        okMetrics.Of("query.duration").ShouldHaveSingleItem().Unit.ShouldBe("ms");
        okMetrics.Of("command.handled").ShouldBeEmpty();
        failingMetrics.Of("query.handled").ShouldHaveSingleItem().Outcome.ShouldBe("failure");
    }

    [Fact]
    public async Task Tags_are_only_the_canonical_type_and_outcome_and_never_carry_data_from_the_request()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<MetricOkCommand, string>((_, _) => Task.FromResult<Result<string>>("ok"))
            .AddQueryHandler<MetricOkQuery, string>((_, _) => Task.FromResult<Result<string>>("rows")));
        using var commandMetrics = new MetricsRecorder(typeof(MetricOkCommand));
        using var queryMetrics = new MetricsRecorder(typeof(MetricOkQuery));

        await harness.Dispatcher.Send(new MetricOkCommand(Curp), TestContext.Current.CancellationToken);
        await harness.Dispatcher.Query(new MetricOkQuery(Curp), TestContext.Current.CancellationToken);

        commandMetrics.Measurements.Count.ShouldBe(2);
        queryMetrics.Measurements.Count.ShouldBe(2);
        foreach (var measurement in commandMetrics.Measurements)
        {
            measurement.Tags.Keys.Order().ShouldBe(["command.type", "outcome"]);
            measurement.Tags.Values.Select(v => v?.ToString()).ShouldNotContain(Curp);
        }

        foreach (var measurement in queryMetrics.Measurements)
        {
            measurement.Tags.Keys.Order().ShouldBe(["outcome", "query.type"]);
            measurement.Tags.Values.Select(v => v?.ToString()).ShouldNotContain(Curp);
        }
    }

    [Fact]
    public async Task Every_tag_name_and_outcome_the_dispatcher_emits_comes_from_the_shared_vocabulary_that_the_host_filter_uses()
    {
        // The defect this guards (a real one): the emitter used "type" and "result" while the host pipeline only let through
        // "command.type", "query.type" and "outcome", so every dispatcher metric left the process without tags. Emitter and
        // filter now take the names from the same place, and this test fails if the emitter ever uses a name outside the list.
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<MetricOkCommand, string>((_, _) => Task.FromResult<Result<string>>("ok"))
            .AddCommandHandler<MetricFailingCommand, string>((_, _) => Task.FromResult<Result<string>>(Error.Conflict("MetricConflict", "Hay un conflicto.")))
            .AddQueryHandler<MetricOkQuery, string>((_, _) => Task.FromResult<Result<string>>("rows")));
        using var ok = new MetricsRecorder(typeof(MetricOkCommand));
        using var failing = new MetricsRecorder(typeof(MetricFailingCommand));
        using var query = new MetricsRecorder(typeof(MetricOkQuery));

        await harness.Dispatcher.Send(new MetricOkCommand(Curp), TestContext.Current.CancellationToken);
        await harness.Dispatcher.Send(new MetricFailingCommand(Curp), TestContext.Current.CancellationToken);
        await harness.Dispatcher.Query(new MetricOkQuery(Curp), TestContext.Current.CancellationToken);

        var measurements = ok.Measurements.Concat(failing.Measurements).Concat(query.Measurements).ToList();
        measurements.Count.ShouldBe(6);
        measurements.SelectMany(m => m.Tags.Keys).Distinct().Order().ShouldBe(["command.type", "outcome", "query.type"]);
        measurements.SelectMany(m => m.Tags.Keys).ShouldAllBe(name => JornadaTelemetry.AllowedTagNames.Contains(name));
        measurements.Select(m => m.Outcome).Distinct().Order().ShouldBe([JornadaTelemetry.Outcomes.Failure, JornadaTelemetry.Outcomes.Success]);
    }

    [Fact]
    public async Task The_dispatcher_uses_the_one_platform_meter_and_creates_no_second_meter_named_jornada()
    {
        // Two meters with the same name would make a host's AddMeter("Jornada") subscribe to both and split one metric in two.
        var meters = new List<Meter>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, _) =>
        {
            if (instrument.Meter.Name == JornadaTelemetry.MeterName)
            {
                lock (meters)
                {
                    meters.Add(instrument.Meter);
                }
            }
        };
        listener.Start();

        // Force the dispatcher instruments to exist (they are created on first use of the type).
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<MetricOkCommand, string>((_, _) => Task.FromResult<Result<string>>("ok")));
        await harness.Dispatcher.Send(new MetricOkCommand(Curp), TestContext.Current.CancellationToken);

        lock (meters)
        {
            meters.Distinct().ShouldHaveSingleItem().ShouldBeSameAs(JornadaTelemetry.Meter);
        }
    }

    [Fact]
    public async Task The_type_tag_carries_the_full_name_so_two_types_with_the_same_short_name_do_not_share_a_series()
    {
        typeof(OneModule.SameNameCommand).Name.ShouldBe(typeof(OtherModule.SameNameCommand).Name);
        typeof(OneModule.SameNameCommand).FullName.ShouldNotBe(typeof(OtherModule.SameNameCommand).FullName);

        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<OneModule.SameNameCommand, string>((_, _) => Task.FromResult<Result<string>>("one"))
            .AddCommandHandler<OtherModule.SameNameCommand, string>((_, _) => Task.FromResult<Result<string>>("other")));
        using var one = new MetricsRecorder(typeof(OneModule.SameNameCommand));
        using var other = new MetricsRecorder(typeof(OtherModule.SameNameCommand));

        await harness.Dispatcher.Send(new OneModule.SameNameCommand(), TestContext.Current.CancellationToken);
        await harness.Dispatcher.Send(new OtherModule.SameNameCommand(), TestContext.Current.CancellationToken);

        one.Of("command.handled").ShouldHaveSingleItem().Type.ShouldBe(typeof(OneModule.SameNameCommand).FullName);
        other.Of("command.handled").ShouldHaveSingleItem().Type.ShouldBe(typeof(OtherModule.SameNameCommand).FullName);
    }

    private static class OneModule
    {
        public sealed record SameNameCommand : ICommand<string>;
    }

    private static class OtherModule
    {
        public sealed record SameNameCommand : ICommand<string>;
    }
}
