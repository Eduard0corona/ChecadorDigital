using System.Reflection;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

public class ErrorTests
{
    [Theory]
    [InlineData("ValidationFailed")]
    [InlineData("NotFound")]
    [InlineData("A")]
    [InlineData("Code2Fast")]
    public void Stable_pascal_case_codes_are_accepted(string code)
    {
        new Error(code, "Mensaje.", ErrorType.Failure).Code.ShouldBe(code);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("validationFailed")]
    [InlineData("Not Found")]
    [InlineData("Not_Found")]
    [InlineData("Not-Found")]
    [InlineData("2Fast")]
    [InlineData("Ñandú")]
    [InlineData("NotFound ")]
    public void Codes_that_are_not_pascal_case_without_spaces_are_rejected(string code)
    {
        Should.Throw<ArgumentException>(() => new Error(code, "Mensaje.", ErrorType.Failure));
    }

    [Fact]
    public void Null_code_or_message_and_blank_message_are_rejected()
    {
        Should.Throw<ArgumentNullException>(() => new Error(null!, "Mensaje.", ErrorType.Failure));
        Should.Throw<ArgumentNullException>(() => new Error("Code", null!, ErrorType.Failure));
        Should.Throw<ArgumentException>(() => new Error("Code", "  ", ErrorType.Failure));
    }

