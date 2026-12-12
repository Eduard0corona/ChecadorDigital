using Jornada.Application;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// Queues the recalculation of the workdays that an acceptance of the agreement of register can tie (BLK-F1-020 part 20h; 07 §5.2: Attendance consumes
/// <see cref="AgreementAcceptedV1"/> for the <c>NoAgreement</c> flag).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the recalculation is a safety net. A workday is tied to the version in force for the worker at its first punch (<see cref="Domain.Workdays.WorkdayResult.AgreementVersionId"/>), and an
/// acceptance is recorded when it happens, so it changes only the workdays whose first punch is at or after it: those whose recalculation read Compliance
/// while the acceptance was being recorded, before its commit. A workday falls on the local date of its first punch or the one before (RN-004), and the
/// local date of an instant is its UTC date or the day before or after, so the UTC date of the acceptance and the one before, with the one more on each
/// side that <see cref="RecalcQueuePolicy.Queued"/> adds, cover them. The instant is that of the event (<see cref="IntegrationEventContext.OccurredAt"/>):
/// a delivery that comes late queues the same dates.
/// </para>
/// <para>A decline queues nothing: it never undoes an acceptance (RN-168), so no workday changes with it.</para>
/// </remarks>
internal sealed class AgreementAcceptedConsumer(WorkdayRecalcRequests requests) : IIntegrationEventConsumer<AgreementAcceptedV1>
{
    /// <summary>The reason of the dates it queues (<c>LastRecalcReason</c>).</summary>
    public const string Reason = "AgreementAccepted";

    public Task HandleAsync(AgreementAcceptedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (integrationEvent.Action != AgreementActionCode.Accepted)
        {
            return Task.CompletedTask;
        }

        var date = eventContext.OccurredAt.InUtc().Date;
        return requests.QueueAsync(eventContext.TenantId, EmployeeId.From(integrationEvent.EmployeeId), date.PlusDays(-1), date, Reason, cancellationToken);
    }
}
