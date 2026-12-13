using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Notifications.Center;
using Jornada.Modules.Notifications.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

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
    /// Registers the module in the container: the context of the <c>notif</c> schema (BLK-F1-021 part 21b) and the command and query handlers and validators
    /// of this assembly (the in-app center, part 21c).
    /// </summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<NotificationsDbContext>(Schema);
        return services.AddJornadaApplication(typeof(NotificationsModule).Assembly);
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
