using Jornada.Modules.TimeTracking.Domain.Corrections;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-187 and D14: the life of a correction, who may move it and that nothing is a tacit acceptance.</summary>
public sealed class CorrectionMachineTests
{
    private const CorrectionActors Worker = CorrectionActors.AffectedEmployee;

    private const CorrectionActors Approver = CorrectionActors.Approver;

    private const CorrectionActors Hr = CorrectionActors.Hr;

    private const CorrectionActors Proposer = CorrectionActors.Proposer;

    private const CorrectionActors System = CorrectionActors.System;

    [Fact]
    public void A_request_of_the_worker_waits_for_approval_and_a_proposal_of_the_employer_waits_for_the_worker()
    {
        CorrectionMachine.Start(CorrectionOrigin.Employee).ShouldBe((CorrectionStatus.PendingApproval, CorrectionEventType.Requested));
        CorrectionMachine.Start(CorrectionOrigin.Manager).ShouldBe((CorrectionStatus.PendingEmployee, CorrectionEventType.Proposed));
        CorrectionMachine.Start(CorrectionOrigin.Hr).ShouldBe((CorrectionStatus.PendingEmployee, CorrectionEventType.Proposed));
        CorrectionMachine.Start(CorrectionOrigin.Objection).ShouldBe((CorrectionStatus.PendingEmployee, CorrectionEventType.Proposed), "RN-169: HR resolves an objection");
    }

    [Fact]
    public void A_counterproposal_of_the_approver_waits_for_the_worker_and_one_of_the_worker_waits_for_approval()
    {
        CorrectionMachine.Start(CorrectionOrigin.Manager, counterProposal: true).ShouldBe((CorrectionStatus.PendingEmployee, CorrectionEventType.CounterProposed));
        CorrectionMachine.Start(CorrectionOrigin.Hr, counterProposal: true).ShouldBe((CorrectionStatus.PendingEmployee, CorrectionEventType.CounterProposed));
        CorrectionMachine.Start(CorrectionOrigin.Employee, counterProposal: true).ShouldBe((CorrectionStatus.PendingApproval, CorrectionEventType.CounterProposed));
    }

    [Theory]
    [InlineData("PendingApproval", "Employee", "ApproveAsIs", "Approver", "Accepted", "ApprovedAsIs")]
    [InlineData("PendingApproval", "Employee", "ApproveWithChanges", "Approver", "Withdrawn", "ApprovedWithChanges")]
    [InlineData("PendingApproval", "Employee", "RejectRequest", "Approver", "Rejected", "Rejected")]
    [InlineData("PendingEmployee", "Hr", "Accept", "AffectedEmployee", "Accepted", "Accepted")]
    [InlineData("PendingEmployee", "Manager", "Reject", "AffectedEmployee", "Rejected", "Rejected")]
    [InlineData("PendingEmployee", "Hr", "Expire", "System", "NoResponse", "NoResponse")]
    [InlineData("PendingEmployee", "Manager", "Withdraw", "Proposer", "Withdrawn", "Withdrawn")]
    [InlineData("Rejected", "Hr", "Resolve", "Hr", "EmployerResolved", "EmployerResolved")]
    [InlineData("NoResponse", "Manager", "Resolve", "Hr", "EmployerResolved", "EmployerResolved")]
    [InlineData("Rejected", "Objection", "Resolve", "Hr", "EmployerResolved", "EmployerResolved")]
    [InlineData("Rejected", "Hr", "Withdraw", "Hr", "Withdrawn", "Withdrawn")]
    [InlineData("NoResponse", "Hr", "Withdraw", "Hr", "Withdrawn", "Withdrawn")]
    [InlineData("Rejected", "Employee", "Withdraw", "Hr", "Withdrawn", "Withdrawn")]
    public void Each_row_of_RN_187_leaves_its_status_and_records_its_event(
        string from,
        string origin,
        string action,
        string actor,
        string to,
        string recorded)
    {
        var decision = CorrectionMachine.Decide(
            Enum.Parse<CorrectionStatus>(from), Enum.Parse<CorrectionOrigin>(origin), Enum.Parse<CorrectionAction>(action), Enum.Parse<CorrectionActors>(actor));

        decision.Verdict.ShouldBe(CorrectionVerdict.Allowed);
        decision.Transition.ShouldNotBeNull().To.ShouldBe(Enum.Parse<CorrectionStatus>(to));
        decision.Transition.Event.ShouldBe(Enum.Parse<CorrectionEventType>(recorded));
    }

