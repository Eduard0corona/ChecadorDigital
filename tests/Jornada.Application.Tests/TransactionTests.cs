using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Application.Tests;

public class TransactionTests
{
    private sealed record TxSuccessCommand : ICommand<int>;

    private sealed record TxFailureCommand : ICommand<int>;

    private sealed record TxThrowingCommand : ICommand<int>;

    private sealed record TxQuery : IQuery<int>;

    [Fact]
    public async Task A_successful_command_runs_inside_the_transaction_and_commits()
    {
        using var harness = Harness.Create((services, context) => services
            .AddCommandHandler<TxSuccessCommand, int>((_, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<int>>(7);
            }));

        var result = await harness.Dispatcher.Send(new TxSuccessCommand(), TestContext.Current.CancellationToken);

        result.Value.ShouldBe(7);
        harness.Probe.Events.Where(e => e.StartsWith("tx:", StringComparison.Ordinal) || e == "handler")
            .ShouldBe(["tx:begin", "handler", "tx:commit"]);
    }

    [Fact]
    public async Task A_failed_result_rolls_back_and_is_returned_untouched()
    {
        var error = Error.Conflict("TxConflict", "Hay un conflicto.");
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<TxFailureCommand, int>((_, _) => Task.FromResult<Result<int>>(error)));

        var result = await harness.Dispatcher.Send(new TxFailureCommand(), TestContext.Current.CancellationToken);

        result.Error.ShouldBeSameAs(error);
        harness.Probe.Events.ShouldContain("tx:rollback");
        harness.Probe.Events.ShouldNotContain("tx:commit");
    }

    [Fact]
    public async Task An_exception_rolls_back_and_propagates_as_the_same_instance()
    {
        var failure = new InvalidOperationException("boom");
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<TxThrowingCommand, int>((_, _) => throw failure));

        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Send(new TxThrowingCommand(), TestContext.Current.CancellationToken));

        thrown.ShouldBeSameAs(failure);
        harness.Probe.Events.ShouldContain("tx:rollback");
        harness.Probe.Events.ShouldNotContain("tx:commit");
    }

    [Fact]
    public async Task Queries_never_open_a_transaction()
    {
        using var harness = Harness.Create((services, _) => services
            .AddQueryHandler<TxQuery, int>((_, _) => Task.FromResult<Result<int>>(1)));

        await harness.Dispatcher.Query(new TxQuery(), TestContext.Current.CancellationToken);

        harness.Probe.Events.ShouldNotContain("tx:begin");
    }

    [Fact]
    public async Task Without_a_registered_unit_of_work_a_command_fails_closed_before_anything_runs()
    {
        // Fail-open guard (review finding 5.6/7.9): there is no pass-through default, so a host that forgot the real unit of work
        // gets a clear error instead of commands running with no transaction.
        using var harness = Harness.Create(
            (services, context) => services.AddCommandHandler<TxSuccessCommand, int>((_, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<int>>(3);
            }),
            recordingUnitOfWork: false);

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Send(new TxSuccessCommand(), TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("IUnitOfWork");
        exception.Message.ShouldContain("AddPassThroughUnitOfWork");
        harness.Probe.Events.ShouldBeEmpty("neither the handler, nor a transaction, nor the audit decorator may have run");
        harness.Audit.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_registered_unit_of_work_a_command_that_would_be_rejected_by_validation_still_fails_closed()
    {
        // The check does not depend on the command being valid: the misconfiguration surfaces on the first command of any kind.
        using var harness = Harness.Create(
            (services, _) => services
                .AddValidator<TxSuccessCommand>(_ => [Error.InvalidField("name", "TxInvalid", "No es válido.")])
                .AddCommandHandler<TxSuccessCommand, int>((_, _) => Task.FromResult<Result<int>>(3)),
            recordingUnitOfWork: false);

        await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Send(new TxSuccessCommand(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Without_a_registered_unit_of_work_queries_still_work_because_they_need_no_transaction()
    {
        using var harness = Harness.Create(
            (services, _) => services.AddQueryHandler<TxQuery, int>((_, _) => Task.FromResult<Result<int>>(1)),
            recordingUnitOfWork: false);

        var result = await harness.Dispatcher.Query(new TxQuery(), TestContext.Current.CancellationToken);

        result.Value.ShouldBe(1);
    }

    [Fact]
    public async Task The_pass_through_unit_of_work_runs_the_command_with_no_transaction_only_when_a_test_opts_in()
    {
        using var harness = Harness.Create(
            (services, _) => services
                .AddPassThroughUnitOfWork()
                .AddCommandHandler<TxSuccessCommand, int>((_, _) => Task.FromResult<Result<int>>(3)),
            recordingUnitOfWork: false);

        var result = await harness.Dispatcher.Send(new TxSuccessCommand(), TestContext.Current.CancellationToken);

        result.Value.ShouldBe(3);
        harness.Services.GetRequiredService<IUnitOfWork>().GetType().Name.ShouldBe("PassThroughUnitOfWork");
    }
}
