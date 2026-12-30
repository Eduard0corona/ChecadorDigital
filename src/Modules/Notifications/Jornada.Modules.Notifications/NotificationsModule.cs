using Azure.Identity;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Center;
using Jornada.Modules.Notifications.Contracts.NotificationRequests;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Notifications.Escalation;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Retention;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
    /// Compliance (D56; part 21e-1), one per table, and since BLK-F1-033 part 33i-1d-2a that of the notice of an escalated missing punch (<c>Requests</c>).
    /// Since BLK-F1-009 part 9e, the port of the other modules (<see cref="INotificationRequests"/>, 05 §3.4): the
    /// e-mail of an activation code, over the settings of the e-mail (<see cref="EmailDeliveryOptions.Section"/>, read here without checking them: only the
    /// worker sends, and checks them when it starts) and the sender of the host, which here refuses to send; the worker replaces it
    /// (<see cref="AddNotificationsWorker"/>). It replaces the answer of Organization, whose e-mail is off.
    /// </summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<NotificationsDbContext>(Schema);

        // Whether e-mail is on, for every host (the API refuses an invitation by e-mail while it is off, D58); the sender stays the one that refuses to send.
        services.AddOptions<EmailDeliveryOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<EmailDeliveryOptions>, EmailDeliveryOptionsSetup>());
        services.TryAddSingleton<IEmailSender>(DisabledEmailSender.Instance);
        services.Replace(ServiceDescriptor.Singleton<INotificationRequests, EmailNotificationRequests>());

        // Registered, never called yet: the pipeline of BLK-F1-033 (part 33c-2) is their only entry, and no job deletes the notifications past their 90
        // days until it exists (D28; 06 §8). Since BLK-F1-033 part 33i-1d-2a, the notice of an escalated missing punch (Requests, R-LAB), which nothing
        // deletes. Since part 33g-1f-2b, the suppression and the retention of the notifications ask the signed boundary first, which refuses them; only
        // the role of retention runs it, and any other identity gets 229 (it fails closed in every host).
        services.AddScoped<SignedNotificationSuppressionReader>();
        services.AddScoped<IPersonalDataHandler, NotificationDeliveriesHandler>();
        services.AddScoped<IPersonalDataHandler, NotificationRecordsHandler>();
        services.AddScoped<IPersonalDataHandler, MissingPunchEscalationNoticeHandler>();
        return services.AddJornadaApplication(typeof(NotificationsModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddNotificationsModule"/> and <c>AddOutboxDispatcher</c>): the consumers of the
    /// events of F1 that notify a worker, each in the tenant of its event and once per event: <c>CorrectionProposedV1</c> (N-07),
    /// <c>CorrectionReminderDueV1</c> (N-08) and <c>CorrectionResolvedV1</c> (N-10) since BLK-F1-021 part 21e-1; <c>PunchStatusChangedV1</c> (N-12),
    /// <c>MissingPunchDetectedV1</c> (N-14) and <c>AgreementVersionPublishedV1</c> (N-25) since part 21e-2; and since part 21g-1 <c>MissingPunchEscalatedV1</c>
    /// (N-14 escalated), which delivers the notice of the occurrence to its direct manager or to HR by web (<see cref="IEscalationNoticeDelivery"/>). Their
    /// recipients come from Organization (<c>Recipients</c>). Since part 21f, the e-mail of the notifications (D58): its settings (<see cref="EmailDeliveryOptions.Section"/>, off by default
    /// and checked when the worker starts), its sender (Azure Communication Services with the managed identity of the worker, only with e-mail on), the
    /// reader of the addresses of the accounts, and the job that sends the pending e-mails every minute, which the worker registers only with e-mail on.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddNotificationsWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<EmailDeliveryOptions>().ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<EmailDeliveryOptions>, EmailDeliveryOptionsSetup>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EmailDeliveryOptions>, EmailDeliveryOptionsValidator>());

        // The sender of the worker replaces the one of the module, which refuses to send (part 9e: the e-mail of an activation code goes out through it too).
        services.Replace(ServiceDescriptor.Singleton<IEmailSender>(static provider => CreateEmailSender(provider)));
        services.AddAccountEmailAddresses();
        services.TryAddScoped<EmailDeliveryJob>();
        services.TryAddScoped<EmailDeliveryFanOut>();
        services.AddHostedService<EmailDeliverySchedule>();

        services.TryAddScoped<INotificationWriter, NotificationWriter>();
        services.AddIntegrationEventConsumer<CorrectionProposedV1, CorrectionProposedConsumer>();
        services.AddIntegrationEventConsumer<CorrectionReminderDueV1, CorrectionReminderConsumer>();
        services.AddIntegrationEventConsumer<CorrectionResolvedV1, CorrectionResolvedConsumer>();
        services.AddIntegrationEventConsumer<PunchStatusChangedV1, PunchReviewedConsumer>();
        services.AddIntegrationEventConsumer<MissingPunchDetectedV1, MissingPunchDetectedConsumer>();
        services.AddIntegrationEventConsumer<AgreementVersionPublishedV1, AgreementPublishedConsumer>();

        // The weekly summary (BLK-F1-028 part 28h-1): N-24 to the worker when a version is issued, and N-35 to HR of the scope when an objection opens its
        // case, with the recipients of Organization (Attendance removed both declarations without consumer, ADR-IMP-008).
        services.AddIntegrationEventConsumer<TimesheetIssuedV1, TimesheetIssuedConsumer>();
        services.AddIntegrationEventConsumer<TimesheetObjectionCaseOpenedV1, TimesheetObjectionCaseOpenedConsumer>();

        // The notice of an escalated missing punch by web (RN-025, D59; part 21g-1): its delivery, which the reconciliation of part 21g-2 calls too, revalidates
        // the occurrence with Attendance (IAttendanceQueries), so the worker that consumes it also adds the module Attendance.
        services.TryAddScoped<IEscalationNoticeDelivery, EscalationNoticeDelivery>();
        services.AddIntegrationEventConsumer<MissingPunchEscalatedV1, MissingPunchEscalatedConsumer>();

        // Its reconciliation (RN-025, D59; part 21g-2): hourly per tenant while its switch is on (off by default), from the open escalated occurrences of
        // Attendance, never from the outbox. Its options are validated when the worker starts, on or off.
        services.AddOptions<MissingPunchReconciliationOptions>().ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<MissingPunchReconciliationOptions>, MissingPunchReconciliationOptionsSetup>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MissingPunchReconciliationOptions>, MissingPunchReconciliationOptionsValidator>());
        services.TryAddScoped<MissingPunchNoticeReconciliationJob>();
        services.TryAddScoped<MissingPunchNoticeReconciliationFanOut>();
        services.AddHostedService<MissingPunchNoticeReconciliationSchedule>();
        return services;
    }

    /// <summary>
    /// Whether e-mail is on in the configuration of a host (<see cref="EmailDeliveryOptions.Section"/>:Enabled, D58), as the module reads it: the worker
    /// registers the issuer of the activation codes, with its pepper, only then (BLK-F1-009 part 9e).
    /// </summary>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>Whether e-mail is on.</returns>
    public static bool EmailEnabled(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = new EmailDeliveryOptions();
        new EmailDeliveryOptionsSetup(configuration).Configure(options);
        return options.Enabled;
    }

    /// <summary>
    /// The sender of e-mail of the environment: <see cref="DisabledEmailSender"/> with e-mail off (D58), which refuses to send; with e-mail on, the one of ACS,
    /// entering with the managed identity of the worker (<c>AZURE_CLIENT_ID</c> for a user-assigned one; SEC-037), never with a key.
    /// </summary>
    private static IEmailSender CreateEmailSender(IServiceProvider provider)
    {
        var options = provider.GetRequiredService<IOptions<EmailDeliveryOptions>>().Value;
        if (!options.Enabled)
        {
            return DisabledEmailSender.Instance;
        }

        var identity = provider.GetRequiredService<IConfiguration>()[EncryptionServiceCollectionExtensions.ManagedIdentityClientIdKey] is { Length: > 0 } clientId
            ? ManagedIdentityId.FromUserAssignedClientId(clientId)
            : ManagedIdentityId.SystemAssigned;
        return AcsEmailSender.Create(options, new ManagedIdentityCredential(identity), provider.GetRequiredService<ILogger<AcsEmailSender>>());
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
