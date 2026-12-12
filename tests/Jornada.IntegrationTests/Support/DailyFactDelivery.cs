using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.DailyFacts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests.Support;

/// <summary>Delivers a <see cref="WorkdayRecalculatedV1"/> or a <see cref="WorkdayInputsChangedV1"/> to the consumers of the daily fact as the worker does.</summary>
internal static class DailyFactDelivery
{
    /// <summary>
    /// Runs the consumer of the recalculated workdays in its tenant, in a scope of its own and inside the transaction of a delivery
    /// (<see cref="SqlUnitOfWork.ExecuteConsumerTransactionAsync"/>, the one the worker records the inbox in), so the locks of its read of the row last until
    /// it commits.
    /// </summary>
    /// <param name="services">The services of the test.</param>
    /// <param name="tenant">The tenant of the message.</param>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="cancellationToken">Cancels the delivery.</param>
    public static Task DeliverAsync(IServiceProvider services, TenantId tenant, WorkdayRecalculatedV1 integrationEvent, CancellationToken cancellationToken) =>
        DeliverAsync<WorkdayRecalculatedV1, WorkdayRecalculatedConsumer>(services, tenant, integrationEvent, cancellationToken);

    /// <summary>Runs, as the other, the consumer of Reporting of the changed inputs of the workdays (BLK-F1-032 part 32b-3).</summary>
    /// <param name="services">The services of the test.</param>
    /// <param name="tenant">The tenant of the message.</param>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="cancellationToken">Cancels the delivery.</param>
    public static Task DeliverAsync(IServiceProvider services, TenantId tenant, WorkdayInputsChangedV1 integrationEvent, CancellationToken cancellationToken) =>
        DeliverAsync<WorkdayInputsChangedV1, PunchStatusChangedConsumer>(services, tenant, integrationEvent, cancellationToken);

    private static async Task DeliverAsync<TEvent, TConsumer>(IServiceProvider services, TenantId tenant, TEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : class
        where TConsumer : IIntegrationEventConsumer<TEvent>
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = services.CreateAsyncScope();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var consumer = scope.ServiceProvider.GetRequiredService<TConsumer>();
        var result = await scope.ServiceProvider.GetRequiredService<SqlUnitOfWork>().ExecuteConsumerTransactionAsync<bool>(
            async token =>
            {
                await consumer.HandleAsync(integrationEvent, new IntegrationEventContext(Guid.NewGuid(), tenant, clock.GetCurrentInstant()), token);
                return true;
            },
            cancellationToken);
        result.IsSuccess.ShouldBeTrue();
    }
}
