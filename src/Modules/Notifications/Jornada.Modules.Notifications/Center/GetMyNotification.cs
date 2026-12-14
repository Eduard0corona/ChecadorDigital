using Jornada.Application;
using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Notifications.Center;

/// <summary>
/// One notification of the person (07 API-Notifications: "la app abre el detalle con <c>GET /me/notifications/{id}</c>", <c>PA-021-9</c>): what a push or an
/// e-mail opens with its opaque <c>nid</c> (<c>PA-021-11</c>), after signing in.
/// </summary>
/// <param name="Person">The authenticated person.</param>
/// <param name="NotificationId">The notification.</param>
internal sealed record GetMyNotificationQuery(UserId Person, Guid NotificationId) : IQuery<MyNotificationView>;

/// <summary>Reads a notification the person sees (<see cref="MyNotifications.VisibleTo"/>); any other id is not found.</summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c): reading it does not mark it read. A GET is safe (RFC 9110 §9.2.1) and a preview or a retry must not change it; the
/// app marks it read when it opens it (UX-040: "abrir notificación (la marca leída)") with <c>POST /me/notifications/{id}/read</c>, which answers the same
/// view.
/// </remarks>
internal sealed class GetMyNotificationHandler(NotificationsDbContext context, IClock clock, ILogger<GetMyNotificationHandler> logger)
    : IQueryHandler<GetMyNotificationQuery, MyNotificationView>
{
    public async Task<Result<MyNotificationView>> Handle(GetMyNotificationQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var row = await context.Notifications.AsNoTracking()
            .VisibleTo(query.Person, MyNotifications.Now(clock))
            .SingleOrDefaultAsync(row => row.Id == query.NotificationId, cancellationToken)
            .ConfigureAwait(false);
        return row is null ? NotFound() : MyNotifications.View(row, logger);
    }

    /// <summary>The same answer for a notification of another person, of another tenant, held, expired or that does not exist (07 §1.3).</summary>
    internal static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No tienes una notificación con ese id.");
}
