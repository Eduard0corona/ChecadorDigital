using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// Takes <see cref="ManagerChangedV1"/> (07 §5.2; RN-205; BLK-F2-004 part 4d) and moves the pending steps of the worker whose approver comes from the chain
/// of managers with <see cref="RerouteAfterManagerChangeCommand"/>, whose effect commits with the delivery. A change of another field of the assignment
/// changes nothing. The tenant is the one of the message (the transport, 05 §4.3), as for every consumer.
/// </summary>
internal sealed class ManagerChangedConsumer(IDispatcher dispatcher) : IIntegrationEventConsumer<ManagerChangedV1>
{
    public async Task HandleAsync(ManagerChangedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);

        // An event without its fields is read as a change of manager: rerouting again moves nothing that is already with its approver.
        if (integrationEvent.ChangedFields is { } fields && !fields.Contains(ManagerAssignmentField.ManagerEmployeeId))
        {
            return;
        }

        var command = new RerouteAfterManagerChangeCommand(integrationEvent.EmployeeId, integrationEvent.EffectiveDate, eventContext.MessageId);
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"The pending steps were not rerouted ({result.Error!.Code}); the delivery is retried.");
        }
    }
}

/// <summary>The pending steps of a worker after a change of their direct manager (RN-205; BLK-F2-004 part 4d).</summary>
/// <param name="Employee">The worker whose direct manager changed.</param>
/// <param name="EffectiveDate">The first day with the new manager (<see cref="ManagerChangedV1.EffectiveDate"/>).</param>
/// <param name="MessageId">The <c>MessageId</c> of the event: the <c>CauseMessageId</c> of the revisions it appends (part 4i-2a).</param>
internal sealed record RerouteAfterManagerChangeCommand(EmployeeId Employee, LocalDate EffectiveDate, Guid MessageId) : ICommand<int>;

