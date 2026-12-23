using Jornada.Application.Authorization;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>
/// The shape of the body of <c>/resolve</c> (BLK-F1-028 part 28f-1b-2; 07: "con <c>resolutionCode = NoChangeNeeded</c> y explicación", <c>PA-028-15</c>):
/// a code of 06 written exactly, the explanation required with <c>NoChangeNeeded</c> and refused with the other code, and never its text in a message.
/// </summary>
public sealed class ResolveObjectionCaseValidatorTests
{
    private const string Explanation = "Los marcajes coinciden con la bitácora.";

    [Theory]
    [InlineData("NoChangeNeeded", Explanation)]
    [InlineData("CorrectionsResolved", null)]
    public void PA_028_15_a_close_without_changes_with_its_explanation_or_with_corrections_without_one_is_well_formed(string code, string? explanation) =>
        Validate(code, explanation).ShouldBeEmpty();

    [Theory]
    [InlineData(null, Explanation, "resolutionCode")]
    [InlineData("noChangeNeeded", Explanation, "resolutionCode")]
    [InlineData("1", Explanation, "resolutionCode")]
    [InlineData("NoChangeNeeded", null, "explanation")]
    [InlineData("NoChangeNeeded", " \t ", "explanation")]
    [InlineData("CorrectionsResolved", Explanation, "explanation")]
    [InlineData("CorrectionsResolved", "", "explanation")]
    public void PA_028_15_a_body_out_of_its_shape_names_its_field_and_never_its_text(string? code, string? explanation, string field)
    {
        var error = Validate(code, explanation).ShouldHaveSingleItem();
        (error.Code, error.FieldErrors!.Keys.Single()).ShouldBe((ErrorCodes.ValidationFailed, field));
        error.FieldErrors.Values.SelectMany(static messages => messages).ShouldAllBe(message => string.IsNullOrWhiteSpace(explanation) || !message.Contains(explanation));
    }

    [Fact]
    public void A_lone_surrogate_has_no_UTF_8_so_its_commitment_could_not_prove_the_text_and_it_is_refused() =>
        Validate("NoChangeNeeded", "Sin par: " + '\ud800').ShouldHaveSingleItem().FieldErrors!.Keys.ShouldBe(["explanation"]);

    [Fact]
    public void PA_028_15_the_explanation_fits_the_note_of_one_thousand_characters_and_no_more() =>
        (Validate("NoChangeNeeded", new string('x', 1000)).Count, Validate("NoChangeNeeded", new string('x', 1001)).Count).ShouldBe((0, 1));

    private static IReadOnlyList<Error> Validate(string? code, string? explanation) =>
        new ResolveObjectionCaseValidator().Validate(
            new ResolveObjectionCaseCommand(UserId.From(Guid.CreateVersion7()), EmployeeScope.Nothing, Guid.CreateVersion7(), code, explanation));
}
