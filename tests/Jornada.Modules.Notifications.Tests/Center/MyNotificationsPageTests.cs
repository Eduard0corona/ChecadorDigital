using System.Globalization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Notifications.Center;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Center;

/// <summary>
/// The shape of a page of the in-app center (07 §1.5; BLK-F1-021 part 21c): the size of the page, a cursor bound to the filter <c>unread</c>, and the time of
/// the server cut to the millisecond of the columns.
/// </summary>
public sealed class MyNotificationsPageTests
{
    private static readonly UserId Person = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));
    private static readonly Guid Last = Guid.Parse("0199c000-0000-7000-8000-0000000000b2");
    private static readonly DateTime CreatedAt = new(2027, 7, 15, 18, 0, 0, 123, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, "list=me-notifications&unread=")]
    [InlineData(true, "list=me-notifications&unread=true")]
    [InlineData(false, "list=me-notifications&unread=false")]
    public void The_cursor_keeps_the_filter_unread_and_nothing_else(bool? unread, string filters)
    {
        ListMyNotificationsHandler.Filters(Query(unread)).ShouldBe(filters);
        ListMyNotificationsHandler.Filters(Query(unread) with { IncludeTotal = true, Limit = 7 }).ShouldBe(filters, "includeTotal and limit change no row");
    }

    [Fact]
    public void A_cursor_says_when_the_last_notification_of_the_page_was_created_and_its_id()
    {
        var filters = ListMyNotificationsHandler.Filters(Query(unread: true));
        var cursor = new NameCursor(CreatedAt.Ticks.ToString(CultureInfo.InvariantCulture), Last).Encode(filters);

        ListMyNotificationsHandler.After(cursor, filters).ShouldBe(new ListMyNotificationsHandler.PageMark(CreatedAt, Last));
    }

    [Fact]
    public void A_cursor_of_another_filter_or_list_or_that_does_not_decode_is_refused_with_its_field()
    {
        var unread = Query(unread: true);
        var cursor = new NameCursor(CreatedAt.Ticks.ToString(CultureInfo.InvariantCulture), Last).Encode(ListMyNotificationsHandler.Filters(unread));
        var validator = new ListMyNotificationsValidator();

        validator.Validate(unread with { Cursor = cursor }).ShouldBeEmpty();
        foreach (var refused in new[]
        {
            Query(unread: false) with { Cursor = cursor },
            Query(unread: null) with { Cursor = cursor },
            unread with { Cursor = new NameCursor(CreatedAt.Ticks.ToString(CultureInfo.InvariantCulture), Last).Encode("list=me&status=") },
            unread with { Cursor = new NameCursor("ayer", Last).Encode(ListMyNotificationsHandler.Filters(unread)) },
            unread with { Cursor = new NameCursor("99999999999999999999", Last).Encode(ListMyNotificationsHandler.Filters(unread)) },
            // Nineteen digits: a long, but past the last tick of DateTime.
            unread with { Cursor = new NameCursor("4000000000000000000", Last).Encode(ListMyNotificationsHandler.Filters(unread)) },
            unread with { Cursor = "no-es-un-cursor" },
            unread with { Cursor = string.Empty },
        })
        {
            var errors = validator.Validate(refused);
            errors.Select(static error => error.Code).ShouldBe([ErrorCodes.ValidationFailed], refused.Cursor);
            errors.Single().FieldErrors!.Keys.ShouldBe(["cursor"], refused.Cursor);
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(1, true)]
    [InlineData(200, true)]
    [InlineData(0, false)]
    [InlineData(201, false)]
    [InlineData(-1, false)]
    public void A_page_has_from_1_to_200_notifications(int? limit, bool valid)
    {
        var errors = new ListMyNotificationsValidator().Validate(Query(unread: null) with { Limit = limit });

        if (valid)
        {
            errors.ShouldBeEmpty();
        }
        else
        {
            errors.Single().FieldErrors!.Keys.ShouldBe(["limit"]);
        }
    }

    [Fact]
    public void The_time_of_the_server_is_cut_to_the_millisecond_of_the_columns()
    {
        var clock = new FixedClock(Instant.FromDateTimeUtc(CreatedAt).PlusTicks(9_999));

        var now = MyNotifications.Now(clock);

        now.ShouldBe(CreatedAt);
        now.Kind.ShouldBe(DateTimeKind.Utc);
    }

    private static ListMyNotificationsQuery Query(bool? unread) => new(Person, unread, IncludeTotal: false, Limit: null, Cursor: null);

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