    [Fact]
    public void An_undefined_error_type_is_rejected()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new Error("Code", "Mensaje.", (ErrorType)99));
    }

    [Fact]
    public void Each_factory_sets_its_error_type_code_and_message()
    {
        Error.Failure("F", "m").Type.ShouldBe(ErrorType.Failure);
        Error.Validation("V", "m").Type.ShouldBe(ErrorType.Validation);
        Error.NotFound("N", "m").Type.ShouldBe(ErrorType.NotFound);
        Error.Conflict("C", "m").Type.ShouldBe(ErrorType.Conflict);
        Error.Forbidden("O", "m").Type.ShouldBe(ErrorType.Forbidden);
        Error.Unauthorized("U", "m").Type.ShouldBe(ErrorType.Unauthorized);
        Error.BusinessRule("B", "m").Type.ShouldBe(ErrorType.BusinessRule);
        Error.MethodNotAllowed("M", "m").Type.ShouldBe(ErrorType.MethodNotAllowed);
        Error.RateLimited("R", "r").Type.ShouldBe(ErrorType.RateLimited);
        Error.Gone("G", "g").Type.ShouldBe(ErrorType.Gone);

        var error = Error.NotFound("EmployeeNotFound", "No se encontró al trabajador.");
        error.Code.ShouldBe("EmployeeNotFound");
        error.Message.ShouldBe("No se encontró al trabajador.");
        error.FieldErrors.ShouldBeNull();
    }

    [Fact]
    public void A_validation_error_can_carry_messages_per_field_without_input_values()
    {
        var fields = new Dictionary<string, string[]>
        {
            ["email"] = ["El correo no tiene un formato válido."],
            ["name"] = ["El nombre es obligatorio.", "El nombre es demasiado corto."],
        };

        var error = Error.Validation("ValidationFailed", "Uno o más campos no son válidos.", fields);

        error.Type.ShouldBe(ErrorType.Validation);
        error.FieldErrors.ShouldNotBeNull();
        error.FieldErrors["name"].Length.ShouldBe(2);
        error.FieldErrors["email"].ShouldBe(["El correo no tiene un formato válido."]);
    }

    [Fact]
    public void InvalidField_builds_a_validation_error_about_one_field()
    {
        var error = Error.InvalidField("clientPunchId", "ClientPunchIdRequired", "El identificador es obligatorio.");

        error.Type.ShouldBe(ErrorType.Validation);
        error.Code.ShouldBe("ClientPunchIdRequired");
        error.FieldErrors.ShouldNotBeNull();
        error.FieldErrors.Keys.ShouldBe(["clientPunchId"]);
        error.FieldErrors["clientPunchId"].ShouldBe(["El identificador es obligatorio."]);
        Should.Throw<ArgumentException>(() => Error.InvalidField(" ", "Code", "m"));
    }

    [Fact]
    public void Per_field_errors_are_only_allowed_on_validation_errors()
    {
        var fields = new Dictionary<string, string[]> { ["a"] = ["m"] };

        Should.Throw<ArgumentException>(() => new Error("Code", "m", ErrorType.NotFound, fields));
        Should.Throw<ArgumentNullException>(() => Error.Validation("Code", "m", null!));
    }

    [Fact]
    public void The_text_of_an_error_shows_code_and_message_but_does_not_dump_the_per_field_messages()
    {
        var fields = new Dictionary<string, string[]> { ["curp"] = ["Detalle por campo."] };
        var error = Error.Validation("ValidationFailed", "Uno o más campos no son válidos.", fields);

        var text = error.ToString();

        text.ShouldContain("ValidationFailed");
        text.ShouldContain("Uno o más campos no son válidos.");
        text.ShouldNotContain("Detalle por campo.");
    }

    [Fact]
    public void An_error_carries_a_stable_reason_only_when_it_is_given_one()
    {
        var error = Error.Conflict("PunchNotRecorded", "Tu marcaje no se registró.");
        error.Reason.ShouldBeNull();

        var refused = error.WithReason("ChannelNotAllowed");
        (refused.Code, refused.Message, refused.Type, refused.Reason).ShouldBe(("PunchNotRecorded", "Tu marcaje no se registró.", ErrorType.Conflict, "ChannelNotAllowed"));
        error.Reason.ShouldBeNull("a copy: the original keeps no reason");
        refused.ShouldNotBe(error);
        refused.ShouldBe(error.WithReason("ChannelNotAllowed"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("channelNotAllowed")]
    [InlineData("Channel Not Allowed")]
    [InlineData("Canal_Web")]
    public void A_reason_that_is_not_pascal_case_is_rejected(string reason)
    {
        Should.Throw<ArgumentException>(() => Error.Conflict("PunchNotRecorded", "m").WithReason(reason));
        Should.Throw<ArgumentNullException>(() => Error.Conflict("PunchNotRecorded", "m").WithReason(null!));
    }

    [Fact]
    public void An_error_carries_the_id_of_what_it_left_recorded_only_when_it_is_given_one()
    {
        var attempt = Guid.CreateVersion7();
        var error = Error.Conflict("PunchNotRecorded", "Tu marcaje no se registró.").WithReason("InactiveEmployment");
        error.Reference.ShouldBeNull();

        var recorded = error.WithReference("attemptId", attempt);
        recorded.Reference.ShouldBe(new ErrorReference("attemptId", attempt));
        (recorded.Code, recorded.Message, recorded.Type, recorded.Reason).ShouldBe(("PunchNotRecorded", "Tu marcaje no se registró.", ErrorType.Conflict, "InactiveEmployment"));
        error.Reference.ShouldBeNull("a copy: the original names nothing");
        recorded.ShouldBe(error.WithReference("attemptId", attempt));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("AttemptId")]
    [InlineData("attempt_id")]
    [InlineData("attempt id")]
    [InlineData("code")]
    [InlineData("reason")]
    [InlineData("detail")]
    [InlineData("traceId")]
    public void A_reference_that_is_not_camel_case_or_is_a_member_of_problem_details_is_rejected(string name)
    {
        Should.Throw<ArgumentException>(() => Error.Conflict("PunchNotRecorded", "m").WithReference(name, Guid.CreateVersion7()));
    }

    [Fact]
    public void A_reference_names_something_recorded()
    {
        Should.Throw<ArgumentException>(() => Error.Conflict("PunchNotRecorded", "m").WithReference("attemptId", Guid.Empty));
        Should.Throw<ArgumentNullException>(() => Error.Conflict("PunchNotRecorded", "m").WithReference(null!, Guid.CreateVersion7()));
    }

    [Fact]
    public void Generic_error_codes_have_the_stable_values_of_the_api_catalogue_and_a_valid_format()
    {
        ErrorCodes.ValidationFailed.ShouldBe("ValidationFailed");
        ErrorCodes.Unauthenticated.ShouldBe("Unauthenticated");
        ErrorCodes.Forbidden.ShouldBe("Forbidden");
        ErrorCodes.NotFound.ShouldBe("NotFound");

        var constants = typeof(ErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();
        constants.ShouldNotBeEmpty();
        constants.ShouldAllBe(code => new Error(code, "m", ErrorType.Failure).Code == code);
    }
}
