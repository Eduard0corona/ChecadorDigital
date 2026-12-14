using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Notifications.Center;

/// <summary>
/// A notification as its recipient reads it in the in-app center (07 API-Notifications, RF-NOT-002, UX-040): the full text, built when it is read from its
/// template and its values (<c>PA-021-10</c>), the screen it opens and whether it was read.
/// </summary>
/// <param name="Id">The notification: the opaque <c>nid</c> a push or an e-mail carries (<c>PA-021-11</c>).</param>
/// <param name="EventCode">The event of the catalog (09 §7.2), such as <c>CorrectionProposed</c>: what the center filters and draws by.</param>
/// <param name="Title">Its in-app title (es-MX).</param>
/// <param name="Body">Its in-app body (es-MX), with the details of the record of its recipient (06 <b>DP</b>).</param>
/// <param name="DeepLink">The screen it opens: a path of the application (<c>/…</c>), never a URL.</param>
/// <param name="CreatedAt">When it was created (07 <c>Instant</c>); the order of the center.</param>
/// <param name="ReadAt">When its recipient read it; null while unread.</param>
internal sealed record MyNotificationView(Guid Id, string EventCode, string Title, string Body, string DeepLink, string CreatedAt, string? ReadAt);

/// <summary>A page of the in-app center, the newest first (07 §1.5).</summary>
/// <param name="Items">The notifications of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
/// <param name="Total">
/// With <c>includeTotal=true</c>, how many notifications the filters give across every page (07 §1.5); with <c>unread=true</c>, the counter of the bell
/// (RF-NOT-002 CA1). Null without it.
/// </param>
internal sealed record MyNotificationPage(IReadOnlyList<MyNotificationView> Items, string? NextCursor, int? Total);

/// <summary>What every operation of the in-app center shares: which notifications the person sees, the time it reads by, and how a row is shown.</summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c): the person sees only the notifications whose recipient they are in the tenant of the token (07
/// <c>/me/notifications</c>), that were already delivered (<c>DeliverAfterUtc</c>, RN-150: a notification held by the disconnection window "se entrega" when
/// the window opens, and the deadlines of RN-163 count from that delivery) and that have not expired (<c>ExpiresAtUtc</c>, 90 days, 06 §8: the retention
/// that deletes them arrives with BLK-F1-033, and until then an expired one is already gone for its recipient). Any other id is not found (404), the same
/// answer for one of another person, of another tenant, held, expired or that does not exist (07 §1.3).
/// </para>
/// <para>
/// The time is that of the server's clock (NodaTime <see cref="IClock"/>) cut to the millisecond of the columns (<c>datetime2(3)</c>), so the instant that
/// selects a row is exactly the one written as its read mark, which the check <c>CK_Notification_ReadAtUtc</c> needs to be at or after its creation.
/// </para>
/// </remarks>
internal static partial class MyNotifications
{
    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>The time of the server, to the millisecond.</summary>
    /// <param name="clock">The clock of the server.</param>
    public static DateTime Now(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var now = clock.GetCurrentInstant().ToDateTimeUtc();
        return new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
    }

    /// <summary>The notifications <paramref name="person"/> sees at <paramref name="now"/>: theirs, delivered and not expired.</summary>
    /// <param name="rows">The notifications of the tenant (the tenant filter and row-level security already apply).</param>
    /// <param name="person">The authenticated person.</param>
    /// <param name="now">The time of the server (<see cref="Now"/>).</param>
    public static IQueryable<Notification> VisibleTo(this IQueryable<Notification> rows, UserId person, DateTime now) =>
        rows.Where(row => row.RecipientUserId == person && row.DeliverAfterUtc <= now && row.ExpiresAtUtc > now);

    /// <summary>A notification as its recipient reads it, with its text built from its template; a text that cannot be built is generic and logged by its reason only.</summary>
    /// <param name="row">The notification.</param>
    /// <param name="logger">Where the reason of a generic text goes: never the payload, its values nor any id.</param>
    public static MyNotificationView View(Notification row, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(logger);
        var text = NotificationTexts.Read(row.TitleKey, row.PayloadJson);
        if (text.Unreadable is { } reason)
        {
            LogGenericText(logger, reason);
        }

        return new MyNotificationView(
            row.Id,
            row.EventCode,
            text.Title,
            text.Body,
            row.DeepLink,
            Format(row.CreatedAtUtc),
            row.ReadAtUtc is { } readAt ? Format(readAt) : null);
    }

    /// <summary>An instant of a column as 07 writes it: RFC 3339 in UTC with milliseconds.</summary>
    private static string Format(DateTime utc) => InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    [LoggerMessage(EventId = 2101, Level = LogLevel.Warning, Message = "A notification of the in-app center is shown with a generic text: {Reason}.")]
    private static partial void LogGenericText(ILogger logger, UnreadableText reason);
}
