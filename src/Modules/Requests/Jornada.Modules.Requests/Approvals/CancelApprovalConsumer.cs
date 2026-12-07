using Jornada.Application;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// Takes the command <c>CancelApprovalV1</c> of another module (ADR-020; BLK-F1-019 part 19h-2) and cancels the pending steps of its subject in
/// <c>req.ApprovalStep</c>, so they leave the inbox. Nobody decided them: the step keeps no decision, only its status <c>Cancelled</c> and when it changed.
/// </summary>
/// <remarks>
/// Idempotent: a step already cancelled, decided or never opened is left as it is. A subject whose command to open arrives after this one (a retry of
/// the outbox) is not opened either: its module no longer gives its card (<see cref="IApprovalSubjectProvider"/> answers null for a subject that does
/// not wait for its approval), and one whose delivery runs at the same time is waited for: both take the lock of the subject (<see cref="RequestsLocks"/>).
/// A reason outside the port is logged and dropped; the log carries only that fact (SEC-047).
/// </remarks>
internal sealed partial class CancelApprovalConsumer(RequestsDbContext context, TimeProvider timeProvider, ILogger<CancelApprovalConsumer> logger)
    : IIntegrationEventConsumer<CancelApprovalV1>
{
    public async Task HandleAsync(CancelApprovalV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (!Enum.IsDefined(integrationEvent.SubjectType) || !Enum.IsDefined(integrationEvent.Reason))
        {
            LogOutsideThePort(logger);
            return;
        }

        var subjectType = integrationEvent.SubjectType.ToString();
        var subjectId = integrationEvent.SubjectId;

        // An opening of the subject that has not committed yet is waited for, so its step is found (RequestsLocks; OpenApprovalConsumer).
        var subject = RequestsLocks.Subject(eventContext.TenantId, subjectType, subjectId);
        if (!await RequestsLocks.AcquireAsync(context, subject, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The lock of the subject was not granted; the delivery is retried.");
        }

        var pending = await context.ApprovalSteps
            .Where(step => step.SubjectType == subjectType && step.SubjectId == subjectId && step.Status == RequestsVocabulary.Pending)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var step in pending)
        {
            step.Status = RequestsVocabulary.Cancelled;
            step.UpdatedAtUtc = now;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 1902, Level = LogLevel.Warning, Message = "A CancelApprovalV1 outside the port was dropped.")]
    private static partial void LogOutsideThePort(ILogger logger);
}
