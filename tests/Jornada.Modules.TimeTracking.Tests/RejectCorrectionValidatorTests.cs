using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The shape of a rejection (BLK-F1-019 part 19d; RN-187): the comment of the worker is required, at most 1,000 characters and well formed, with the
/// rules of every note (06 ENT-PunchNote); the messages never repeat it.
/// </summary>
public sealed class RejectCorrectionValidatorTests
{
    private static readonly UserId Person = UserId.From(Guid.CreateVersion7());

    [Fact]
    public void A_comment_in_the_words_of_the_worker_is_valid()
    {
        Errors("Sí entré a las 9, el reloj de la entrada lo registró. 🕘").ShouldBeEmpty();
        Errors(new string('x', PunchNoteKinds.TextMaxLength)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    public void A_rejection_without_its_comment_is_refused(string? comment) =>
        Errors(comment).ShouldHaveSingleItem().ShouldBe(("comment", "Escribe por qué rechazas la corrección."));

    [Fact]
    public void A_comment_too_long_or_not_well_formed_is_refused_and_the_message_does_not_repeat_it()
    {
        var errors = Errors(new string('x', PunchNoteKinds.TextMaxLength + 1)).ToList();
        errors.ShouldHaveSingleItem().ShouldBe(("comment", "El texto tiene más de 1,000 caracteres."));
        errors.ShouldAllBe(static error => !error.Message.Contains("xxxx", StringComparison.Ordinal));
        Errors("antes \uD83D después").ShouldHaveSingleItem().ShouldBe(("comment", "El texto tiene caracteres que no son válidos."));
    }

    private static IEnumerable<(string Field, string Message)> Errors(string? comment) =>
        new RejectCorrectionValidator().Validate(new RejectCorrectionCommand(Person, Guid.CreateVersion7(), comment))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}
