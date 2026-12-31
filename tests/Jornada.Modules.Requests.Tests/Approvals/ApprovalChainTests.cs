using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

public sealed class ApprovalChainTests
{
    private static readonly LocalDate May12 = new(2027, 5, 12);

    private static readonly ApprovalDelegation MarianaAway =
        new(Guid.CreateVersion7(), M, L, new LocalDate(2027, 5, 10), new LocalDate(2027, 5, 20), new HashSet<RouteSubjectKind> { RouteSubjectKind.Vacation }, false);

    /// <summary>A step of a vacation of W, with <c>require_distinct_approvers</c>.</summary>
    private static DecisionStep Step(
        Assignment assignment, IReadOnlyList<Assignment>? escalatedTo = null, IReadOnlyList<Party>? earlier = null, Party? requester = null) =>
        new(RouteSubjectKind.Vacation, assignment, escalatedTo ?? [], new ConflictSet(W, requester ?? Person(W)), earlier ?? [], RequireDistinctApprovers: true);

    private static Authority Check(DecisionStep step, EmployeeId person, bool hr = false, LocalDate? on = null) =>
        ApprovalAuthority.Check(step, Person(person), hr, on ?? May12, [MarianaAway]);

    [Fact]
    public void RN_204_a_rejection_ends_the_chain_at_any_level_and_only_the_approval_of_the_last_level_ends_it_approved()
    {
        ApprovalChain.AfterDecision(1, 2, ApprovalDecision.Approved).ShouldBe(new ChainOutcome(null, 2));
        ApprovalChain.AfterDecision(1, 2, ApprovalDecision.Approved).Final.ShouldBeFalse();
        ApprovalChain.AfterDecision(2, 2, ApprovalDecision.Approved).ShouldBe(new ChainOutcome(ApprovalDecision.Approved, null));
        ApprovalChain.AfterDecision(1, 2, ApprovalDecision.Rejected).ShouldBe(new ChainOutcome(ApprovalDecision.Rejected, null));
        ApprovalChain.AfterDecision(2, 2, ApprovalDecision.Rejected).Final.ShouldBeTrue();
        ApprovalChain.AfterDecision(1, 1, ApprovalDecision.Approved).Final.ShouldBeTrue();
        Should.Throw<ArgumentOutOfRangeException>(() => ApprovalChain.AfterDecision(0, 2, ApprovalDecision.Approved));
        Should.Throw<ArgumentOutOfRangeException>(() => ApprovalChain.AfterDecision(3, 2, ApprovalDecision.Approved));
    }

    [Fact]
    public void RN_204_a_counterproposal_at_any_level_ends_the_chain_approved_without_opening_the_next_one()
    {
        // Part 4i-3b-2 (PA-F2-004-67, option (A); SUPUESTO 225): with changes at level 1 of 2 the chain ends, final, and level 2 never opens.
        var counterproposal = ApprovalChain.AfterDecision(1, 2, ApprovalDecision.Approved, withChanges: true);
        counterproposal.ShouldBe(new ChainOutcome(ApprovalDecision.Approved, null, ClosedByCounterproposal: true));
        counterproposal.Final.ShouldBeTrue();
        counterproposal.NextLevel.ShouldBeNull();
        ApprovalChain.AfterDecision(2, 3, ApprovalDecision.Approved, withChanges: true).ShouldBe(new ChainOutcome(ApprovalDecision.Approved, null, ClosedByCounterproposal: true));

        // Control of the same shape: without changes, level 1 of 2 opens level 2, as in 4i-3a.
        ApprovalChain.AfterDecision(1, 2, ApprovalDecision.Approved, withChanges: false).ShouldBe(new ChainOutcome(null, 2));

        // At the last level (and in a route of one level) a counterproposal ends the chain as an approval of the last level does: not a closure before it.
        ApprovalChain.AfterDecision(2, 2, ApprovalDecision.Approved, withChanges: true).ShouldBe(new ChainOutcome(ApprovalDecision.Approved, null));
        ApprovalChain.AfterDecision(1, 1, ApprovalDecision.Approved, withChanges: true).ShouldBe(new ChainOutcome(ApprovalDecision.Approved, null));

        // A rejection ends the chain rejected; the port never sends changes with one.
        ApprovalChain.AfterDecision(1, 2, ApprovalDecision.Rejected, withChanges: true).ShouldBe(new ChainOutcome(ApprovalDecision.Rejected, null));
        Should.Throw<ArgumentOutOfRangeException>(() => ApprovalChain.AfterDecision(3, 2, ApprovalDecision.Approved, withChanges: true));
    }

