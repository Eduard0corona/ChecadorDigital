using System.Buffers.Text;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// RN-180 after the receipt of a punch (BLK-F1-006 part 6i-1): the machine of its status, the check constraints that keep it in
/// <c>time.PunchStatusChange</c>, and the body of <c>PunchStatusChanged</c> (06 §5.3).
/// </summary>
public sealed class PunchStatusMachineTests
{
    // The internal types of the module cannot be parameters of a public test, so each row names them.
    public static TheoryData<string, string, string?> EveryStatusAndReason()
    {
        var data = new TheoryData<string, string, string?>
        {
            { "UnderReview", "ReviewValidated", "Valid" },
            { "UnderReview", "AutoRevalidated", "Valid" },
            { "UnderReview", "InvalidatedByCorrection", "Invalidated" },
            { "UnderReview", "ReviewReopened", null },
            { "UnderReview", "AsyncSignalEscalation", null },
            { "Valid", "ReviewValidated", null },
            { "Valid", "AutoRevalidated", null },
            { "Valid", "InvalidatedByCorrection", "Invalidated" },
            { "Valid", "ReviewReopened", "UnderReview" },
            { "Valid", "AsyncSignalEscalation", "UnderReview" },
        };
        foreach (var reason in Enum.GetNames<PunchStatusChangeReason>())
        {
            data.Add("Invalidated", reason, null);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryStatusAndReason))]
    public void RN_180_each_status_changes_only_for_the_events_of_its_row_and_invalidated_is_terminal(string from, string reason, string? to) =>
        // In parentheses, so ShouldBe also runs on null: a transition that answers none, and none that answers one, both fail (MAJOR of #164).
        (PunchStatusMachine.Next(Enum.Parse<PunchStatus>(from), Enum.Parse<PunchStatusChangeReason>(reason))?.ToString()).ShouldBe(to);

    [Fact]
    public void RN_180_no_transition_leaves_a_status_as_it_was_nor_starts_a_punch()
    {
        PunchStatusMachine.Transitions.Count.ShouldBe(6);
        PunchStatusMachine.Transitions.ShouldAllBe(static transition => transition.From != transition.To);
        PunchStatusMachine.Transitions.ShouldNotContain(static transition => transition.From == PunchStatus.Invalidated, "terminal");
        PunchStatusMachine.Transitions.Select(static transition => (transition.From, transition.Reason)).ShouldBeUnique();
    }

    [Fact]
    public void RN_180_and_RN_170_a_person_validates_reopens_or_closes_a_correction_and_never_reviews_their_own_punch()
    {
        Enum.GetValues<PunchStatusChangeReason>().Where(PunchStatusMachine.ByPerson).ShouldBe(
            [PunchStatusChangeReason.ReviewValidated, PunchStatusChangeReason.ReviewReopened, PunchStatusChangeReason.InvalidatedByCorrection]);
        Enum.GetValues<PunchStatusChangeReason>().Where(PunchStatusMachine.ByReviewer).ShouldBe(
            [PunchStatusChangeReason.ReviewValidated, PunchStatusChangeReason.ReviewReopened],
            "the worker invalidates their own punch when they accept its correction, but never reviews it");
        Enum.GetValues<PunchStatusChangeReason>().Where(PunchStatusMachine.NoteRequired).ShouldBe([PunchStatusChangeReason.ReviewReopened]);
        Enum.GetValues<PunchStatusChangeReason>().Where(PunchStatusMachine.ReferenceRequired).ShouldBe(
            [PunchStatusChangeReason.AutoRevalidated, PunchStatusChangeReason.InvalidatedByCorrection]);
    }

    [Fact]
    public void The_check_constraints_of_the_table_are_written_from_the_machine()
    {
        PunchStatusChangeVocabulary.TransitionCheck.ShouldBe(
            "([FromStatus] = 'UnderReview' AND [Reason] = 'ReviewValidated' AND [ToStatus] = 'Valid')"
            + " OR ([FromStatus] = 'UnderReview' AND [Reason] = 'AutoRevalidated' AND [ToStatus] = 'Valid')"
            + " OR ([FromStatus] = 'UnderReview' AND [Reason] = 'InvalidatedByCorrection' AND [ToStatus] = 'Invalidated')"
            + " OR ([FromStatus] = 'Valid' AND [Reason] = 'InvalidatedByCorrection' AND [ToStatus] = 'Invalidated')"
            + " OR ([FromStatus] = 'Valid' AND [Reason] = 'ReviewReopened' AND [ToStatus] = 'UnderReview')"
            + " OR ([FromStatus] = 'Valid' AND [Reason] = 'AsyncSignalEscalation' AND [ToStatus] = 'UnderReview')");
        PunchStatusChangeVocabulary.ActorKindCheck.ShouldBe(
            "([Reason] IN ('ReviewValidated', 'ReviewReopened', 'InvalidatedByCorrection') AND [ActorKind] = 'User') OR "
            + "([Reason] IN ('AutoRevalidated', 'AsyncSignalEscalation') AND [ActorKind] = 'System')");
        PunchStatusChangeVocabulary.ReferenceCheck.ShouldBe("[Reason] NOT IN ('AutoRevalidated', 'InvalidatedByCorrection') OR [ReferenceId] IS NOT NULL");
        PunchStatusChangeVocabulary.NoteCheck.ShouldBe("[Reason] NOT IN ('ReviewReopened') OR [NoteId] IS NOT NULL");
        PunchStatusChangeVocabulary.Reasons.ShouldBe(
            ["ReviewValidated", "AutoRevalidated", "ReviewReopened", "InvalidatedByCorrection", "AsyncSignalEscalation"], "the five of 06, in its order");
    }

    [Fact]
    public void The_body_of_PunchStatusChanged_has_the_6_fields_of_06_with_the_commitment_in_base64url_and_never_the_text()
    {
        byte[] commitment = [.. Enumerable.Range(224, 32).Select(static value => (byte)value)];
        var reopened = new PunchStatusChange
        {
            Id = Guid.Parse("0193f2c0-3d4e-7f50-8162-738495a6b7c8"),
            PunchId = Guid.Parse("0193F2AA-1B2C-7D3E-8F40-5A6B7C8D9E0F"),
            FromStatus = "Valid",
            ToStatus = "UnderReview",
            Reason = "ReviewReopened",
            NoteId = Guid.CreateVersion7(),
        };

        PunchLedger.PunchStatusChangedBody(reopened, commitment).ToJsonString().ShouldBe(
            """{"punchId":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","from":"Valid","to":"UnderReview","reason":"ReviewReopened","referenceId":null,"noteCommitment":"4OHi4-Tl5ufo6err7O3u7_Dx8vP09fb3-Pn6-_z9_v8"}""",
            "the six fields of 06 §5.3, as the entry of seq 3 of the golden chain has them");
        Base64Url.DecodeFromChars("4OHi4-Tl5ufo6err7O3u7_Dx8vP09fb3-Pn6-_z9_v8").ShouldBe(commitment);

        var invalidated = new PunchStatusChange
        {
            PunchId = reopened.PunchId,
            FromStatus = "UnderReview",
            ToStatus = "Invalidated",
            Reason = "InvalidatedByCorrection",
            ReferenceId = Guid.Parse("0193F2E0-0000-7000-8000-000000000001"),
        };
        var body = PunchLedger.PunchStatusChangedBody(invalidated, noteCommitment: null);
        ((string?)body["referenceId"]).ShouldBe("0193f2e0-0000-7000-8000-000000000001");
        body["noteCommitment"].ShouldBeNull();
        body.Count.ShouldBe(6, "a null field is written, as in every body of jornada-ledger/v1");

        Should.Throw<ArgumentException>(() => PunchLedger.PunchStatusChangedBody(reopened, noteCommitment: null), "a note without its commitment");
        Should.Throw<ArgumentException>(() => PunchLedger.PunchStatusChangedBody(invalidated, commitment), "a commitment without its note");
    }
}
