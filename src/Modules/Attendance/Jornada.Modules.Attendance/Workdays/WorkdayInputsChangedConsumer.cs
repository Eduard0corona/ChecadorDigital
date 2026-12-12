using Jornada.Application;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// Queues the recalculation of the dates whose inputs changed (05 §11.2, 06 ENT-RecalcQueue; BLK-F1-017 part 17c-2): the dates of the change and one more
/// on each side, with the change as the reason (<see cref="WorkdayRecalcRequests"/>).
/// </summary>
internal sealed class WorkdayInputsChangedConsumer(WorkdayRecalcRequests requests) : IIntegrationEventConsumer<WorkdayInputsChangedV1>
{
    public Task HandleAsync(WorkdayInputsChangedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        return requests.QueueAsync(
            eventContext.TenantId, integrationEvent.EmployeeId, integrationEvent.From, integrationEvent.To, integrationEvent.Reason.ToString(), cancellationToken);
    }
}
