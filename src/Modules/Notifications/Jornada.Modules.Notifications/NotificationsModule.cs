using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Center;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Retention;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jornada.Modules.Notifications;

/// <summary>
/// Notifications module (05 §3.2): in-app, push and e-mail notifications, preferences, disconnection windows and escalations. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class NotificationsModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "notif";

    /// <summary>
    /// Registers the module in the container: the context of the <c>notif</c> schema (BLK-F1-021 part 21b), the command and query handlers and validators
    /// of this assembly (the in-app center, part 21c) and the handlers of the category <c>Notifications</c> for the pipeline of retention and ARCO of
    /// Compliance (D56; part 21e-1), one per table.
    /// </summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<NotificationsDbContext>(Schema);

        // Registered, never called yet: the pipeline of BLK-F1-033 (part 33c-2) is their only entry, and no job deletes the notifications past their 90
        // days until it exists (D28; 06 §8).
        services.AddScoped<IPersonalDataHandler, NotificationDeliveriesHandler>();
        services.AddScoped<IPersonalDataHandler, NotificationRecordsHandler>();
        return services.AddJornadaApplication(typeof(NotificationsModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddNotificationsModule"/> and <c>AddOutboxDispatcher</c>): the consumers of the
    /// events of F1 that notify a worker, each in the tenant of its event and once per event: <c>CorrectionProposedV1</c> (N-07),
    /// <c>CorrectionReminderDueV1</c> (N-08) and <c>CorrectionResolvedV1</c> (N-10) since BLK-F1-021 part 21e-1; <c>PunchStatusChangedV1</c> (N-12),
    /// <c>MissingPunchDetectedV1</c> (N-14) and <c>AgreementVersionPublishedV1</c> (N-25) since part 21e-2. Their recipients come from Organization
    /// (<c>Recipients</c>).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddNotificationsWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<INotificationWriter, NotificationWriter>();
        services.AddIntegrationEventConsumer<CorrectionProposedV1, CorrectionProposedConsumer>();
        services.AddIntegrationEventConsumer<CorrectionReminderDueV1, CorrectionReminderConsumer>();
        services.AddIntegrationEventConsumer<CorrectionResolvedV1, CorrectionResolvedConsumer>();
        services.AddIntegrationEventConsumer<PunchStatusChangedV1, PunchReviewedConsumer>();
        services.AddIntegrationEventConsumer<MissingPunchDetectedV1, MissingPunchDetectedConsumer>();
        services.AddIntegrationEventConsumer<AgreementVersionPublishedV1, AgreementPublishedConsumer>();
        return services;
    }

    /// <summary>
    /// Applies the migrations of the <c>notif</c> schema (06 §3.9: today the notifications and their deliveries). Only <c>Jornada.DbMigrator</c> calls it
    /// (06 §9.1).
    /// </summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return NotificationsDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints under their own <c>MapGroup</c> (05 §3.3): today the in-app center of the person (07 API-Notifications, BLK-F1-021 part
    /// 21c). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapMyNotificationEndpoints();
    }
}
