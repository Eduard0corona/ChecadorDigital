using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Application.Tests;

public class ValidationTests
{
    private const string Secret = "GAPA800101HDFRRN09";

    private sealed record ValidatedCommand(string Curp, string Name) : ICommand<string>;

    private sealed record UnvalidatedCommand(string Name) : ICommand<string>;

    private sealed record ValidatedQuery(string Curp) : IQuery<string>;

    [Fact]
    public async Task A_broken_rule_returns_ValidationFailed_without_calling_the_handler_or_the_transaction()
    {
        using var harness = Harness.Create((services, context) => services
            .AddValidator<ValidatedCommand>(_ => [Error.InvalidField("name", "NameRequired", "El nombre es obligatorio.")])
            .AddCommandHandler<ValidatedCommand, string>((_, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>("unreachable");
            }));

        var result = await harness.Dispatcher.Send(new ValidatedCommand(Secret, string.Empty), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(ErrorCodes.ValidationFailed);
        result.Error.Type.ShouldBe(ErrorType.Validation);
        harness.Probe.Events.ShouldNotContain("handler");
        harness.Probe.Events.ShouldNotContain("tx:begin");
    }

    [Fact]
    public async Task Errors_of_all_validators_are_merged_per_field_and_general_errors_go_under_the_empty_field()
    {
        using var harness = Harness.Create((services, _) => services
            .AddValidator<ValidatedCommand>(
                _ => [Error.InvalidField("name", "NameRequired", "El nombre es obligatorio."), Error.InvalidField("curp", "CurpInvalid", "La CURP no es válida.")],
                "first")
            .AddValidator<ValidatedCommand>(
                _ => [Error.InvalidField("name", "NameTooShort", "El nombre es demasiado corto."), Error.Validation("RuleSetBroken", "El conjunto de reglas no se cumple.")],
                "second")
            .AddCommandHandler<ValidatedCommand, string>((_, _) => Task.FromResult<Result<string>>("unreachable")));

        var result = await harness.Dispatcher.Send(new ValidatedCommand(Secret, string.Empty), TestContext.Current.CancellationToken);

        harness.Probe.Events.Take(2).ShouldBe(["first", "second"]);
        var fields = result.Error!.FieldErrors!;
        fields["name"].ShouldBe(["El nombre es obligatorio.", "El nombre es demasiado corto."]);
        fields["curp"].ShouldBe(["La CURP no es válida."]);
        fields[string.Empty].ShouldBe(["El conjunto de reglas no se cumple."]);
        fields.Count.ShouldBe(3);
    }

    // Error.Validation accepts an empty dictionary: without this rule the request was rejected with a 400 that said nothing.
    [Fact]
    public async Task An_error_with_no_field_messages_keeps_its_own_message_under_the_empty_field()
    {
        using var harness = Harness.Create((services, _) => services
            .AddValidator<ValidatedCommand>(_ =>
            [
                Error.Validation("EmptyFields", "La regla de periodo no se cumple.", new Dictionary<string, string[]>()),
                Error.Validation("EmptyLists", "La regla de horario no se cumple.", new Dictionary<string, string[]> { ["shift"] = [] }),
            ])
            .AddCommandHandler<ValidatedCommand, string>((_, _) => Task.FromResult<Result<string>>("unreachable")));

        var result = await harness.Dispatcher.Send(new ValidatedCommand(Secret, "Ana"), TestContext.Current.CancellationToken);

        result.Error!.Code.ShouldBe(ErrorCodes.ValidationFailed);
        var fields = result.Error.FieldErrors!;
        fields[string.Empty].ShouldBe(["La regla de periodo no se cumple.", "La regla de horario no se cumple."]);
        fields.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_validation_error_never_echoes_the_command_content()
    {
        using var harness = Harness.Create((services, _) => services
            .AddValidator<ValidatedCommand>(_ => [Error.InvalidField("curp", "CurpInvalid", "La CURP no es válida.")])
            .AddCommandHandler<ValidatedCommand, string>((_, _) => Task.FromResult<Result<string>>("unreachable")));

        var result = await harness.Dispatcher.Send(new ValidatedCommand(Secret, "Ana"), TestContext.Current.CancellationToken);

        var everything = string.Join('|', result.Error!.Code, result.Error.Message, string.Join('|', result.Error.FieldErrors!.SelectMany(f => f.Value.Prepend(f.Key))));
        everything.ShouldNotContain(Secret);
        everything.ShouldNotContain("Ana");
    }

    [Fact]
    public async Task Validators_that_find_nothing_let_the_command_through()
    {
        using var harness = Harness.Create((services, _) => services
            .AddValidator<ValidatedCommand>(_ => [])
            .AddCommandHandler<ValidatedCommand, string>((command, _) => Task.FromResult<Result<string>>($"hello {command.Name}")));

        var result = await harness.Dispatcher.Send(new ValidatedCommand(Secret, "Ana"), TestContext.Current.CancellationToken);

        result.Value.ShouldBe("hello Ana");
    }

    [Fact]
    public async Task A_request_without_validators_goes_straight_to_the_handler()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<UnvalidatedCommand, string>((command, _) => Task.FromResult<Result<string>>($"hello {command.Name}")));

        var result = await harness.Dispatcher.Send(new UnvalidatedCommand("Ana"), TestContext.Current.CancellationToken);

        result.Value.ShouldBe("hello Ana");
    }

    [Fact]
    public async Task A_validator_for_one_command_does_not_run_for_another()
    {
        using var harness = Harness.Create((services, _) => services
            .AddValidator<ValidatedCommand>(_ => [Error.InvalidField("name", "NameRequired", "El nombre es obligatorio.")])
            .AddCommandHandler<UnvalidatedCommand, string>((_, _) => Task.FromResult<Result<string>>("ok")));

        var result = await harness.Dispatcher.Send(new UnvalidatedCommand("Ana"), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        harness.Probe.Events.ShouldNotContain("validate");
    }

    [Fact]
    public async Task Queries_are_validated_too()
    {
        using var harness = Harness.Create((services, context) => services
            .AddValidator<ValidatedQuery>(_ => [Error.InvalidField("curp", "CurpInvalid", "La CURP no es válida.")])
            .AddQueryHandler<ValidatedQuery, string>((_, _) =>
            {
                context.Probe.Add("handler");
                return Task.FromResult<Result<string>>("unreachable");
            }));

        var result = await harness.Dispatcher.Query(new ValidatedQuery(Secret), TestContext.Current.CancellationToken);

        result.Error!.Code.ShouldBe(ErrorCodes.ValidationFailed);
        harness.Probe.Events.ShouldNotContain("handler");
    }
}
