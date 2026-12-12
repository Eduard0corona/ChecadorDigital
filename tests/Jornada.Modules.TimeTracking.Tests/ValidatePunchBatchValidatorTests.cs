using Jornada.Application.Authorization;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The shape of a validation in batch (BLK-F1-018 part 18c-3; RN-206): 1 to 50 punches, each named once, and one optional comment with the rules of the
/// single validation (06 ENT-PunchNote); the messages never repeat the comment.
/// </summary>
public sealed class ValidatePunchBatchValidatorTests
{
    private static readonly UserId Person = UserId.From(Guid.CreateVersion7());

    [Fact]
    public void One_punch_and_fifty_punches_with_or_without_a_comment_are_valid()
    {
        Errors(Ids(1), null).ShouldBeEmpty();
        Errors(Ids(ValidatePunchBatchHandler.MaxItems), "Incapacidades confirmadas con RH. 🩺").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void A_batch_without_punches_or_with_more_than_fifty_is_refused(int count) =>
        Errors(Ids(count), null).ShouldHaveSingleItem().ShouldBe(("punchIds", "Envía de 1 a 50 marcajes."));

    [Fact]
    public void A_punch_named_twice_is_refused()
    {
        var ids = Ids(3);
        Errors([.. ids, ids[1]], null).ShouldHaveSingleItem().ShouldBe(("punchIds", "Un marcaje aparece más de una vez."));
    }

    [Fact]
    public void The_comment_follows_the_rules_of_a_single_validation_and_the_message_does_not_repeat_it()
    {
        Errors(Ids(2), "   ").ShouldHaveSingleItem().ShouldBe(("comment", "Escribe el comentario o no lo envíes."));
        var errors = Errors(Ids(2), new string('x', PunchNoteKinds.TextMaxLength + 1)).ToList();
        errors.ShouldHaveSingleItem().ShouldBe(("comment", "El texto tiene más de 1,000 caracteres."));
        errors.ShouldAllBe(static error => !error.Message.Contains("xxxx", StringComparison.Ordinal));
        Errors(Ids(2), "antes \uD83D después").ShouldHaveSingleItem().ShouldBe(("comment", "El texto tiene caracteres que no son válidos."));
    }

    [Fact]
    public void A_batch_of_the_wrong_size_with_a_wrong_comment_answers_both_fields() =>
        Errors(Ids(0), "  ").Select(static error => error.Field).ShouldBe(["punchIds", "comment"]);

    private static Guid[] Ids(int count) => [.. Enumerable.Range(0, count).Select(static _ => Guid.CreateVersion7())];

    private static IEnumerable<(string Field, string Message)> Errors(IReadOnlyList<Guid> ids, string? comment) =>
        new ValidatePunchBatchValidator().Validate(new ValidatePunchBatchCommand(Person, EmployeeScope.WholeTenant, ids, comment))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}
