using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Application.Tests;

public class CancellationAndExceptionTests
{
    private sealed record CancelBeforeCommand : ICommand<string>;

    private sealed record CancelBeforeQuery : IQuery<string>;

    private sealed record CancelDuringCommand : ICommand<string>;

    private sealed record TokenCommand : ICommand<string>;

    private sealed record TokenQuery : IQuery<string>;

    private sealed record ThrowingQuery : IQuery<string>;

    [Fact]
    public async Task A_command_with_an_already_cancelled_token_does_nothing()
    {
        using var harness = Harness.Create((services, context) => services
            .AddCommandHandler<CancelBeforeCommand, string>((_, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>("unreachable");
            }));
        using var metrics = new MetricsRecorder(typeof(CancelBeforeCommand));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => harness.Dispatcher.Send(new CancelBeforeCommand(), cts.Token));

        harness.Probe.Events.ShouldBeEmpty();
        harness.Audit.Entries.ShouldBeEmpty();
        metrics.Measurements.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_query_with_an_already_cancelled_token_does_nothing()
    {
        using var harness = Harness.Create((services, context) => services
            .AddQueryHandler<CancelBeforeQuery, string>((_, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>("unreachable");
            }));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => harness.Dispatcher.Query(new CancelBeforeQuery(), cts.Token));

        harness.Probe.Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cancelling_while_the_handler_runs_rolls_back_propagates_and_is_not_audited()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<CancelDuringCommand, string>(async (_, ct) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return "unreachable";
            }));
        using var cts = new CancellationTokenSource();

        var running = harness.Dispatcher.Send(new CancelDuringCommand(), cts.Token);
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => running);
        harness.Probe.Events.ShouldBe(["tx:begin", "tx:rollback"]);
        harness.Audit.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_handler_receives_the_callers_token()
    {
        CancellationToken seen = default;
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<TokenCommand, string>((_, ct) =>
            {
                seen = ct;
                return Task.FromResult<Result<string>>("ok");
            }));
        using var cts = new CancellationTokenSource();

        await harness.Dispatcher.Send(new TokenCommand(), cts.Token);

        seen.ShouldBe(cts.Token);
        seen.CanBeCanceled.ShouldBeTrue();
    }

    [Fact]
    public async Task The_query_handler_receives_the_callers_token()
    {
        CancellationToken seen = default;
        using var harness = Harness.Create((services, _) => services
            .AddQueryHandler<TokenQuery, string>((_, ct) =>
            {
                seen = ct;
                return Task.FromResult<Result<string>>("ok");
            }));
        using var cts = new CancellationTokenSource();

        await harness.Dispatcher.Query(new TokenQuery(), cts.Token);

        seen.ShouldBe(cts.Token);
    }

    [Fact]
    public async Task A_query_that_throws_propagates_the_same_exception_and_counts_as_error()
    {
        var failure = new InvalidOperationException("boom");
        using var harness = Harness.Create((services, _) => services
            .AddQueryHandler<ThrowingQuery, string>((_, _) => throw failure));
        using var metrics = new MetricsRecorder(typeof(ThrowingQuery));

        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Query(new ThrowingQuery(), TestContext.Current.CancellationToken));

        thrown.ShouldBeSameAs(failure);
        metrics.Of("query.handled").ShouldHaveSingleItem().Outcome.ShouldBe("error");
    }

    [Fact]
    public async Task Null_requests_are_rejected()
    {
        using var harness = Harness.Create();

        await Should.ThrowAsync<ArgumentNullException>(() => harness.Dispatcher.Send<string>(null!, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentNullException>(() => harness.Dispatcher.Query<string>(null!, TestContext.Current.CancellationToken));
    }
}
