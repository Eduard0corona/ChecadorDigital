using Jornada.Application.Authorization;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The reassignment of a pending step by HR of its scope or an administrator (A-4, RN-205; BLK-F2-004 part 4d-2): who it may go to, the order of the
/// refusals, the answer of 07 §1.3 to each one, the shape of the body and the catalog of the reason.
/// </summary>
public sealed class ApprovalReassignmentsTests
{
    // HR of the scope who reassigns, with an employee record of their own.
    private static readonly Party Hr = Person(Employee(9));

    // The worker asked for it themselves.
    private static readonly ConflictSet Conflicts = new(W, Person(W));

    [Fact]
    public void RN_205_HR_gives_a_pending_step_to_HR_of_the_scope_or_to_one_user_who_decides()
    {
        Check(Manager(M), Assignment.Hr).ShouldBe(ReassignmentRefusal.None);
        Check(Manager(M), Specific(S)).ShouldBe(ReassignmentRefusal.None);
        Check(Assignment.Hr, Specific(S)).ShouldBe(ReassignmentRefusal.None);
        Check(Specific(S), Assignment.Hr).ShouldBe(ReassignmentRefusal.None);
        Check(Specific(S), Specific(Person(K))).ShouldBe(ReassignmentRefusal.None);
        Check(Manager(L) with { DelegatedFrom = M }, Specific(Person(M))).ShouldBe(
            ReassignmentRefusal.None, "a delegated step may go back to the manager who delegated it, by name");
        Check(Manager(M), Specific(new Party(User(10), Employee: null))).ShouldBe(ReassignmentRefusal.None, "a user without an employee record decides too");
    }

    [Fact]
    public void RN_201_nobody_reassigns_a_step_about_themselves_nor_one_they_asked_for()
    {
        Check(Manager(M), Assignment.Hr, reassigner: Person(W)).ShouldBe(ReassignmentRefusal.ReassignerInConflict);
        Check(Manager(M), Assignment.Hr, reassigner: Party.OfEmployee(W)).ShouldBe(ReassignmentRefusal.ReassignerInConflict, "the worker by their record");

        var filedByHr = new ConflictSet(W, Hr);
        ApprovalReassignments.Check(StepStatus.Pending, Manager(M), Assignment.Hr, filedByHr, Hr, targetMayDecide: true)
            .ShouldBe(ReassignmentRefusal.ReassignerInConflict, "HR who filed it for the worker");
    }

    [Fact]
    public void RN_201_a_step_never_goes_to_the_worker_nor_to_who_asked_for_it()
    {
        Check(Manager(M), Specific(Person(W))).ShouldBe(ReassignmentRefusal.TargetInConflict);
        Check(Manager(M), Specific(new Party(User(1), Employee: null))).ShouldBe(ReassignmentRefusal.TargetInConflict, "the worker by their user");

        var filedByK = new ConflictSet(W, Person(K));
        ApprovalReassignments.Check(StepStatus.Pending, Manager(M), Specific(Person(K)), filedByK, Hr, targetMayDecide: true)
            .ShouldBe(ReassignmentRefusal.TargetInConflict, "who filed it for the worker");
    }

    [Fact]
    public void D14_only_a_pending_step_is_reassigned_and_never_decided()
    {
        foreach (var status in Enum.GetValues<StepStatus>().Where(static status => status != StepStatus.Pending))
        {
            Check(Manager(M), Assignment.Hr, status).ShouldBe(ReassignmentRefusal.NotPending, status.ToString());
        }

        // What it does is what the system does after a change of manager: the step is superseded, never approved nor rejected by whoever reassigns.
        ApprovalChain.Allows(StepStatus.Pending, StepStatus.Superseded, StepActor.System).ShouldBeTrue();
        ApprovalChain.Allows(StepStatus.Pending, StepStatus.Superseded, StepActor.Approver).ShouldBeFalse();
        ApprovalChain.Allows(StepStatus.Pending, StepStatus.Approved, StepActor.System).ShouldBeFalse();
        ApprovalChain.Allows(StepStatus.Pending, StepStatus.Rejected, StepActor.System).ShouldBeFalse();
    }

    [Fact]
    public void RN_205_the_approver_it_already_waits_for_is_refused()
    {
        Check(Assignment.Hr, Assignment.Hr).ShouldBe(ReassignmentRefusal.SameApprover);
        Check(Manager(M), Specific(Person(M))).ShouldBe(ReassignmentRefusal.SameApprover, "the manager by name is still the manager");
        Check(Manager(L) with { DelegatedFrom = M }, Specific(Person(L))).ShouldBe(ReassignmentRefusal.SameApprover, "the delegate it already waits for");
        Check(Specific(S), Specific(S)).ShouldBe(ReassignmentRefusal.SameApprover);
        Check(Specific(S), Specific(new Party(S.User, Employee: null))).ShouldBe(ReassignmentRefusal.SameApprover, "the same user");
    }

    [Fact]
    public void RN_205_a_user_who_does_not_decide_approvals_is_refused_and_HR_of_the_scope_always_decides()
    {
        Check(Manager(M), Specific(S), mayDecide: false).ShouldBe(ReassignmentRefusal.TargetMayNotDecide);
        Check(Manager(M), Assignment.Hr, mayDecide: false).ShouldBe(ReassignmentRefusal.None);
    }

    [Fact]
    public void The_refusals_come_in_order_reassigner_status_target_same_approver_and_permission()
    {
        Check(Manager(M), Specific(Person(W)), StepStatus.Approved, Person(W), mayDecide: false).ShouldBe(ReassignmentRefusal.ReassignerInConflict);
        Check(Manager(M), Specific(Person(W)), StepStatus.Cancelled, mayDecide: false).ShouldBe(ReassignmentRefusal.NotPending);
        Check(Manager(M), Specific(Person(W)), mayDecide: false).ShouldBe(ReassignmentRefusal.TargetInConflict);
        Check(Manager(M), Specific(Person(M)), mayDecide: false).ShouldBe(ReassignmentRefusal.SameApprover);
    }

