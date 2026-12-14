using Jornada.Application;
using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Notifications.Center;

/// <summary>Marks one notification of the person read (07 API-Notifications <c>POST /me/notifications/{id}/read</c>; RF-NOT-002 CA1, UX-040).</summary>
/// <param name="Person">The authenticated person.</param>
/// <param name="NotificationId">The notification.</param>
internal sealed record MarkMyNotificationReadCommand(UserId Person, Guid NotificationId) : ICommand<MyNotificationView>;

/// <summary>Marks every notification of the person read (07 API-Notifications <c>POST /me/notifications/read-all</c>; UX-040: "marcar todo como leído").</summary>
/// <param name="Person">The authenticated person.</param>
internal sealed record MarkAllMyNotificationsReadCommand(UserId Person) : ICommand<Unit>;

/// <summary>
/// Writes the read mark: only <c>ReadAtUtc</c> and the update columns of 06 §1.4 (<c>UpdatedAtUtc</c>, <c>UpdatedByUserId</c>), the only columns of
/// <c>notif.Notification</c> the application may update (<c>db/security/table-classes.json</c>, class <c>Suppressible</c>), in one statement per call.
/// </summary>
/// <remarks>
/// <para>
/// Both are idempotent (07 API-Notifications: "Idem —", no <c>Idempotency-Key</c>): a notification already read keeps the instant it was first read, and
/// marking it again changes nothing, so a retry or two devices that open it at once leave the same row.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c): marking all of them marks those the person sees at that instant (<see cref="MyNotifications.VisibleTo"/>); one
/// held by the disconnection window (RN-150) arrives unread later. It answers 204: the app reads the counter again.
/// </para>
/// </remarks>
internal sealed class MarkMyNotificationsReadHandler(NotificationsDbContext context, IClock clock, ILogger<MarkMyNotificationsReadHandler> logger)
    : ICommandHandler<MarkMyNotificationReadCommand, MyNotificationView>, ICommandHandler<MarkAllMyNotificationsReadCommand, Unit>
{
    public async Task<Result<MyNotificationView>> Handle(MarkMyNotificationReadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = MyNotifications.Now(clock);
        var visible = context.Notifications.VisibleTo(command.Person, now).Where(row => row.Id == command.NotificationId);
        await MarkAsync(visible, command.Person, now, cancellationToken).ConfigureAwait(false);
        var row = await visible.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? GetMyNotificationHandler.NotFound() : MyNotifications.View(row, logger);
    }

    public async Task<Result<Unit>> Handle(MarkAllMyNotificationsReadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = MyNotifications.Now(clock);
        await MarkAsync(context.Notifications.VisibleTo(command.Person, now), command.Person, now, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }

    /// <summary>Marks read, at <paramref name="now"/>, the unread notifications among <paramref name="rows"/>.</summary>
    private static Task<int> MarkAsync(IQueryable<Notification> rows, UserId person, DateTime now, CancellationToken cancellationToken)
    {
        UserId? reader = person;
        return rows.Where(static row => row.ReadAtUtc == null).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(static row => row.ReadAtUtc, now)
                .SetProperty(static row => row.UpdatedAtUtc, now)
                .SetProperty(static row => row.UpdatedByUserId, reader),
            cancellationToken);
    }
}
