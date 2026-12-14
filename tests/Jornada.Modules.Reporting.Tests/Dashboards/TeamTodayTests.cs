using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Dashboards;

/// <summary>
/// The pure part of "Mi equipo hoy" (07 <c>GET /team/today</c>, UX-050, BLK-F1-032 part 32c-2): the parameters, the shift of 22:00 on its date, the order
/// by urgency with the hours in the zone of each worker, the pages, the names only in the answer, the tag and the key of the cache. Synthetic workers,
/// ids and names, no personal data (11 §3.4).
/// </summary>
public sealed class TeamTodayTests
{
    private const int TenPm = 22 * 60;

    private static readonly LocalDate Today = new(2027, 3, 10);

    private static readonly TenantId Tenant = TenantId.From(new Guid("7e000000-0000-0000-0000-000000000001"));

    private static readonly IReadOnlyDictionary<EmployeeId, EmployeePresence> Nobody = new Dictionary<EmployeeId, EmployeePresence>();

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("", true, null)]
    [InlineData("00:00", true, 0)]
    [InlineData("22:00", true, TenPm)]
    [InlineData("23:59", true, 1439)]
    [InlineData("9:00", false, null)]
    [InlineData("24:00", false, null)]
    [InlineData("22:00:00", false, null)]
    [InlineData("noche", false, null)]
    public void The_shift_is_its_start_as_HH_mm(string? text, bool valid, int? minute)
    {
        TeamToday.TryParseShift(text, out var parsed).ShouldBe(valid);
        parsed.ShouldBe(minute);
    }

    [Fact]
    public void The_date_is_a_date_of_the_calendar_and_only_today_or_yesterday_in_the_default_zone()
    {
        TeamToday.TryParseDate("2027-03-10", out var date).ShouldBeTrue();
        date.ShouldBe(Today);
        TeamToday.TryParseDate(null, out var none).ShouldBeTrue();
        none.ShouldBeNull();
        TeamToday.TryParseDate("2027-02-30", out _).ShouldBeFalse();
        TeamToday.TryParseDate("10/03/2027", out _).ShouldBeFalse();

        var now = At(2027, 3, 10, 0, 30);
        TeamToday.IsTodayOrYesterday(Today, now).ShouldBeTrue();
        TeamToday.IsTodayOrYesterday(Today.PlusDays(-1), now).ShouldBeTrue("the shift of 22:00 of yesterday, after midnight");
        TeamToday.IsTodayOrYesterday(Today.PlusDays(-2), now).ShouldBeFalse();
        TeamToday.IsTodayOrYesterday(Today.PlusDays(1), now).ShouldBeFalse();
    }

    [Fact]
    public void RF_REP_001_D54_interim_the_shift_of_22_00_with_40_scheduled_at_22_15_has_35_present_and_5_not_registered()
    {
        // D54 (DD-3): CA1 is not credited until BLK-F2-005; without its notices there is no "2 con retardo avisado", late and lateNotified stay null.
        var now = At(2027, 3, 10, 22, 15);
        var tenPm = At(2027, 3, 10, 22);
        var night = Enumerable.Range(0, 40).Select(worker => Fact(worker, start: tenPm, shift: TenPm)).ToList();
        var day = Fact(100, start: At(2027, 3, 10, 9), shift: 9 * 60);
        var presence = Enumerable.Range(0, 35).ToDictionary(Worker, worker => new EmployeePresence(Worker(worker), LiveWorkStateCode.Working, tenPm, 0));

        var board = TeamToday.Board([.. night, day], presence, now, Today, TenPm);

        board.Shift.ShouldBe("22:00");
        (board.Counters.Scheduled, board.Counters.Present, board.Counters.NotRegistered).ShouldBe((40, 35, 5), "CA1");
        (board.Counters.Late, board.Counters.LateNotified, board.Counters.AbsentJustified).ShouldBe((null, null, null));
        board.Shifts.ShouldBe([new TeamTodayShift("09:00", 1), new TeamTodayShift("22:00", 40)]);
        board.Entries.Count.ShouldBe(40, "the shift leaves the worker of 09:00 out of the list too");
        board.Entries.Take(5).ShouldAllBe(static entry => entry.State == "NotRegistered");

        // Without a shift, the worker of 09:00 is also scheduled and not registered: 41 and 6.
        var whole = TeamToday.Board([.. night, day], presence, now, Today, shift: null);
        (whole.Shift, whole.Counters.Scheduled, whole.Counters.NotRegistered).ShouldBe((null, 41, 6));
    }

    [Fact]
    public void The_list_goes_by_urgency_with_the_hours_in_the_zone_of_each_worker_and_the_flags_with_a_source()
    {
        var now = At(2027, 3, 10, 9, 20);
        var nine = At(2027, 3, 10, 9);
        var rows = new[]
        {
            Fact(0, start: nine.Plus(Duration.FromHours(1))),
            Fact(1, start: nine, missing: 1),
            Fact(2, start: nine.Plus(Duration.FromHours(2)), zone: "America/Tijuana"),
            Fact(3, start: nine, agreement: "Declined"),
            Fact(4, start: null, kind: "RestDay"),
            Fact(5, start: nine.Minus(Duration.FromHours(1))),
        };
        var presence = new Dictionary<EmployeeId, EmployeePresence>
        {
            [Worker(2)] = new(Worker(2), LiveWorkStateCode.OnBreak, nine.Plus(Duration.FromMinutes(7)), 1),
            [Worker(3)] = new(Worker(3), LiveWorkStateCode.Working, nine.Minus(Duration.FromMinutes(3)), 0),
        };

        var board = TeamToday.Board(rows, presence, now, Today, shift: null);

        board.Entries.Select(static entry => (entry.EmployeeId, entry.State))
            .ShouldBe(
            [
                (Worker(5).Value, "NotRegistered"), (Worker(1).Value, "NotRegistered"), (Worker(0).Value, "Pending"), (Worker(3).Value, "Working"),
                (Worker(2).Value, "OnBreak"), (Worker(4).Value, "NotScheduled"),
            ]);
        var onBreak = board.Entries[4];
        onBreak.FirstClockIn.ShouldBe("2027-03-10T15:07:00.000Z");
        onBreak.Local.ShouldBe(new TeamTodayLocal("America/Tijuana", "07:07", "09:00"), "Tijuana is two hours behind Mexico City until 14-mar-2027");
        onBreak.Flags.ShouldBe(["UnderReview"]);
        board.Entries[1].Flags.ShouldBe(["MissingPunch"]);
        board.Entries[3].Flags.ShouldBe(["WithoutAgreement"]);
        board.Entries[3].Local.ShouldBe(new TeamTodayLocal("America/Mexico_City", "08:57", "09:00"));
        board.Entries[5].ExpectedStart.ShouldBeNull();
        board.Entries[5].Local.ExpectedStart.ShouldBeNull();
        board.Entries.ShouldAllBe(static entry => entry.WorkMode == "OnSite");
    }

    [Fact]
    public void The_pages_follow_the_order_without_repeating_anyone_and_the_last_one_has_no_cursor()
    {
        var now = At(2027, 3, 10, 9, 20);
        var rows = Enumerable.Range(0, 7).Select(worker => Fact(worker, start: At(2027, 3, 10, 8 + (worker % 3)))).ToList();
        var board = TeamToday.Board(rows, Nobody, now, Today, shift: null);

        List<TeamTodayEntry> seen = [];
        NameCursor? cursor = null;
        var pages = 0;
        do
        {
            var (page, next) = TeamToday.Page(board, cursor, limit: 3);
            seen.AddRange(page);
            cursor = next;
            pages++;
        }
        while (cursor is not null);

        pages.ShouldBe(3);
        seen.ShouldBe(board.Entries);
        TeamToday.Page(board, after: null, limit: 7).Next.ShouldBeNull();
        TeamToday.Page(board, after: null, limit: 6).Next.ShouldNotBeNull();

        // A cursor still continues after its person left the board: the next page starts after their place.
        var (first, afterFirst) = TeamToday.Page(board, after: null, limit: 3);
        var later = board with { Entries = [.. board.Entries.Where(entry => entry.EmployeeId != first[^1].EmployeeId)] };
        TeamToday.Page(later, afterFirst, limit: 3).Page.ShouldBe(board.Entries.Skip(3).Take(3));
    }

    [Fact]
    public void The_names_are_only_in_the_answer_never_in_its_tag()
    {
        var now = At(2027, 3, 10, 9, 20);
        var board = TeamToday.Board([Fact(0, start: At(2027, 3, 10, 9)), Fact(1, start: At(2027, 3, 10, 9))], Nobody, now, Today, shift: null);
        var names = new Dictionary<EmployeeId, string> { [Worker(0)] = "Persona Uno Prueba" };

        var view = TeamToday.View(board, board.Entries, names, nextCursor: null);

        view.MetricVersion.ShouldBe("met/v1");
        view.People.Select(static person => (person.DisplayName, person.Initials)).ShouldBe([("Persona Uno Prueba", "PP"), (null, null)]);
        var renamed = TeamToday.View(board, board.Entries, new Dictionary<EmployeeId, string> { [Worker(0)] = "Otra Persona" }, nextCursor: null);
        TeamToday.Tag(renamed).ShouldBe(TeamToday.Tag(view));
        TeamToday.Tag(view with { AsOf = "2027-03-10T15:20:30.000Z" }).ShouldBe(TeamToday.Tag(view), "the moment it was computed is not in the tag");
        TeamToday.Tag(view).ShouldStartWith("W/\"");

        var arrived = TeamToday.Board(
            [Fact(0, start: At(2027, 3, 10, 9)), Fact(1, start: At(2027, 3, 10, 9))],
            new Dictionary<EmployeeId, EmployeePresence> { [Worker(1)] = new(Worker(1), LiveWorkStateCode.Working, now, 0) },
            now,
            Today,
            shift: null);
        TeamToday.Tag(TeamToday.View(arrived, arrived.Entries, names, nextCursor: null)).ShouldNotBe(TeamToday.Tag(view));
        TeamToday.Tag(view with { NextCursor = "x" }).ShouldNotBe(TeamToday.Tag(view));
    }

    [Theory]
    [InlineData("Ana Zamora", "AZ")]
    [InlineData("ana", "A")]
    [InlineData("Ángel de la Peña", "ÁP")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void The_initials_are_the_first_letters_of_the_first_and_the_last_word(string? name, string? initials) =>
        TeamToday.Initials(name).ShouldBe(initials);

    [Fact]
    public void The_key_of_the_cache_has_the_tenant_the_scope_the_team_the_shift_and_the_date_never_a_page()
    {
        var now = At(2027, 3, 10, 9, 20);
        var request = new TeamTodayRequest(EmployeeScope.WholeTenant, Team: null, Shift: null, Date: null);
        var key = TeamToday.CacheKey(Tenant, request, now);

        key.ShouldStartWith("jornada:team:today:7e000000000000000000000000000001:Team.View:all:-:-:");
        key.ShouldEndWith(":t.2027-03-10");
        TeamToday.CacheKey(TenantId.From(Guid.NewGuid()), request, now).ShouldNotBe(key);
        TeamToday.CacheKey(Tenant, request with { Scope = EmployeeScope.Nothing }, now).ShouldNotBe(key);
        TeamToday.CacheKey(Tenant, request with { Team = EmployeeScope.Nothing }, now).ShouldNotBe(key);
        TeamToday.CacheKey(Tenant, request with { Shift = TenPm }, now).ShouldContain(":1320:");
        TeamToday.CacheKey(Tenant, request with { Date = Today }, now).ShouldEndWith(":d.2027-03-10");
    }

    [Fact]
    public void The_validator_names_each_field_without_its_shape_and_a_cursor_of_other_filters_is_invalid()
    {
        var validator = new GetTeamTodayValidator();
        var viewer = UserId.From(Guid.NewGuid());
        var good = new GetTeamTodayQuery(viewer, EmployeeScope.WholeTenant, "direct", "22:00", "2027-03-10", 50, Cursor: null);
        var cursor = new NameCursor("0.0.0000000000000000000", Guid.NewGuid()).Encode(good.Filters);

        validator.Validate(good).ShouldBeEmpty();
        validator.Validate(good with { Cursor = cursor }).ShouldBeEmpty();
        validator.Validate(new GetTeamTodayQuery(viewer, EmployeeScope.WholeTenant, "todos", "22", "ayer", 201, cursor))
            .Select(static error => error.FieldErrors!.Keys.Single())
            .ShouldBe(["scope", "shift", "date", "limit", "cursor"]);
        validator.Validate(good with { Shift = "06:00", Cursor = cursor }).ShouldHaveSingleItem().FieldErrors!.Keys.ShouldBe(["cursor"]);
    }

    private static DailyEmployeeFact Fact(
        int worker,
        Instant? start,
        int? shift = null,
        string zone = "America/Mexico_City",
        string kind = "Workday",
        string? agreement = "Accepted",
        int missing = 0) => new()
        {
            TenantId = Tenant,
            EmployeeId = Worker(worker),
            WorkdayDate = Today.ToDateOnly(),
            EmployerId = Employer,
            WorkSiteId = Leon,
            DayKind = kind,
            ScheduleKind = kind == "Workday" ? "Fixed" : "None",
            ScheduledMinutes = kind == "Workday" ? 480 : 0,
            ExpectedStartUtc = start?.ToDateTimeUtc(),
            ShiftStartLocalMinute = shift,
            RegistrationGraceMinutes = 10,
            AgreementStatus = agreement,
            ReferenceTimeZone = zone,
            EffectiveWorkMode = "OnSite",
            MissingPunchOpenCount = missing,
        };
}
