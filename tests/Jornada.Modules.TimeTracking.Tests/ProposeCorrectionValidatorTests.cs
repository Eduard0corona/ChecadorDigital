using System.Text.Json.Nodes;
using Jornada.Application.Authorization;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The reason of a proposal of the employer (BLK-F1-019 part 19c-2; RN-160: "motivo de catálogo + texto obligatorios") and what a correction writes in the
/// chain of its worker (06 §5.3): a code of the catalogue named exactly, a text that is not blank, of at most 1,000 characters and with UTF-8; the messages
/// never repeat the value. The bodies of the chain carry the commitment of a text, never the text.
/// </summary>
public sealed class ProposeCorrectionValidatorTests
{
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly UserId Person = UserId.From(Guid.CreateVersion7());

    [Fact]
    public void RN_160_a_proposal_with_its_reason_of_the_catalogue_and_its_text_is_valid()
    {
        foreach (var code in Enum.GetNames<CorrectionReason>())
        {
            Errors(code, "El trabajador avisó que olvidó marcar. 📞").ShouldBeEmpty(code);
        }

        Errors("Other", new string('a', 1000)).ShouldBeEmpty("1,000 UTF-16 code units, as the column counts them");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3")]
    [InlineData("forgottopunch")]
    [InlineData(" ForgotToPunch")]
    [InlineData("Olvido")]
    public void RN_160_a_reason_outside_the_catalogue_or_a_number_is_refused_without_repeating_it(string? code) =>
        Errors(code, "Olvidó marcar.").ShouldHaveSingleItem()
            .ShouldBe(("reasonCode", "Indica el motivo: ForgotToPunch, NoSignal, AppFailure, KioskFailure u Other."));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void RN_160_a_proposal_without_the_text_of_its_reason_is_refused(string? text) =>
        Errors("ForgotToPunch", text).ShouldHaveSingleItem().ShouldBe(("reasonText", "Escribe el motivo de la corrección."));

    [Fact]
    public void A_text_too_long_or_without_UTF_8_is_refused_without_repeating_it()
    {
        Errors("ForgotToPunch", new string('a', 1001)).ShouldHaveSingleItem().ShouldBe(("reasonText", "El texto tiene más de 1,000 caracteres."));
        Errors("ForgotToPunch", string.Concat(Enumerable.Repeat("🚪", 500)) + "a")
            .ShouldHaveSingleItem().ShouldBe(("reasonText", "El texto tiene más de 1,000 caracteres."), "an emoji counts two code units");
        Errors("ForgotToPunch", "antes \uD83D después").ShouldHaveSingleItem().ShouldBe(("reasonText", "El texto tiene caracteres que no son válidos."));
    }

    [Fact]
    public void The_errors_of_the_change_and_of_the_reason_come_together()
    {
        var request = new CorrectionProposalRequest(null, null, null, null, null, null, null);
        Validate(request).Select(static error => error.Field).ShouldBe(["employeeId", "workdayDate", "kind", "reasonCode", "reasonText"], ignoreOrder: true);
    }

    [Fact]
    public void The_body_of_a_reply_carries_the_commitment_of_its_note_only_when_it_has_one()
    {
        var reply = new PunchCorrectionEvent
        {
            Id = Guid.CreateVersion7(),
            CorrectionId = Guid.CreateVersion7(),
            EmployeeId = EmployeeId.From(Guid.CreateVersion7()),
            EventType = "Withdrawn",
            FromStatus = "PendingEmployee",
            ToStatus = "Withdrawn",
            ActorRole = "Hr",
            ContentSha256 = new byte[32],
            ActorUserId = Person,
            ActorKind = "User",
        };

        JsonNode.DeepEquals(CorrectionLedger.RespondedBody(reply, noteCommitment: null), new JsonObject
        {
            ["correctionId"] = reply.CorrectionId.ToString("D"),
            ["event"] = "Withdrawn",
            ["actorRole"] = "Hr",
            ["actor"] = Person.Value.ToString("D"),
            ["contentSha256"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            ["deviceId"] = null,
            ["ipCommitment"] = null,
            ["reauthAt"] = null,
            ["noteCommitment"] = null,
        }).ShouldBeTrue();
        Should.Throw<ArgumentException>(() => CorrectionLedger.RespondedBody(reply, new byte[32]), "a commitment without its note");
        reply.NoteId = Guid.CreateVersion7();
        Should.Throw<ArgumentException>(() => CorrectionLedger.RespondedBody(reply, noteCommitment: null), "a note without its commitment");
    }

    [Fact]
    public void Each_status_of_RN_187_has_its_code_on_the_wire_and_the_same_name()
    {
        foreach (var status in Enum.GetValues<CorrectionStatus>())
        {
            CorrectionLedger.CodeOf(status).ToString().ShouldBe(status.ToString());
        }

        Enum.GetNames<CorrectionStatusCode>().ShouldBe(Enum.GetNames<CorrectionStatus>(), ignoreOrder: true);
    }

    private static List<(string Field, string Message)> Errors(string? code, string? text) =>
        Validate(new CorrectionProposalRequest(Guid.CreateVersion7(), "2027-01-15", "InvalidatePunch", Guid.CreateVersion7(), null, code, text));

    private static List<(string Field, string Message)> Validate(CorrectionProposalRequest request) =>
        [.. new ProposeCorrectionValidator(new StoppedClock(Evening))
            .Validate(new ProposeCorrectionCommand(Person, new ProposerScope(EmployeeScope.WholeTenant, EmployeeScope.Nothing), request))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())))];

    private sealed class StoppedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
