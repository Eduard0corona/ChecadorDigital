using Jornada.Application;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// Takes the command <c>OpenApprovalV1</c> of another module (ADR-020; BLK-F1-019 part 19h-1) and opens the first level of its route in
/// <c>req.ApprovalStep</c>: the approver of <see cref="ApprovalRoute.FirstLevel"/>, the card the module of the subject gives
/// (<see cref="IApprovalSubjectProvider"/>) and its date of escalation. The step commits with the delivery.
/// </summary>
/// <remarks>
/// <para>
/// Idempotent by subject: a subject that already has a step opens nothing, so a delivery that is repeated opens the step once (ADR-020: idempotent by
/// subject type, subject and round; a counterproposal of the worker is a new correction and so a new subject, part 19h-4). The filtered unique index of
/// one pending step per subject keeps two concurrent deliveries from opening two: the second one fails, is retried and finds the first.
/// </para>
/// <para>
/// The delivery takes the lock of its subject (<see cref="RequestsLocks"/>) before it reads the card, as <see cref="CancelApprovalConsumer"/> does before
/// it looks for the step: if the cancellation goes first, the subject no longer waits for its approval and the card is null; if the opening goes first,
/// the cancellation waits for its commit and cancels its step. Without it, two workers could deliver both at once and leave a pending step of a subject
/// that no longer waits (part 19h-3a).
/// </para>
/// <para>
/// A command that could never be kept is logged and dropped instead of retried forever: a type, module or kind outside the port, a subject without the
/// date its route is decided on, or a subject that its module no longer finds. A type without its provider is a fault of the deployment, so the
/// delivery fails and is retried until it has one. The logs carry only the reason, never the subject or the worker (SEC-047).
/// </para>
/// </remarks>
internal sealed partial class OpenApprovalConsumer(
    RequestsDbContext context,
    IOrganizationQueries organization,
    IEnumerable<IApprovalSubjectProvider> providers,
    TimeProvider timeProvider,
    ILogger<OpenApprovalConsumer> logger)
    : IIntegrationEventConsumer<OpenApprovalV1>
{
    public async Task HandleAsync(OpenApprovalV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (!ApprovalRoute.Agrees(integrationEvent))
        {
            LogDropped(logger, DropReason.OutsideThePort);
            return;
        }

        if (integrationEvent.EffectiveFrom is not { } effectiveFrom)
        {
            LogDropped(logger, DropReason.NoEffectiveDate);
            return;
        }

        var subjectType = integrationEvent.SubjectType.ToString();
        var subjectId = integrationEvent.SubjectId;

        // Before the card is read: a cancellation of the subject that commits meanwhile waits for this delivery and finds its step (RequestsLocks).
        var subject = RequestsLocks.Subject(eventContext.TenantId, subjectType, subjectId);
        if (!await RequestsLocks.AcquireAsync(context, subject, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The lock of the subject was not granted; the delivery is retried.");
        }

        if (await context.ApprovalSteps.AnyAsync(step => step.SubjectType == subjectType && step.SubjectId == subjectId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var provider = providers.FirstOrDefault(candidate => candidate.SubjectType == integrationEvent.SubjectType)
            ?? throw new InvalidOperationException($"No module provides the subjects of type {subjectType}; the delivery is retried.");
        if (await provider.GetSummaryAsync(subjectId, cancellationToken).ConfigureAwait(false) is not { } summary)
        {
            LogDropped(logger, DropReason.NoSubject);
            return;
        }

        var employee = integrationEvent.SubjectEmployeeId;
        var policies = await organization.GetCorrectionPoliciesAsync(employee, effectiveFrom, cancellationToken).ConfigureAwait(false);
        var manager = string.Equals(policies?.EmployeeRequestApprover, ApprovalRoute.DirectManagerPolicy, StringComparison.Ordinal)
            ? await organization.GetDirectManagerAsync(employee, eventContext.OccurredAt, cancellationToken).ConfigureAwait(false)
            : null;
        var assignee = ApprovalRoute.FirstLevel(policies?.EmployeeRequestApprover, employee, manager);
        context.ApprovalSteps.Add(new ApprovalStep
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            SubjectModule = integrationEvent.SubjectModule.ToString(),
            SubjectType = subjectType,
            SubjectId = subjectId,
            SubjectEmployeeId = employee,
            RequesterUserId = integrationEvent.RequesterUserId,
            Level = 1,
            AssigneeKind = assignee.AssigneeKind,
            AssigneeEmployeeId = assignee.AssigneeEmployeeId,
            Status = RequestsVocabulary.Pending,
            DueAtUtc = (eventContext.OccurredAt + ApprovalRoute.DecisionWindow).ToDateTimeUtc(),
            SummaryJson = summary.GetRawText(),
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 1901, Level = LogLevel.Warning, Message = "An OpenApprovalV1 was dropped: {Reason}.")]
    private static partial void LogDropped(ILogger logger, DropReason reason);

    /// <summary>Why a command was dropped; an enumeration, so the log can never carry anything else (SEC-047).</summary>
    internal enum DropReason
    {
        /// <summary>A type, module or kind of a newer sender, or that do not agree with each other.</summary>
        OutsideThePort,

        /// <summary>A subject without the date its route is decided on.</summary>
        NoEffectiveDate,

        /// <summary>A subject its module does not find in the tenant of the message.</summary>
        NoSubject,
    }
}
