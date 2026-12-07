using Jornada.Application.Authorization;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The shape of a decision of a reviewer (BLK-F1-018 part 18c-1; RN-180): the comment of a validation is optional and the reason of a reopening is required,
/// each a text of at most 1,000 characters that has UTF-8 (06 ENT-PunchNote); the messages never repeat the text.
/// </summary>
public sealed class ReviewPunchValidatorTests
{
    private static readonly UserId Person = UserId.From(Guid.CreateVersion7());

    [Fact]
    public void A_validation_without_a_comment_is_valid_and_one_with_a_comment_too()
    {
        Errors(PunchStatusChangeReason.ReviewValidated, null).ShouldBeEmpty();
        Errors(PunchStatusChangeReason.ReviewValidated, "Revisé la incapacidad: el marcaje es correcto. 🩺").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void A_comment_sent_without_text_is_refused_rather_than_kept_empty(string comment) =>
        Errors(PunchStatusChangeReason.ReviewValidated, comment).ShouldHaveSingleItem().ShouldBe(("comment", "Escribe el comentario o no lo envíes."));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void A_reopening_without_a_reason_is_refused(string? reason) =>
        Errors(PunchStatusChangeReason.ReviewReopened, reason).ShouldHaveSingleItem().ShouldBe(("reason", "Escribe el motivo para reabrir la revisión."));

    [Theory]
    [InlineData(nameof(PunchStatusChangeReason.ReviewValidated), "comment")]
    [InlineData(nameof(PunchStatusChangeReason.ReviewReopened), "reason")]
    public void The_text_has_at_most_1000_characters_as_the_column_counts_them(string change, string field)
    {
        Errors(change, new string('a', PunchNoteKinds.TextMaxLength)).ShouldBeEmpty();
        Errors(change, new string('a', PunchNoteKinds.TextMaxLength + 1)).ShouldHaveSingleItem().ShouldBe((field, "El texto tiene más de 1,000 caracteres."));

        // nvc(1000) counts UTF-16 code units: an emoji outside the basic plane takes two of them.
        Errors(change, string.Concat(Enumerable.Repeat("🩺", 500))).ShouldBeEmpty();
        Errors(change, string.Concat(Enumerable.Repeat("🩺", 500)) + "a").ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(nameof(PunchStatusChangeReason.ReviewValidated), "comment")]
    [InlineData(nameof(PunchStatusChangeReason.ReviewReopened), "reason")]
    public void A_text_with_a_lone_surrogate_is_refused_because_it_has_no_UTF8(string change, string field) =>
        Errors(change, "antes \uD83D después").ShouldHaveSingleItem().ShouldBe((field, "El texto tiene caracteres que no son válidos."));

    [Theory]
    [InlineData(nameof(PunchStatusChangeReason.AsyncSignalEscalation))]
    [InlineData(nameof(PunchStatusChangeReason.AutoRevalidated))]
    [InlineData(nameof(PunchStatusChangeReason.InvalidatedByCorrection))]
    public void Only_a_validation_or_a_reopening_is_a_decision_of_a_reviewer(string change) =>
        Should.Throw<ArgumentException>(() => Errors(change, null).ToList());

    private static IEnumerable<(string Field, string Message)> Errors(string change, string? note) =>
        Errors(Enum.Parse<PunchStatusChangeReason>(change), note);

    private static IEnumerable<(string Field, string Message)> Errors(PunchStatusChangeReason change, string? note) =>
        new ReviewPunchValidator().Validate(new ReviewPunchCommand(Person, EmployeeScope.WholeTenant, Guid.CreateVersion7(), change, note))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}