/// <summary>
/// RN-205 over the pending steps of a worker whose direct manager changed: each one is resolved again with the chart of managers in force
/// (<see cref="PendingStepRoutes.AfterManagerChange"/>, the core of part 4a), and the one whose approver changes is <c>Superseded</c> by a new pending step
/// of the same level for the new approver, with the date of escalation and the level of escalation of the old one (<c>PA-F2-004-9</c>, conservative
/// choice), and an entry of the audit log. Returns how many steps it moved. The decided, cancelled and superseded steps never change.
/// </summary>
/// <remarks>
/// <para>
/// Idempotent by the state of the steps: a step already with its approver moves nothing, so a repeated delivery, or the events of two changes delivered in
/// any order, end with the approver of the chart in force. Each subject is moved under its lock (<see cref="RequestsLocks"/>, in the order of the subjects,
/// as <see cref="OpenApprovalConsumer"/> and <see cref="CancelApprovalConsumer"/> take it) and read again under it: a step decided or cancelled meanwhile
/// is left as it is. The old step is saved before the new one is added: the filtered unique index keeps one pending step per subject. A decision that
/// lands between the read and the save fails the delivery (the version of the row), which is retried and finds the step decided.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the chart is the one in force when the event is delivered, not the one of <see cref="RerouteAfterManagerChangeCommand.EffectiveDate"/>:
/// a change is never for a later day (Organization refuses it), so the chart in force already has it, and two changes delivered out of order still end
/// with the last manager. The date only reads the policy (<see cref="PendingStepRoutes.SpecOf"/>).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the new step has no delegation until part 4c applies <c>ApprovalDelegations</c>, and nobody is notified until
/// <c>ApprovalStepOpenedV1</c> (part 4i): the new approver finds it in the inbox, and the old one no longer does.
/// </para>
/// <para>
/// A step of an instance of a frozen route (part 4i-2a) is replaced with the next revision of its route (<see cref="RouteRevisions.AppendAsync"/>), with the
/// <c>MessageId</c> of the event and its effective date. The same event never makes two revisions of one instance: a delivery that finds its revision is a
/// repetition and moves nothing, even when a later reassignment left the step with another approver (06: the inbox of 7 days and the filtered unique index
/// of <c>CauseMessageId</c>, which lasts longer). A step without an instance (19h) is moved as before, without a revision.
/// </para>
/// </remarks>
internal sealed class RerouteAfterManagerChangeHandler(
    RequestsDbContext context,
    ITenantContext tenantContext,
    IOrganizationQueries organization,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<RerouteAfterManagerChangeCommand, int>
{
    /// <summary>The action of 06 ENT-AuditEntry for a step superseded by another one for a new approver.</summary>
    public const string ReassignedAction = "ApprovalStepReassigned";

    /// <summary>The cause of a reassignment by a change of manager, in the scope of its entry.</summary>
    public const string ManagerChangedCause = "ManagerChanged";

    public async Task<Result<int>> Handle(RerouteAfterManagerChangeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A step is of one tenant: the command runs with its tenant in scope.");
        var employee = command.Employee;
        var pending = await context.ApprovalSteps.AsNoTracking()
            .Where(step => step.SubjectEmployeeId == employee && step.Status == RequestsVocabulary.Pending)
            .Select(static step => new { step.SubjectType, step.SubjectId, step.RequesterUserId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return 0;
        }

        var conflicts = pending.Select(step => new ConflictSet(employee, new Party(step.RequesterUserId, null))).ToList();
        var chart = await ChartAsync(employee, conflicts, cancellationToken).ConfigureAwait(false);
        var policies = await organization.GetCorrectionPoliciesAsync(employee, command.EffectiveDate, cancellationToken).ConfigureAwait(false);
        var moved = 0;
        foreach (var subject in pending.OrderBy(static step => step.SubjectType, StringComparer.Ordinal).ThenBy(static step => step.SubjectId))
        {
            if (!await RequestsLocks.AcquireAsync(context, RequestsLocks.Subject(tenant, subject.SubjectType, subject.SubjectId), cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The lock of the subject was not granted; the delivery is retried.");
            }

            var step = await context.ApprovalSteps
                .SingleOrDefaultAsync(
                    row => row.SubjectType == subject.SubjectType && row.SubjectId == subject.SubjectId && row.Status == RequestsVocabulary.Pending,
                    cancellationToken)
                .ConfigureAwait(false);
            if (step is null
                || (step.FlowInstanceId is { } flow && await RouteRevisions.RepeatedAsync(context, flow, command.MessageId, cancellationToken).ConfigureAwait(false))
                || PendingStepRoutes.AfterManagerChange(step, policies?.EmployeeRequestApprover, chart) is not { } next)
            {
                continue;
            }

            var cause = new RouteRevisionCause(command.MessageId, command.EffectiveDate);
            var replacement = await PendingStepReplacement.SupersedeAsync(context, step, next, actor: null, cause, timeProvider, cancellationToken)
                .ConfigureAwait(false);
            await AuditAsync(step, replacement, command.EffectiveDate, cancellationToken).ConfigureAwait(false);
            moved++;
        }

        return moved;
    }

    /// <summary>
    /// The chart of managers in force that the resolution reads (<see cref="ApprovalRoutes.Climb"/>): the direct manager of the worker and, while the one
    /// reached may not decide a step (RN-201: the worker or the requester), the one above them (A-1), until the chain ends or closes a cycle (A-2: HR).
    /// </summary>
    private async Task<OrgChart> ChartAsync(EmployeeId employee, IReadOnlyList<ConflictSet> conflicts, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        Dictionary<EmployeeId, EmployeeId> managers = [];
        HashSet<EmployeeId> seen = [employee];
        for (var current = employee; await organization.GetDirectManagerAsync(current, now, cancellationToken).ConfigureAwait(false) is { } manager;)
        {
            managers[current] = manager;
            if (!seen.Add(manager) || !conflicts.Any(set => set.Includes(Party.OfEmployee(manager))))
            {
                break;
            }

            current = manager;
        }

        return new OrgChart(managers);
    }

    // IAuditTrail: last. Ids, codes and the day only; the actor is the system of the worker.
    private Task<long> AuditAsync(ApprovalStep step, ApprovalStep replacement, LocalDate effectiveDate, CancellationToken cancellationToken) =>
        audit.RecordAsync(
            new AuditRecord(ReassignedAction, nameof(ApprovalStep), step.Id.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["subjectType"] = step.SubjectType,
                    ["subjectId"] = step.SubjectId.ToString("D"),
                    ["employeeId"] = step.SubjectEmployeeId.Value.ToString("D"),
                    ["replacementStepId"] = replacement.Id.ToString("D"),
                    ["cause"] = ManagerChangedCause,
                    ["effectiveDate"] = LocalDatePattern.Iso.Format(effectiveDate),
                },
                Changes =
                [
                    AuditChange.Plain("Status", RequestsVocabulary.Pending, step.Status),
                    AuditChange.Plain("AssigneeKind", step.AssigneeKind, replacement.AssigneeKind),
                    AuditChange.Plain("AssigneeEmployeeId", step.AssigneeEmployeeId?.Value.ToString("D"), replacement.AssigneeEmployeeId?.Value.ToString("D")),
                ],
            },
            cancellationToken);
}

/// <summary>
/// A pending step superseded by a new pending step of the same level for another approver (RN-205, A-4; BLK-F2-004 parts 4d-1 and 4d-2): nobody decides
/// either (D14). The new one keeps the subject, the level, the card, the requester, the date of escalation and the level of escalation
/// (<c>PA-F2-004-9</c>, conservative choice), and starts without a delegation (<c>SUPUESTO</c> 42). The replacement of a step of an instance appends the
/// next revision of its frozen route in the same transaction and belongs to it (part 4i-2a, <see cref="RouteRevisions"/>): the step it supersedes was the
/// pending step of the revision before, and the filtered unique index keeps it the only one of its subject.
/// </summary>
internal static class PendingStepReplacement
{
    /// <summary>Supersedes <paramref name="step"/>, which the caller read under the lock of its subject, and adds its replacement for <paramref name="next"/>.</summary>
    /// <param name="context">The context of <c>req</c>, in the transaction of the command.</param>
    /// <param name="step">The pending step.</param>
    /// <param name="next">Who the new step waits for.</param>
    /// <param name="actor">The person who asked for it (HR of the scope or an administrator), or null for the system (a change of manager).</param>
    /// <param name="cause">The evidence of the revision: required when <paramref name="step"/> belongs to an instance, and unused otherwise.</param>
    /// <param name="timeProvider">The clock of the rows.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    public static async Task<ApprovalStep> SupersedeAsync(
        RequestsDbContext context,
        ApprovalStep step,
        Assignment next,
        UserId? actor,
        RouteRevisionCause? cause,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (step.FlowInstanceId is not null && cause is null)
        {
            throw new ArgumentException("A step of an instance is never replaced without the evidence of its revision.", nameof(cause));
        }

        var now = timeProvider.GetUtcNow();
        step.Status = RequestsVocabulary.Superseded;
        step.UpdatedAtUtc = now.UtcDateTime;
        if (actor is not null)
        {
            // A change of manager (part 4d-1) leaves the column as it was; a reassignment names who asked for it.
            step.UpdatedByUserId = actor;
        }

        // Saved apart: the filtered unique index keeps one pending step per subject until the new one takes it.
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // RN-205 over a step of an instance (part 4i-2a): the next revision of its route, saved before the step that refers to it (its foreign key).
        int? revision = step.FlowInstanceId is null ? null : await RouteRevisions.AppendAsync(context, step, next, cause!, now, cancellationToken).ConfigureAwait(false);
        var replacement = new ApprovalStep
        {
            Id = Guid.CreateVersion7(now),
            SubjectModule = step.SubjectModule,
            SubjectType = step.SubjectType,
            SubjectId = step.SubjectId,
            SubjectEmployeeId = step.SubjectEmployeeId,
            RequesterUserId = step.RequesterUserId,
            Level = step.Level,
            AssigneeKind = next.Kind.ToString(),
            AssigneeEmployeeId = next.Kind == ApproverKind.HrOfScope ? null : next.Approver?.Employee,
            AssigneeUserId = next.Kind == ApproverKind.SpecificUser ? next.Approver?.User : null,
            DelegatedFromEmployeeId = next.DelegatedFrom,
            Status = RequestsVocabulary.Pending,
            DueAtUtc = step.DueAtUtc,
            EscalationLevel = step.EscalationLevel,
            SummaryJson = step.SummaryJson,
            FlowInstanceId = step.FlowInstanceId,
            RouteRevision = revision,
            CreatedByUserId = actor,
        };
        context.ApprovalSteps.Add(replacement);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return replacement;
    }
}

/// <summary>
/// The pending step of a route of one level (BLK-F1-019 part 19h) as the core of part 4a sees it: what its level says about the approver, who it waits
/// for, and who RN-205 gives it after a change of manager.
/// </summary>
internal static class PendingStepRoutes
{
    // 19h: 48 natural hours, and nothing escalates. The rule only completes the frozen route; RN-205 never reads it.
    private static readonly EscalationRule OneLevel = new(ApprovalRoute.DecisionWindow, EscalationClock.Natural, []);

    /// <summary>
    /// What the level of <paramref name="step"/> says about its approver (06 ENT-ApprovalRoute <c>assignee</c>), which the step of 19h does not keep.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> until the frozen route is kept (<c>PA-F2-004-2</c>, part 4i), the level is read from the step. A step of a manager comes from a
    /// <c>DirectManager</c> level (19h opens no other, and a <c>ManagerOfManager</c> step is one that went up from it, A-1); a step of a specific user is
    /// a level of that user; a step of HR is a <c>DirectManager</c> level that went to HR because the worker had no manager (A-2, <c>SUPUESTO</c> 25) when
    /// <paramref name="approverPolicy"/> sends the requests to the direct manager, and a level of HR otherwise. The policy is the one in force on the day
    /// of the change, not the one the route was frozen with.
    /// </remarks>
    /// <param name="step">A pending step.</param>
    /// <param name="approverPolicy"><c>Correction.employee_request_approver</c> of the worker on the day of the change, or null without one.</param>
    public static ApproverSpec SpecOf(ApprovalStep step, string? approverPolicy)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.AssigneeKind switch
        {
            RequestsVocabulary.DirectManager or RequestsVocabulary.ManagerOfManager => new ApproverSpec(ApproverKind.DirectManager),
            RequestsVocabulary.SpecificUser => new ApproverSpec(ApproverKind.SpecificUser, new Party(step.AssigneeUserId, step.AssigneeEmployeeId)),
            _ when string.Equals(approverPolicy, ApprovalRoute.DirectManagerPolicy, StringComparison.Ordinal) => new ApproverSpec(ApproverKind.DirectManager),
            _ => new ApproverSpec(ApproverKind.HrOfScope),
        };
    }

    /// <summary>Who <paramref name="step"/> waits for (06 ENT-ApprovalStep <c>AssigneeKind</c>, the assignee and <c>DelegatedFromEmployeeId</c>).</summary>
    public static Assignment AssignmentOf(ApprovalStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var kind = Enum.Parse<ApproverKind>(step.AssigneeKind);
        return kind switch
        {
            ApproverKind.HrOfScope => Assignment.Hr,
            ApproverKind.SpecificUser => new Assignment(kind, new Party(step.AssigneeUserId, step.AssigneeEmployeeId), step.DelegatedFromEmployeeId),
            _ => new Assignment(kind, Party.OfEmployee(step.AssigneeEmployeeId ?? throw new ArgumentException("A step of a manager names them.", nameof(step))),
                step.DelegatedFromEmployeeId),
        };
    }

    /// <summary>
    /// RN-205: who the pending <paramref name="step"/> waits for after a change of manager (<see cref="ApprovalRoutes.AfterManagerChange"/> over its level,
    /// with no level decided before it), or null when it is the same person or HR as now. A step delegated by a manager (RN-202) stays while that manager
    /// is still the one the chain gives.
    /// </summary>
    /// <param name="step">A pending step.</param>
    /// <param name="approverPolicy"><c>Correction.employee_request_approver</c> of the worker on the day of the change (<see cref="SpecOf"/>).</param>
    /// <param name="chart">The chart of managers in force.</param>
    public static Assignment? AfterManagerChange(ApprovalStep step, string? approverPolicy, OrgChart chart)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(chart);
        var current = AssignmentOf(step);
        var level = new FrozenLevel(step.Level, SpecOf(step, approverPolicy), current);

        // One level: nothing decided before it, so require_distinct_approvers has nobody to compare with.
        var context = new RouteContext(new ConflictSet(step.SubjectEmployeeId, new Party(step.RequesterUserId, null)), chart, RequireDistinctApprovers: false);
        var next = ApprovalRoutes.AfterManagerChange(new FrozenRoute([level], OneLevel), step.Level, context, deciders: []).Levels[0].Assignment;
        return next.IsSameAs(Undelegated(current)) ? null : next;
    }

    /// <summary>Who <paramref name="step"/> waits for as its route gave it: the manager who delegated it (RN-202), or the assignee without a delegation.</summary>
    public static Assignment Undelegated(ApprovalStep step) => Undelegated(AssignmentOf(step));

    private static Assignment Undelegated(Assignment current) =>
        current.DelegatedFrom is { } delegator ? current with { Approver = Party.OfEmployee(delegator), DelegatedFrom = null } : current;
}
