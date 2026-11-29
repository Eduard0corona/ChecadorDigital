using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Application.Tests;

/// <summary>
/// The dispatcher reports every command that fails or throws to the unit of work (<see cref="IUnitOfWork.OnCommandFailed"/>), wherever in the pipeline:
/// a command joined to an outer transaction that a validator rejects never reaches the transaction decorator, and must still make that transaction
/// rollback-only (point 3; BLK-F0-005).
/// </summary>
public class FailedCommandReportTests
{
    private sealed record OkCommand : ICommand<string>;

    private sealed record RejectedCommand : ICommand<string>;

    private sealed record FailingCommand : ICommand<string>;

    private sealed record ThrowingCommand : ICommand<string>;

    private sealed record SomeQuery : IQuery<string>;

    private sealed record UnhandledCommand : ICommand<string>;

    [Fact]
    public async Task A_command_rejected_by_a_validator_failed_by_its_handler_or_that_throws_is_reported_and_a_successful_one_is_not()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<OkCommand, string>((_, _) => Task.FromResult<Result<string>>("ok"))
            .AddCommandHandler<RejectedCommand, string>((_, _) => Task.FromResult<Result<string>>("never runs"))
            .AddValidator<RejectedCommand>(_ => [Error.InvalidField("curp", "CurpInvalid", "La CURP no es válida.")])
            .AddCommandHandler<FailingCommand, string>((_, _) => Task.FromResult<Result<string>>(Error.Conflict("SampleConflict", "No se pudo completar.")))
            .AddCommandHandler<ThrowingCommand, string>((_, _) => throw new InvalidOperationException("the handler throws"))
            .AddQueryHandler<SomeQuery, string>((_, _) => Task.FromResult<Result<string>>(Error.NotFound(ErrorCodes.NotFound, "No existe."))));
        var unitOfWork = (RecordingUnitOfWork)harness.Services.GetRequiredService<IUnitOfWork>();
        var ct = TestContext.Current.CancellationToken;

        await harness.Dispatcher.Send(new OkCommand(), ct);
        unitOfWork.FailedCommands.ShouldBe(0);

        (await harness.Dispatcher.Send(new RejectedCommand(), ct)).IsFailure.ShouldBeTrue();
        unitOfWork.FailedCommands.ShouldBe(1, "rejected before the transaction decorator");

        await harness.Dispatcher.Send(new FailingCommand(), ct);
        unitOfWork.FailedCommands.ShouldBe(2);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.Dispatcher.Send(new ThrowingCommand(), ct));
        unitOfWork.FailedCommands.ShouldBe(3);

        await harness.Dispatcher.Query(new SomeQuery(), ct);
        unitOfWork.FailedCommands.ShouldBe(3, "a query has no transaction to protect");
    }

    [Fact]
    public async Task A_command_whose_handler_cannot_be_resolved_or_whose_token_is_cancelled_is_reported_too()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<OkCommand, string>((_, _) => Task.FromResult<Result<string>>("ok")));
        var unitOfWork = (RecordingUnitOfWork)harness.Services.GetRequiredService<IUnitOfWork>();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<InvalidOperationException>(() => harness.Dispatcher.Send(new UnhandledCommand(), TestContext.Current.CancellationToken));
        unitOfWork.FailedCommands.ShouldBe(1, "the resolution of the handler throws inside the report");

        await Should.ThrowAsync<OperationCanceledException>(() => harness.Dispatcher.Send(new OkCommand(), cancelled.Token));
        unitOfWork.FailedCommands.ShouldBe(2, "so does the cancellation check");
    }
}
