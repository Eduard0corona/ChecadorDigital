using Jornada.Application;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>RN-205 over the pending step of a route of one level (BLK-F2-004 part 4d), and the consumer of <see cref="ManagerChangedV1"/>.</summary>
public sealed class PendingStepRoutesTests
{
    private const string DirectManagerPolicy = "direct_manager";
    private const string HrPolicy = "hr_of_scope";

    // The new manager of the worker.
    private static readonly EmployeeId B = Employee(8);

    [Fact]
    public void RN_205_a_step_of_the_direct_manager_goes_to_the_new_one()
    {
        var step = Step(RequestsVocabulary.DirectManager, M);

        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((W, B))).ShouldBe(Manager(B));
    }

    [Fact]
    public void RN_205_a_step_already_with_the_manager_in_force_stays_so_a_repeated_change_moves_nothing()
    {
        PendingStepRoutes.AfterManagerChange(Step(RequestsVocabulary.DirectManager, M), DirectManagerPolicy, Chart((W, M))).ShouldBeNull();
        PendingStepRoutes.AfterManagerChange(Step(RequestsVocabulary.DirectManager, B), HrPolicy, Chart((W, B))).ShouldBeNull(
            "the level of a manager's step is the one of the direct manager whatever the policy is now");
    }

    [Fact]
    public void RN_205_a_step_of_hr_because_the_worker_had_no_manager_goes_to_the_new_one_when_the_policy_sends_it_to_the_manager()
    {
        // SUPUESTO 25: the level is the one of the route (DirectManager), not its result (HR, A-2).
        var step = Step(RequestsVocabulary.HrOfScope);

        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((W, B))).ShouldBe(Manager(B));
        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart()).ShouldBe(Manager(M));
    }

    [Fact]
    public void RN_205_a_step_of_hr_by_the_policy_or_without_a_manager_stays_with_hr()
    {
        var step = Step(RequestsVocabulary.HrOfScope);

        PendingStepRoutes.AfterManagerChange(step, HrPolicy, Chart((W, B))).ShouldBeNull("the policy sends the requests to HR");
        PendingStepRoutes.AfterManagerChange(step, approverPolicy: null, Chart((W, B))).ShouldBeNull("a worker without a policy goes to HR, as in 19h");
        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((M, G))).ShouldBeNull("still no manager (A-2)");
    }

    [Fact]
    public void RN_205_a_step_of_a_manager_goes_to_hr_when_the_worker_no_longer_has_one()
    {
        PendingStepRoutes.AfterManagerChange(Step(RequestsVocabulary.DirectManager, M), DirectManagerPolicy, Chart((M, G))).ShouldBe(Assignment.Hr);
    }

    [Fact]
    public void RN_205_a_step_of_a_specific_user_never_moves_with_the_chart()
    {
        var step = Step(RequestsVocabulary.SpecificUser, S.Employee, S.User);

        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((W, B))).ShouldBeNull();
        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((M, G))).ShouldBeNull();
        PendingStepRoutes.SpecOf(step, DirectManagerPolicy).SpecificUser.ShouldBe(S);
    }

    [Fact]
    public void RN_205_a_step_that_went_up_to_the_manager_of_the_manager_is_a_level_of_the_direct_manager()
    {
        var step = Step(RequestsVocabulary.ManagerOfManager, G);

        PendingStepRoutes.SpecOf(step, HrPolicy).Kind.ShouldBe(ApproverKind.DirectManager);
        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((W, B))).ShouldBe(Manager(B));
    }

    [Fact]
    public void RN_202_a_step_delegated_by_the_manager_in_force_stays_and_one_of_the_former_manager_goes_to_the_new_one_without_the_delegation()
    {
        var step = Step(RequestsVocabulary.DirectManager, L, delegatedFrom: M);

        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((W, M))).ShouldBeNull();
        PendingStepRoutes.AfterManagerChange(step, DirectManagerPolicy, Chart((W, B))).ShouldBe(Manager(B), "no delegation until part 4c");
    }

    [Fact]
    public void The_assignment_of_a_step_is_read_from_its_columns()
    {
        PendingStepRoutes.AssignmentOf(Step(RequestsVocabulary.HrOfScope)).ShouldBe(Assignment.Hr);
        PendingStepRoutes.AssignmentOf(Step(RequestsVocabulary.DirectManager, M)).ShouldBe(Manager(M));
        PendingStepRoutes.AssignmentOf(Step(RequestsVocabulary.ManagerOfManager, G)).ShouldBe(Manager(G, ApproverKind.ManagerOfManager));
        PendingStepRoutes.AssignmentOf(Step(RequestsVocabulary.SpecificUser, S.Employee, S.User)).ShouldBe(new Assignment(ApproverKind.SpecificUser, S));
        PendingStepRoutes.AssignmentOf(Step(RequestsVocabulary.DirectManager, L, delegatedFrom: M)).ShouldBe(new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), M));
        Should.Throw<ArgumentException>(() => PendingStepRoutes.AssignmentOf(Step(RequestsVocabulary.DirectManager)));
    }

    [Fact]
    public void The_one_level_route_gives_the_same_approver_as_the_first_level_of_19h()
    {
        // ApprovalRoute.FirstLevel opened the step; with the same chart RN-205 moves nothing.
        foreach (var (policy, manager) in new[] { (DirectManagerPolicy, (EmployeeId?)M), (DirectManagerPolicy, null), (HrPolicy, M), ((string?)null, M) })
        {
            var first = ApprovalRoute.FirstLevel(policy, W, manager);
            var step = Step(first.AssigneeKind, first.AssigneeEmployeeId);
            var chart = manager is { } direct ? Chart((W, direct)) : Chart((M, G));

            PendingStepRoutes.AfterManagerChange(step, policy, chart).ShouldBeNull($"{policy ?? "no policy"} with{(manager is null ? "out" : string.Empty)} a manager");
        }
    }

    [Fact]
    public async Task The_consumer_reroutes_the_steps_of_the_worker_on_the_day_of_the_change()
    {
        var dispatcher = new RecordingDispatcher(Result.Success(2));
        var consumer = new ManagerChangedConsumer(dispatcher);
        var day = new LocalDate(2027, 5, 10);

        var context = Context();
        await consumer.HandleAsync(new ManagerChangedV1(W, day, [ManagerAssignmentField.ManagerEmployeeId]), context, TestContext.Current.CancellationToken);

        // With the MessageId of the delivery: the CauseMessageId of the revisions it appends (part 4i-2a).
        dispatcher.Sent.ShouldBe([new RerouteAfterManagerChangeCommand(W, day, context.MessageId)]);
    }

    [Fact]
    public async Task The_consumer_ignores_a_change_of_other_fields_and_fails_the_delivery_when_the_command_fails()
    {
        var day = new LocalDate(2027, 5, 10);
        var idle = new RecordingDispatcher(Result.Success(0));
        await new ManagerChangedConsumer(idle).HandleAsync(new ManagerChangedV1(W, day, []), Context(), TestContext.Current.CancellationToken);
        idle.Sent.ShouldBeEmpty();

        var failing = new RecordingDispatcher(Result.Failure<int>(Error.Conflict("Busy", "Ocupado.")));
        await Should.ThrowAsync<InvalidOperationException>(() =>
            new ManagerChangedConsumer(failing).HandleAsync(new ManagerChangedV1(W, day, [ManagerAssignmentField.ManagerEmployeeId]), Context(), TestContext.Current.CancellationToken));
    }

    private static IntegrationEventContext Context() => new(Guid.CreateVersion7(), TenantId.From(Guid.CreateVersion7()), Instant.FromUtc(2027, 5, 10, 15, 0));

    private static ApprovalStep Step(string kind, EmployeeId? employee = null, UserId? user = null, EmployeeId? delegatedFrom = null) => new()
    {
        Id = Guid.CreateVersion7(),
        SubjectModule = "TimeTracking",
        SubjectType = "PunchCorrection",
        SubjectId = Guid.CreateVersion7(),
        SubjectEmployeeId = W,
        RequesterUserId = Person(W).User!.Value,
        Level = 1,
        AssigneeKind = kind,
        AssigneeEmployeeId = employee,
        AssigneeUserId = user,
        DelegatedFromEmployeeId = delegatedFrom,
        Status = RequestsVocabulary.Pending,
        SummaryJson = "{}",
    };

    private sealed class RecordingDispatcher(Result<int> result) : IDispatcher
    {
        public List<object> Sent { get; } = [];

        public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken)
        {
            Sent.Add(command);
            return Task.FromResult((Result<TResult>)(object)result);
        }

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
