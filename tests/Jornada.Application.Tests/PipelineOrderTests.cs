using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Application.Tests;

/// <summary>
/// The decorators wrap the handler as metrics -> audit -> validation -> transaction -> handler (outermost first); queries only
/// get metrics -> validation -> handler. Each probe event is written by one component, and post-processing events are written on
/// the way out, so their sequence proves the nesting.
/// </summary>
public class PipelineOrderTests
{
    private sealed record OrderOkCommand(string Secret) : ICommand<string>;

    private sealed record OrderFailingCommand(string Secret) : ICommand<string>;

    private sealed record OrderRejectedCommand(string Secret) : ICommand<string>;

    private sealed record OrderQuery(string Secret) : IQuery<string>;

    [Fact]
    public async Task A_command_runs_validation_then_transaction_then_handler_and_unwinds_through_audit_and_metrics()
    {
        using var harness = Harness.Create((services, context) => services
            .AddValidator<OrderOkCommand>(_ => [])
            .AddCommandHandler<OrderOkCommand, string>((command, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>("done");
            }));
        using var metrics = new MetricsRecorder(typeof(OrderOkCommand), m => AddIf(m, "command.handled", harness.Probe, "metrics"));

        var result = await harness.Dispatcher.Send(new OrderOkCommand("x"), TestContext.Current.CancellationToken);

        result.Value.ShouldBe("done");
        harness.Probe.Events.ShouldBe(["validate", "tx:begin", "handler", "tx:commit", "audit", "metrics"]);
    }

    [Fact]
    public async Task A_failed_command_is_rolled_back_but_still_audited_and_measured_after_the_transaction_ends()
    {
        using var harness = Harness.Create((services, context) => services
            .AddValidator<OrderFailingCommand>(_ => [])
            .AddCommandHandler<OrderFailingCommand, string>((command, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>(Error.Conflict("OrderConflict", "Hay un conflicto."));
            }));
        using var metrics = new MetricsRecorder(typeof(OrderFailingCommand), m => AddIf(m, "command.handled", harness.Probe, "metrics"));

        var result = await harness.Dispatcher.Send(new OrderFailingCommand("x"), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        harness.Probe.Events.ShouldBe(["validate", "tx:begin", "handler", "tx:rollback", "audit", "metrics"]);
    }

    [Fact]
    public async Task A_rejected_command_never_reaches_the_transaction_or_the_handler_but_is_audited_and_measured()
    {
        using var harness = Harness.Create((services, context) => services
            .AddValidator<OrderRejectedCommand>(_ => [Error.InvalidField("name", "NameRequired", "El nombre es obligatorio.")])
            .AddCommandHandler<OrderRejectedCommand, string>((command, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>("unreachable");
            }));
        using var metrics = new MetricsRecorder(typeof(OrderRejectedCommand), m => AddIf(m, "command.handled", harness.Probe, "metrics"));

        var result = await harness.Dispatcher.Send(new OrderRejectedCommand("x"), TestContext.Current.CancellationToken);

        result.Error!.Code.ShouldBe(ErrorCodes.ValidationFailed);
        harness.Probe.Events.ShouldBe(["validate", "audit", "metrics"]);
    }

    [Fact]
    public async Task A_query_runs_validation_then_handler_with_no_transaction_and_no_audit()
    {
        using var harness = Harness.Create((services, context) => services
            .AddValidator<OrderQuery>(_ => [])
            .AddQueryHandler<OrderQuery, string>((query, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>("rows");
            }));
        using var metrics = new MetricsRecorder(typeof(OrderQuery), m => AddIf(m, "query.handled", harness.Probe, "metrics"));

        var result = await harness.Dispatcher.Query(new OrderQuery("x"), TestContext.Current.CancellationToken);

        result.Value.ShouldBe("rows");
        harness.Probe.Events.ShouldBe(["validate", "handler", "metrics"]);
        harness.Audit.Entries.ShouldBeEmpty();
    }

    private static void AddIf(RecordedMeasurement measurement, string instrument, Probe probe, string eventName)
    {
        if (measurement.Instrument == instrument)
        {
            probe.Add(eventName);
        }
    }
}
