using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The check constraints of the corrections come from the domain (BLK-F1-019 part 19b): the statuses each origin reaches through RN-187, and the first
/// events and transitions the table takes, so the database and <see cref="CorrectionMachine"/> keep one rule.
/// </summary>
public sealed class CorrectionVocabularyTests
{
    [Fact]
    public void RN_187_a_request_of_the_worker_reaches_approval_acceptance_rejection_and_withdrawal_and_never_waits_for_the_worker()
    {
        CorrectionVocabulary.Reachable(CorrectionOrigin.Employee).ShouldBe(
            [CorrectionStatus.PendingApproval, CorrectionStatus.Accepted, CorrectionStatus.Rejected, CorrectionStatus.Withdrawn],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("Manager")]
    [InlineData("Hr")]
    [InlineData("Objection")]
    public void RN_164_a_proposal_of_the_employer_reaches_no_response_and_its_resolution_and_never_waits_for_approval(string origin)
    {
        CorrectionVocabulary.Reachable(Enum.Parse<CorrectionOrigin>(origin)).ShouldBe(
            [
                CorrectionStatus.PendingEmployee, CorrectionStatus.Accepted, CorrectionStatus.Rejected, CorrectionStatus.NoResponse,
                CorrectionStatus.EmployerResolved, CorrectionStatus.Withdrawn,
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void RN_160_only_the_two_pending_statuses_count_as_open_for_a_punch()
    {
        CorrectionVocabulary.OpenStatuses.ShouldBe(["PendingEmployee", "PendingApproval"], ignoreOrder: true);
    }

    [Fact]
    public void RN_187_the_table_takes_the_four_first_events_and_each_distinct_transition_of_the_machine_and_nothing_else()
    {
        var clauses = CorrectionVocabulary.TransitionCheck.Split(" OR ");

        clauses.Count(static clause => clause.Contains("[FromStatus] IS NULL", StringComparison.Ordinal))
            .ShouldBe(4, "Requested and Proposed, and a counterproposal waiting for approval or for the worker");
        clauses.Length.ShouldBe(4 + CorrectionMachine.Transitions.Select(static row => (row.From, row.Event, row.To, row.Actor)).Distinct().Count());
        foreach (var row in CorrectionMachine.Transitions)
        {
            clauses.ShouldContain(
                $"([FromStatus] = '{row.From}' AND [EventType] = '{row.Event}' AND [ToStatus] = '{row.To}' AND [ActorRole] = '{row.Actor}')",
                $"{row.From} --{row.Action} by {row.Actor}--> {row.To}");
        }
    }

    [Fact]
    public void RN_160_each_kind_has_one_clause_of_its_shape_and_only_a_reassignment_checks_the_day()
    {
        var clauses = CorrectionVocabulary.ShapeCheck.Split(" OR ");

        clauses.Length.ShouldBe(Enum.GetValues<CorrectionKind>().Length);
        clauses.Single(static clause => clause.Contains("DATEDIFF", StringComparison.Ordinal))
            .ShouldContain($"[Kind] = '{CorrectionKind.ReassignWorkdayDate}'");
        clauses.Single(static clause => clause.Contains($"[Kind] = '{CorrectionKind.AddPunch}'", StringComparison.Ordinal))
            .ShouldContain("[TargetPunchId] IS NULL", Case.Sensitive, "only an added punch has no target");
    }

    [Fact]
    public void RN_164_a_rejection_and_a_resolution_carry_their_note_except_the_rejection_of_an_approver_whose_comment_stays_in_requests()
    {
        CorrectionVocabulary.NoteCheck.ShouldBe(
            "[EventType] NOT IN ('Rejected', 'EmployerResolved') OR [NoteId] IS NOT NULL OR ([EventType] = 'Rejected' AND [ActorRole] = 'Approver')");
    }
}
