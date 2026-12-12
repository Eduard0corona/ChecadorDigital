using Jornada.Application.Authorization;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The shape of a resolution (BLK-F1-019 part 19g; RN-164): the justification of HR and the evidence described in words are required, at most 1,000
/// characters and well formed, with the rules of every note (06 ENT-PunchNote); the messages never repeat the texts.
/// </summary>
public sealed class ResolveCorrectionValidatorTests
{
    private const string Justification = "El reloj del acceso registró la entrada a las 08:45.";

    private const string Evidence = "Bitácora del acceso principal del 15 de enero, folio 2231.";

    private static readonly UserId Person = UserId.From(Guid.CreateVersion7());

    [Fact]
    public void A_justification_and_an_evidence_in_words_are_valid()
    {
        Errors(Justification, Evidence).ShouldBeEmpty();
        Errors(new string('x', PunchNoteKinds.TextMaxLength), new string('y', PunchNoteKinds.TextMaxLength)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    public void A_resolution_without_its_texts_is_refused_by_each_field(string? text)
    {
        Errors(text, Evidence).ShouldHaveSingleItem().ShouldBe(("justification", "Escribe por qué aplicas la corrección sin la aceptación del trabajador."));
        Errors(Justification, text).ShouldHaveSingleItem().ShouldBe(("evidenceText", "Describe la evidencia que respalda la corrección."));
    }

    [Fact]
    public void A_text_too_long_or_not_well_formed_is_refused_and_the_message_does_not_repeat_it()
    {
        var errors = Errors(new string('x', PunchNoteKinds.TextMaxLength + 1), new string('y', PunchNoteKinds.TextMaxLength + 1)).ToList();
        errors.ShouldBe([("justification", "El texto tiene más de 1,000 caracteres."), ("evidenceText", "El texto tiene más de 1,000 caracteres.")]);
        errors.ShouldAllBe(static error => !error.Message.Contains("xxxx", StringComparison.Ordinal) && !error.Message.Contains("yyyy", StringComparison.Ordinal));

        // A lone surrogate does not survive JSON, so only here: its text has no UTF-8 for the commitment to prove.
        Errors("antes \uD83D después", Evidence).ShouldHaveSingleItem().ShouldBe(("justification", "El texto tiene caracteres que no son válidos."));
        Errors(Justification, "texto \uD800 roto").ShouldHaveSingleItem().ShouldBe(("evidenceText", "El texto tiene caracteres que no son válidos."));
    }

    private static IEnumerable<(string Field, string Message)> Errors(string? justification, string? evidence) =>
        new ResolveCorrectionValidator()
            .Validate(new ResolveCorrectionCommand(Person, EmployeeScope.WholeTenant, Guid.CreateVersion7(), justification, evidence, AuthenticatedAt: null))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}