    [Fact]
    public void D14_only_a_person_approves_or_rejects_a_pending_step_and_the_system_only_cancels_or_supersedes_it()
    {
        var allowed = (
            from status in Enum.GetValues<StepStatus>()
            from next in Enum.GetValues<StepStatus>()
            from actor in Enum.GetValues<StepActor>()
            where ApprovalChain.Allows(status, next, actor)
            select (status, next, actor)).ToList();

        allowed.ShouldBe(
            [
                (StepStatus.Pending, StepStatus.Approved, StepActor.Approver),
                (StepStatus.Pending, StepStatus.Rejected, StepActor.Approver),
                (StepStatus.Pending, StepStatus.Cancelled, StepActor.System),
                (StepStatus.Pending, StepStatus.Superseded, StepActor.System),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void RN_201_whoever_the_step_names_decides_it_and_nobody_else_but_HR_of_the_scope()
    {
        var step = Step(Manager(M));

        Check(step, M).ShouldBe(Authority.Assignee);
        Check(step, K).ShouldBe(Authority.NotAssigned);
        Check(step, K, hr: true).ShouldBe(Authority.HrOfScope);
    }

    [Fact]
    public void RN_201_nobody_decides_what_is_about_them_or_what_they_asked_for_whatever_part_they_play()
    {
        // The worker W, as the approver named, as a delegate, as the delegator, as an escalation target and as HR of the scope.
        var worker = new ApprovalDelegation(Guid.CreateVersion7(), M, W, May12, May12, new HashSet<RouteSubjectKind> { RouteSubjectKind.Vacation }, false);
        DecisionStep[] steps =
        [
            Step(Manager(W)),
            Step(new Assignment(ApproverKind.DirectManager, Party.OfEmployee(W), DelegatedFrom: M)),
            Step(new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), DelegatedFrom: W)),
            Step(Manager(M), escalatedTo: [Manager(W, ApproverKind.ManagerOfManager)]),
            Step(Manager(M)),
        ];

        foreach (var step in steps)
        {
            ApprovalAuthority.Check(step, Person(W), true, May12, [worker]).ShouldBe(Authority.ConflictOfInterest);
        }

        Check(Step(Manager(M), requester: Person(M)), M).ShouldBe(Authority.ConflictOfInterest, "the manager who asked for it");
        Check(Step(Assignment.Hr, requester: Person(K)), K, hr: true).ShouldBe(Authority.ConflictOfInterest, "HR who asked for it");
    }

    [Fact]
    public void RN_202_the_delegate_decides_while_the_delegation_is_in_force_and_the_delegator_keeps_the_power()
    {
        var delegated = Step(new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), DelegatedFrom: M));

        Check(delegated, L).ShouldBe(Authority.Delegate);
        Check(delegated, M).ShouldBe(Authority.Delegator);
        Check(delegated, L, on: new LocalDate(2027, 5, 21)).ShouldBe(Authority.NotAssigned, "the delegation ended on the 20th");
        Check(delegated, L, hr: true, on: new LocalDate(2027, 5, 21)).ShouldBe(Authority.HrOfScope);
        ApprovalAuthority.Check(delegated, Person(L), false, May12, []).ShouldBe(Authority.NotAssigned, "a delegation no longer there");
    }

    [Fact]
    public void RN_203_an_escalation_adds_who_may_decide_and_the_approver_it_had_still_may()
    {
        var step = Step(Manager(M), escalatedTo: [Manager(G, ApproverKind.ManagerOfManager), Assignment.Hr]);

        Check(step, G).ShouldBe(Authority.EscalationTarget);
        Check(step, M).ShouldBe(Authority.Assignee);
        Check(step, T).ShouldBe(Authority.NotAssigned, "HR of the scope as a destination is a pool: it decides by its permission");
    }

    [Fact]
    public void RN_201_with_distinct_approvers_whoever_decided_an_earlier_level_does_not_decide_the_next()
    {
        var step = Step(Manager(M), escalatedTo: [Manager(G, ApproverKind.ManagerOfManager)], earlier: [Person(G)]);
        var relaxed = step with { RequireDistinctApprovers = false };

        Check(step, G).ShouldBe(Authority.ConflictOfInterest);
        Check(step, G, hr: true).ShouldBe(Authority.ConflictOfInterest);
        Check(relaxed, G).ShouldBe(Authority.EscalationTarget);
    }

    [Theory]
    [InlineData("LateArrivalPermission", false, true)]
    [InlineData("EarlyDeparture", false, true)]
    [InlineData("HourlyLeave", false, true)]
    [InlineData("Overtime", false, true)]
    [InlineData("OvertimeRatification", false, true)]
    [InlineData("Vacation", false, true)]
    [InlineData("Vacation", true, false)]
    [InlineData("PunchCorrection", false, false)]
    [InlineData("Justification", false, false)]
    [InlineData("MedicalLeave", false, false)]
    [InlineData("Leave", false, false)]
    [InlineData("WorkModeException", false, false)]
    [InlineData("BusinessTrip", false, false)]
    public void RN_206_a_batch_approves_permissions_vacations_without_a_conflict_and_overtime_but_never_a_correction_or_a_justification(
        string kind, bool vacationConflict, bool admitted)
    {
        BatchApproval.Admits(Enum.Parse<RouteSubjectKind>(kind), vacationConflict).ShouldBe(admitted);
    }

    [Fact]
    public void RN_206_a_kind_of_route_goes_one_by_one_unless_a_rule_admits_it_in_a_batch()
    {
        Enum.GetValues<RouteSubjectKind>().Count(static kind => BatchApproval.Admits(kind, false)).ShouldBe(6);
    }
}
