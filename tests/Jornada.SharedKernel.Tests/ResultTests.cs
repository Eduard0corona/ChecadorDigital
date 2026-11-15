using Shouldly;

namespace Jornada.SharedKernel.Tests;

public class ResultTests
{
    private static readonly Error Boom = Error.Conflict("SomethingConflicts", "Algo entra en conflicto.");

    [Fact]
    public void A_successful_result_has_no_error()
    {
        var result = Result.Success();

        result.IsSuccess.ShouldBeTrue();
        result.IsFailure.ShouldBeFalse();
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void A_failed_result_carries_its_error()
    {
        var result = Result.Failure(Boom);

        result.IsSuccess.ShouldBeFalse();
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeSameAs(Boom);
    }

    [Fact]
    public void Failing_with_a_null_error_is_rejected()
    {
        Should.Throw<ArgumentNullException>(() => Result.Failure(null!));
        Should.Throw<ArgumentNullException>(() => Result.Failure<int>(null!));
    }

    [Fact]
    public void A_successful_result_with_value_exposes_it()
    {
        var result = Result.Success(42);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(42);
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void Reading_the_value_of_a_failed_result_throws()
    {
        var result = Result.Failure<int>(Boom);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeSameAs(Boom);
        Should.Throw<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void A_failed_result_never_hands_out_a_default_value_even_for_reference_types()
    {
        var result = Result.Failure<string>(Boom);

        Should.Throw<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void A_value_converts_implicitly_to_a_successful_result()
    {
        Result<string> result = "ok";

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe("ok");
    }

    [Fact]
    public void An_error_converts_implicitly_to_a_failed_result()
    {
        Result<string> result = Boom;

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeSameAs(Boom);
    }

    [Fact]
    public void Implicit_conversions_work_as_return_values()
    {
        Divide(10, 2).Value.ShouldBe(5);
        Divide(1, 0).Error!.Code.ShouldBe("DivisionByZero");
    }

    [Fact]
    public void A_null_value_is_still_a_success()
    {
        var result = Result.Success<string?>(null);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
    }

    [Fact]
    public void Unit_is_the_value_of_commands_that_return_nothing()
    {
        var result = Result.Success(Unit.Value);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(default);
    }

    [Fact]
    public void After_checking_IsFailure_the_error_is_known_to_be_non_null()
    {
        Result result = Result.Failure(Boom);

        // Compiles without a nullable warning (warnings are errors) only thanks to [MemberNotNullWhen].
        var code = result.IsFailure ? result.Error.Code : "none";

        code.ShouldBe("SomethingConflicts");
    }

    private static Result<int> Divide(int dividend, int divisor) =>
        divisor == 0 ? Error.Failure("DivisionByZero", "No se puede dividir entre cero.") : dividend / divisor;
}
