using System.Globalization;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Notifications.Center;

/// <summary>
/// The in-app center of the person (07 API-Notifications <c>GET /me/notifications?unread=&amp;cursor=</c>, RF-NOT-002, UX-040), the newest first, by pages of
/// a cursor (07 §1.5).
/// </summary>
/// <param name="Person">The authenticated person: only the notifications whose recipient they are.</param>
/// <param name="Unread">True: only the unread ones; false: only the read ones; null: all of them.</param>
/// <param name="IncludeTotal">Whether the page carries how many notifications the filters give (07 §1.5, <c>?includeTotal=true</c>).</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListMyNotificationsQuery(UserId Person, bool? Unread, bool IncludeTotal, int? Limit, string? Cursor) : IQuery<MyNotificationPage>;

/// <summary>The shape of the page; never the values in the messages.</summary>
internal sealed class ListMyNotificationsValidator : IValidator<ListMyNotificationsQuery>
{
    public IReadOnlyList<Error> Validate(ListMyNotificationsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Error.InvalidField("limit", ErrorCodes.ValidationFailed, "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ListMyNotificationsHandler.After(instance.Cursor, ListMyNotificationsHandler.Filters(instance)) is null)
        {
            errors.Add(Error.InvalidField("cursor", ErrorCodes.ValidationFailed, "El cursor no es válido o es de una lista con otros filtros."));
        }

        return errors;
    }
}

/// <summary>
/// Reads one page of the center in the order of its clustered index (<c>CIX_Notification</c>: tenant, recipient, <c>CreatedAtUtc</c> and <c>Id</c>, both
/// descending), so a page is one seek of the person's rows.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c): <c>unread</c> has three values, as the center has two tabs (RF-NOT-002: "Leídas y no leídas"): <c>true</c> lists
/// the unread ones, <c>false</c> the read ones, and without it, all of them.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c, <c>PA-021-13</c>): the counter of the bell (RF-NOT-002 CA1: "el ícono muestra 3") is the count of 07 §1.5,
/// <c>GET /me/notifications?unread=true&amp;includeTotal=true&amp;limit=1</c>, which 07 offers to every bounded list, rather than a route 07 does not have. A
/// person's notifications live 90 days, a few a day, far below the bound of 10,000 of 07 §1.5, and they are counted over the same seek of the clustered
/// index.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the cursor keeps when the last row was created and its id, with the filters (<c>unread</c>), as the other lists do with
/// <see cref="NameCursor"/>: a cursor of another filter is refused with 400 (07 §1.5). <c>includeTotal</c> and <c>limit</c> change no row, so they are not
/// part of it.
/// </para>
/// </remarks>
internal sealed class ListMyNotificationsHandler(NotificationsDbContext context, IClock clock, ILogger<ListMyNotificationsHandler> logger)
    : IQueryHandler<ListMyNotificationsQuery, MyNotificationPage>
{
    public async Task<Result<MyNotificationPage>> Handle(ListMyNotificationsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var now = MyNotifications.Now(clock);
        var rows = context.Notifications.AsNoTracking().VisibleTo(query.Person, now);
        rows = query.Unread switch
        {
            true => rows.Where(static row => row.ReadAtUtc == null),
            false => rows.Where(static row => row.ReadAtUtc != null),
            null => rows,
        };

        int? total = query.IncludeTotal ? await rows.CountAsync(cancellationToken).ConfigureAwait(false) : null;
        var filters = Filters(query);
        if (After(query.Cursor, filters) is { } after)
        {
            // Keyset: the notifications after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them.
            rows = rows.Where(row => row.CreatedAtUtc < after.CreatedAtUtc || (row.CreatedAtUtc == after.CreatedAtUtc && row.Id < after.Id));
        }

        var size = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows
            .OrderByDescending(static row => row.CreatedAtUtc)
            .ThenByDescending(static row => row.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var kept = page.Take(size).ToList();
        var next = page.Count > size
            ? new NameCursor(kept[^1].CreatedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture), kept[^1].Id).Encode(filters)
            : null;
        return new MyNotificationPage([.. kept.Select(row => MyNotifications.View(row, logger))], next, total);
    }

    /// <summary>The filters of the center as its cursor keeps them.</summary>
    internal static string Filters(ListMyNotificationsQuery query) => string.Join(
        '&',
        "list=me-notifications",
        "unread=" + query.Unread switch { true => "true", false => "false", null => string.Empty });

    /// <summary>Where the previous page ended, or null when the cursor does not decode or is of another list.</summary>
    internal static PageMark? After(string? cursor, string filters)
    {
        if (NameCursor.Decode(cursor, filters) is not { } decoded
            || decoded.Name.Length is 0 or > 19
            || !decoded.Name.All(char.IsAsciiDigit)
            || !long.TryParse(decoded.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new PageMark(new DateTime(ticks, DateTimeKind.Utc), decoded.Id);
    }

    /// <summary>Where the previous page ended: when its last notification was created, and its id.</summary>
    internal sealed record PageMark(DateTime CreatedAtUtc, Guid Id);
}