    [Fact]
    public void A_step_goes_only_to_HR_of_the_scope_or_to_one_user_and_never_by_delegation()
    {
        foreach (var target in new[]
        {
            Manager(M),
            Manager(G, ApproverKind.ManagerOfManager),
            new Assignment(ApproverKind.SpecificUser, Approver: null),
            new Assignment(ApproverKind.HrOfScope, Person(K)),
            Assignment.Hr with { DelegatedFrom = M },
            Specific(S) with { DelegatedFrom = M },
        })
        {
            Should.Throw<ArgumentException>(() => Check(Manager(M), target), target.ToString());
        }
    }

    [Fact]
    public void Each_refusal_has_its_answer_of_07()
    {
        ReassignApprovalHandler.Refused(ReassignmentRefusal.None).ShouldBeNull();
        Answer(ReassignmentRefusal.ReassignerInConflict).ShouldBe((ErrorType.Forbidden, "ConflictOfInterest"));
        Answer(ReassignmentRefusal.TargetInConflict).ShouldBe((ErrorType.Forbidden, "ConflictOfInterest"));
        Answer(ReassignmentRefusal.NotPending).ShouldBe((ErrorType.Conflict, "InvalidStateTransition"));
        Answer(ReassignmentRefusal.SameApprover).ShouldBe((ErrorType.Conflict, "InvalidStateTransition"));
        Answer(ReassignmentRefusal.TargetMayNotDecide).ShouldBe((ErrorType.Conflict, "InvalidStateTransition"));
        Should.Throw<ArgumentOutOfRangeException>(() => ReassignApprovalHandler.Refused((ReassignmentRefusal)99));
    }

    [Fact]
    public void The_reason_is_a_code_of_a_closed_catalog_by_its_exact_name()
    {
        ApprovalReassignmentReasons.Codes.ShouldBe(["ApproverUnavailable", "WrongApprover", "ApproverConflict", "Other"]);
        foreach (var code in ApprovalReassignmentReasons.Codes)
        {
            ApprovalReassignmentReasons.IsCode(code).ShouldBeTrue(code);
        }

        foreach (var code in new[] { null, string.Empty, "other", " Other", "Other ", "0", "El jefe está de vacaciones" })
        {
            ApprovalReassignmentReasons.IsCode(code).ShouldBeFalse(code ?? "null");
        }
    }

    [Fact]
    public void The_body_names_HR_of_the_scope_or_one_user_and_a_code_of_the_reason()
    {
        Validate(RequestsVocabulary.HrOfScope, userId: null, "ApproverUnavailable").ShouldBeEmpty();
        Validate(RequestsVocabulary.SpecificUser, Guid.CreateVersion7(), "WrongApprover").ShouldBeEmpty();

        Fields(Validate(RequestsVocabulary.SpecificUser, userId: null, "Other")).ShouldBe(["userId"]);
        Fields(Validate(RequestsVocabulary.SpecificUser, Guid.Empty, "Other")).ShouldBe(["userId"]);
        Fields(Validate(RequestsVocabulary.HrOfScope, Guid.CreateVersion7(), "Other")).ShouldBe(["userId"], "HR of the scope is a pool");
        foreach (var assignee in new[] { null, string.Empty, "hrOfScope", RequestsVocabulary.DirectManager, RequestsVocabulary.ManagerOfManager, "<script>" })
        {
            Fields(Validate(assignee, Guid.CreateVersion7(), "Other")).ShouldBe(["assignee"], assignee ?? "null");
        }

        Fields(Validate(assignee: null, userId: null, reasonCode: null)).ShouldBe(["assignee", "reasonCode"]);
        foreach (var code in new[] { null, string.Empty, "other", "El jefe está de vacaciones", "<script>" })
        {
            var errors = Validate(RequestsVocabulary.HrOfScope, userId: null, code);
            Fields(errors).ShouldBe(["reasonCode"], code ?? "null");
            if (code is "El jefe está de vacaciones" or "<script>")
            {
                errors.Single().FieldErrors!["reasonCode"].ShouldAllBe(message => !message.Contains(code, StringComparison.Ordinal), "a message never repeats what was sent");
            }
        }

        Validate("<script>", userId: null, "Other").Single().FieldErrors!["assignee"].ShouldAllBe(message => !message.Contains("<script>", StringComparison.Ordinal));
    }

    private static Assignment Specific(Party person) => new(ApproverKind.SpecificUser, person);

    private static ReassignmentRefusal Check(
        Assignment current, Assignment target, StepStatus status = StepStatus.Pending, Party? reassigner = null, bool mayDecide = true) =>
        ApprovalReassignments.Check(status, current, target, Conflicts, reassigner ?? Hr, mayDecide);

    private static (ErrorType Type, string Code) Answer(ReassignmentRefusal refusal)
    {
        var error = ReassignApprovalHandler.Refused(refusal).ShouldNotBeNull();
        return (error.Type, error.Code);
    }

    private static IReadOnlyList<Error> Validate(string? assignee, Guid? userId, string? reasonCode) =>
        new ReassignApprovalValidator().Validate(
            new ReassignApprovalCommand(User(9), EmployeeScope.WholeTenant, Guid.CreateVersion7(), assignee, userId, reasonCode, IfMatch: null));

    private static string[] Fields(IReadOnlyList<Error> errors) => [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];
}