    [Fact]
    [Trait("TST", "TST-067")]
    public void D14_the_time_running_out_leaves_no_response_and_nothing_but_the_worker_accepts()
    {
        CorrectionMachine.Transitions.Where(row => row.To == CorrectionStatus.Accepted)
            .Select(row => row.Actor).ShouldBe([Approver, Worker], ignoreOrder: true, "approved without changes or accepted by the worker; nothing else agrees (RN-161)");
        CorrectionMachine.Transitions.Where(row => row.Actor == System).Select(row => row.To).ShouldBe([CorrectionStatus.NoResponse]);

        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Hr, CorrectionAction.Accept, System | Hr | Proposer | Approver).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "nobody accepts in the name of the worker (RN-161)");
        CorrectionMachine.Decide(CorrectionStatus.NoResponse, CorrectionOrigin.Hr, CorrectionAction.Accept, Worker).Verdict
            .ShouldBe(CorrectionVerdict.InvalidStateTransition, "after the time ran out the worker no longer accepts: HR withdraws, proposes again or resolves");
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.Expire, System).Verdict
            .ShouldBe(CorrectionVerdict.InvalidStateTransition, "RN-163 bounds the answer of the worker, not the approval");
    }

    [Fact]
    [Trait("TST", "TST-067")]
    public void RN_164_only_HR_resolves_a_proposal_of_the_employer_never_the_manager_nor_the_worker_and_never_a_request_of_the_worker()
    {
        CorrectionMachine.Decide(CorrectionStatus.Rejected, CorrectionOrigin.Manager, CorrectionAction.Resolve, Proposer | Approver).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "RH (no el jefe)");
        CorrectionMachine.Decide(CorrectionStatus.NoResponse, CorrectionOrigin.Hr, CorrectionAction.Resolve, Hr | Worker).Verdict
            .ShouldBe(CorrectionVerdict.ConflictOfInterest, "el usuario que resuelve no puede ser el trabajador afectado");
        CorrectionMachine.Decide(CorrectionStatus.Rejected, CorrectionOrigin.Employee, CorrectionAction.Resolve, Hr).Verdict
            .ShouldBe(CorrectionVerdict.InvalidStateTransition, "a rejected request of the worker is not a proposal of the employer");
        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Hr, CorrectionAction.Resolve, Hr).Verdict
            .ShouldBe(CorrectionVerdict.InvalidStateTransition, "only after a rejection or no response");
        CorrectionMachine.Decide(CorrectionStatus.Rejected, CorrectionOrigin.Hr, CorrectionAction.Withdraw, Proposer | Approver).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "after the rejection only HR withdraws");
        CorrectionMachine.Decide(CorrectionStatus.NoResponse, CorrectionOrigin.Hr, CorrectionAction.Withdraw, Hr | Worker).Verdict
            .ShouldBe(CorrectionVerdict.ConflictOfInterest);
    }

    [Fact]
    public void Nobody_approves_their_own_request()
    {
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.ApproveAsIs, Approver | Worker | Proposer).Verdict
            .ShouldBe(CorrectionVerdict.ConflictOfInterest, "RN-201, 02 A-1");
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.ApproveWithChanges, Approver | Worker).Verdict
            .ShouldBe(CorrectionVerdict.ConflictOfInterest);
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.RejectRequest, Approver | Worker).Verdict
            .ShouldBe(CorrectionVerdict.ConflictOfInterest);
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.ApproveAsIs, Hr).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "the approval belongs to its approver (RN-161)");
    }

    [Theory]
    [Trait("TST", "TST-067")]
    [InlineData("Hr", "Proposer, Hr")]
    [InlineData("Manager", "Proposer")]
    [InlineData("Objection", "Proposer, Hr")]
    public void Nobody_accepts_a_proposal_they_made_about_their_own_record(string origin, string parts)
    {
        var proposer = Enum.Parse<CorrectionActors>(parts);
        var from = CorrectionMachine.Start(Enum.Parse<CorrectionOrigin>(origin)).Status;

        CorrectionMachine.Decide(from, Enum.Parse<CorrectionOrigin>(origin), CorrectionAction.Accept, proposer | Worker).Verdict
            .ShouldBe(CorrectionVerdict.ConflictOfInterest, "RN-201 (1): it would agree without a counterpart");
        CorrectionMachine.Decide(from, Enum.Parse<CorrectionOrigin>(origin), CorrectionAction.Accept, Worker).Verdict
            .ShouldBe(CorrectionVerdict.Allowed, "the worker accepts what someone else proposed");
        CorrectionMachine.Decide(from, Enum.Parse<CorrectionOrigin>(origin), CorrectionAction.Withdraw, proposer | Worker).Verdict
            .ShouldBe(CorrectionVerdict.Allowed, "the proposer may still take it back");
    }

    [Fact]
    public void Only_the_proposer_withdraws_a_proposal_while_the_worker_has_not_answered_and_a_request_is_not_withdrawn()
    {
        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Hr, CorrectionAction.Withdraw, Hr).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "RN-187: Retirar · Proponente");
        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Hr, CorrectionAction.Withdraw, Worker).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "the worker rejects it instead");
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.Withdraw, Proposer | Worker).Verdict
            .ShouldBe(CorrectionVerdict.InvalidStateTransition, "RN-187 has no withdrawal of a request; a new request takes its place");
    }

    [Fact]
    public void A_new_correction_takes_the_place_of_the_open_one_only_for_its_proposer_or_HR()
    {
        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Manager, CorrectionAction.Supersede, Proposer).Transition
            .ShouldNotBeNull().To.ShouldBe(CorrectionStatus.Withdrawn);
        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Manager, CorrectionAction.Supersede, Hr).Verdict.ShouldBe(CorrectionVerdict.Allowed);
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.Supersede, Proposer | Worker).Verdict
            .ShouldBe(CorrectionVerdict.Allowed, "the worker requests again");
        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Hr, CorrectionAction.Supersede, Worker).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "the worker rejects a proposal, with another value if they want (CorrectionAlreadyOpen)");
        CorrectionMachine.Decide(CorrectionStatus.PendingApproval, CorrectionOrigin.Employee, CorrectionAction.Supersede, Approver).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "the approver approves with changes (CorrectionAlreadyOpen)");
        CorrectionMachine.Decide(CorrectionStatus.PendingEmployee, CorrectionOrigin.Manager, CorrectionAction.Supersede, Hr | Worker).Verdict
            .ShouldBe(CorrectionVerdict.ConflictOfInterest, "HR does not withdraw the proposal about their own record");
        CorrectionMachine.Decide(CorrectionStatus.Rejected, CorrectionOrigin.Manager, CorrectionAction.Supersede, Proposer).Verdict
            .ShouldBe(CorrectionVerdict.Forbidden, "RN-187: from Rejected or NoResponse the new proposal is of HR");
        CorrectionMachine.Decide(CorrectionStatus.NoResponse, CorrectionOrigin.Manager, CorrectionAction.Supersede, Hr).Verdict.ShouldBe(CorrectionVerdict.Allowed);
    }

    [Theory]
    [InlineData("Accepted")]
    [InlineData("EmployerResolved")]
    [InlineData("Withdrawn")]
    public void An_agreed_resolved_or_withdrawn_correction_is_final(string status)
    {
        var final = Enum.Parse<CorrectionStatus>(status);
        var everyone = Worker | Proposer | Approver | Hr | System;
        foreach (var action in Enum.GetValues<CorrectionAction>())
        {
            foreach (var origin in Enum.GetValues<CorrectionOrigin>())
            {
                CorrectionMachine.Decide(final, origin, action, everyone).Verdict.ShouldBe(CorrectionVerdict.InvalidStateTransition, $"{action} of {origin}");
            }
        }
    }

    [Fact]
    public void The_rows_are_coherent_with_the_projection_of_06()
    {
        CorrectionMachine.Transitions.Count.ShouldBe(CorrectionMachine.Transitions.Distinct().Count());
        foreach (var row in CorrectionMachine.Transitions)
        {
            CorrectionStatuses.IsOpen(row.From).ShouldBe(row.From is CorrectionStatus.PendingEmployee or CorrectionStatus.PendingApproval);
            row.Actor.ShouldNotBe(CorrectionActors.None);
            Enum.IsDefined(row.Actor).ShouldBeTrue("each row asks for exactly one part");
            CorrectionStatuses.IsApplied(row.To).ShouldBe(row.Event is CorrectionEventType.ApprovedAsIs or CorrectionEventType.Accepted or CorrectionEventType.EmployerResolved);
            CorrectionMachine.ExcludesTheWorker(row.Actor).ShouldBe(row.Actor is CorrectionActors.Approver or CorrectionActors.Hr);
            CorrectionMachine.Conflicts(row, CorrectionActors.Proposer).ShouldBe(row.Action == CorrectionAction.Accept, "the proposer accepts nothing they proposed");
        }

        CorrectionStatuses.IsApplied(CorrectionStatus.Rejected).ShouldBeFalse();
        CorrectionStatuses.IsOpen(CorrectionStatus.NoResponse).ShouldBeFalse();
    }

    [Fact]
    public void The_employer_is_the_manager_HR_or_an_objection_never_the_worker()
    {
        CorrectionOrigins.IsEmployer(CorrectionOrigin.Employee).ShouldBeFalse();
        CorrectionOrigins.IsEmployer(CorrectionOrigin.Manager).ShouldBeTrue();
        CorrectionOrigins.IsEmployer(CorrectionOrigin.Hr).ShouldBeTrue();
        CorrectionOrigins.IsEmployer(CorrectionOrigin.Objection).ShouldBeTrue();
        Should.Throw<ArgumentOutOfRangeException>(() => CorrectionOrigins.IsEmployer((CorrectionOrigin)9));
    }
}
