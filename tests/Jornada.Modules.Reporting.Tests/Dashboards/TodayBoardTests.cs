using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Domain.Dashboards;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Dashboards;

/// <summary>
/// The pure part of the board of the day (07 <c>GET /dashboards/today</c>, BLK-F1-032 part 32c-1): the row of today of each worker, the counters with
/// null for what has no source, the tag of the answer and the key of the cache. Synthetic workers and ids, no personal data (11 §3.4).
/// </summary>
public sealed class TodayBoardTests
{
    private static readonly LocalDate Today = new(2027, 3, 10);

    /// <summary>09:20 in Mexico City, 15:20 UTC (no daylight saving time since 2022).</summary>
    private static readonly Instant Now = At(2027, 3, 10, 9, 20);

    private static readonly TenantId Tenant = TenantId.From(new Guid("7e000000-0000-0000-0000-000000000001"));

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("", true, null)]
    [InlineData("direct", true, ManagerReach.DirectReports)]
    [InlineData("chain", true, ManagerReach.WholeChain)]
    [InlineData("Direct", false, null)]
    [InlineData("team", false, null)]
    [InlineData("all", false, null)]
    public void The_parameter_scope_is_direct_chain_or_nothing(string? scope, bool valid, ManagerReach? expected)
    {
        TodayBoard.TryParseReach(scope, out var reach).ShouldBe(valid);
        reach.ShouldBe(expected);
    }

    [Fact]
    public void Narrowing_to_the_team_never_widens_the_scope_and_null_is_the_whole_tenant()
    {
        TodayBoard.Intersect(null, null).ShouldBeNull();
        TodayBoard.Intersect(null, [Worker(1)]).ShouldBe([Worker(1)]);
        TodayBoard.Intersect([Worker(1), Worker(2)], null).ShouldBe([Worker(1), Worker(2)]);
        TodayBoard.Intersect([Worker(1), Worker(2)], [Worker(2), Worker(3)]).ShouldBe([Worker(2)]);
        TodayBoard.Intersect([Worker(1)], []).ShouldBeEmpty();
    }

    [Fact]
    public void The_row_of_today_is_the_one_whose_date_is_today_in_its_own_zone()
    {
        // 00:30 in Mexico City is 22:30 of the day before in Tijuana (UTC-8 until 14-mar-2027).
        var now = At(2027, 3, 10, 0, 30);
        var rows = new[]
        {
            Fact(0, Today),
            Fact(0, Today.PlusDays(-1)),
            Fact(1, Today, zone: "America/Tijuana"),
            Fact(1, Today.PlusDays(-1), zone: "America/Tijuana"),
            Fact(2, Today, zone: "Not/AZone"),
            Fact(3, Today.PlusDays(1)),
        };

        var today = TodayBoard.Today(rows, now);

        today.Select(static row => (row.EmployeeId, row.WorkdayDate))
            .ShouldBe([(Worker(0), Today.ToDateOnly()), (Worker(1), Today.PlusDays(-1).ToDateOnly()), (Worker(2), Today.ToDateOnly())]);
    }

    [Fact]
    public void A_worker_transferred_between_zones_with_two_dates_of_today_keeps_the_later_one()
    {
        var now = At(2027, 3, 10, 0, 30);

        var today = TodayBoard.Today([Fact(0, Today.PlusDays(-1), zone: "America/Tijuana"), Fact(0, Today)], now);

        today.ShouldHaveSingleItem().WorkdayDate.ShouldBe(Today.ToDateOnly());
    }

    [Fact]
    public void The_input_of_the_classifier_reads_the_schedule_the_threshold_the_mode_and_the_presence()
    {
        var start = At(2027, 3, 10, 9);
        var presence = new EmployeePresence(Worker(0), LiveWorkStateCode.OnBreak, start, PunchesUnderReview: 2);

        var input = TodayBoard.Input(Fact(0, Today, start: start, grace: 15, mode: "Remote"), presence);

        input.ShouldBe(new PresenceInput(Worker(0), true, start, Duration.FromMinutes(15), LiveWorkState.OnBreak, start, WorkMode.Remote, 2));
    }

    [Fact]
    public void Without_a_presence_a_worker_is_off_with_nothing_in_review_and_a_missing_or_negative_threshold_is_zero()
    {
        var start = At(2027, 3, 10, 9);

        var withoutGrace = TodayBoard.Input(Fact(0, Today, start: start, grace: null), presence: null);
        var negative = TodayBoard.Input(Fact(0, Today, start: start, grace: -5), presence: null);
        var restDay = TodayBoard.Input(Fact(0, Today, start: null, kind: "RestDay"), presence: null);

        withoutGrace.ShouldBe(new PresenceInput(Worker(0), true, start, Duration.Zero, LiveWorkState.Off, null, WorkMode.OnSite, 0));
        negative.RegistrationGrace.ShouldBe(Duration.Zero);
        restDay.Scheduled.ShouldBeFalse();
        restDay.ExpectedStart.ShouldBeNull();
    }

    [Fact]
    public void The_board_counts_people_of_today_per_MET_005_with_the_missing_punches_and_the_agreements_of_the_rows()
    {
        var nine = At(2027, 3, 10, 9);
        var rows = new[]
        {
            // In since 08:55: present and scheduled.
            Fact(0, Today, start: nine),
            // Without an entry past 09:00 + 10 min: "sin registrar".
            Fact(1, Today, start: nine),
            // Without an entry, still within 09:00 + 30 min: scheduled, pending, remote; pending re-acceptance is not "sin convenio".
            Fact(2, Today, start: nine, grace: 30, mode: "Remote", agreement: "PendingReacceptance"),
            // Starts at 10:00: not scheduled yet (PROG_hoy), declined the agreement.
            Fact(3, Today, start: nine.Plus(Duration.FromHours(1)), agreement: "Declined"),
            // Rest day and working: present, outside the rate.
            Fact(4, Today, start: null, kind: "RestDay"),
            // On a break with two punches in review and a missing punch open, without an agreement.
            Fact(5, Today, start: nine, agreement: "WithoutAgreement", missing: 1),
        };
        var presence = new Dictionary<EmployeeId, EmployeePresence>
        {
            [Worker(0)] = new(Worker(0), LiveWorkStateCode.Working, nine - Duration.FromMinutes(5), 0),
            [Worker(4)] = new(Worker(4), LiveWorkStateCode.Working, nine, 0),
            [Worker(5)] = new(Worker(5), LiveWorkStateCode.OnBreak, nine, 2),
        };

        var board = TodayBoard.View(rows, presence, Now, Today);

        board.AsOf.ShouldBe("2027-03-10T15:20:00.000Z");
        board.Date.ShouldBe("2027-03-10");
        board.MetricVersion.ShouldBe("met/v1");
        board.Counters.ShouldBe(new TodayBoardCounters(
            Scheduled: 4,
            Present: 3,
            Working: 2,
            OnBreak: 1,
            NotRegistered: 1,
            Remote: 1,
            UnderReview: 1,
            MissingPunches: 1,
            WithoutAgreement: 2,
            Late: null,
            LateNotified: null,
            AbsentJustified: null,
            Traveling: null,
            Alerts: null,
            KiosksOffline: null));
        board.PresenceRate.ShouldBe(new TodayBoardRate(0.5m, 2, 4));
    }

    [Fact]
    public void Without_an_agreement_is_null_when_a_row_predates_the_column_never_zero()
    {
        var board = TodayBoard.View([Fact(0, Today), Fact(1, Today, agreement: null)], new Dictionary<EmployeeId, EmployeePresence>(), Now, Today);

        board.Counters.WithoutAgreement.ShouldBeNull();
    }

    [Fact]
    public void An_empty_board_has_zeros_where_there_is_a_source_a_rate_without_value_and_the_date_of_the_anchor()
    {
        var board = TodayBoard.View([], new Dictionary<EmployeeId, EmployeePresence>(), Now, Today);

        board.Date.ShouldBe("2027-03-10");
        board.Counters.Scheduled.ShouldBe(0);
        board.Counters.Present.ShouldBe(0);
        board.Counters.Remote.ShouldBe(0);
        board.Counters.UnderReview.ShouldBe(0);
        board.Counters.MissingPunches.ShouldBe(0);
        board.Counters.WithoutAgreement.ShouldBe(0);
        board.Counters.Late.ShouldBeNull();
        board.Counters.KiosksOffline.ShouldBeNull();
        board.PresenceRate.ShouldBe(new TodayBoardRate(null, 0, 0));
    }

    [Fact]
    public void The_date_of_the_answer_is_the_one_most_rows_share_and_the_later_one_on_a_tie()
    {
        var yesterday = Today.PlusDays(-1);
        var empty = new Dictionary<EmployeeId, EmployeePresence>();

        TodayBoard.View([Fact(0, yesterday), Fact(1, yesterday), Fact(2, Today)], empty, Now, Today).Date.ShouldBe("2027-03-09");
        TodayBoard.View([Fact(0, yesterday), Fact(1, Today)], empty, Now, Today).Date.ShouldBe("2027-03-10");
    }

    [Fact]
    public void The_tag_is_weak_ignores_when_the_board_was_computed_and_changes_with_any_counter()
    {
        var board = TodayBoard.View([Fact(0, Today, start: At(2027, 3, 10, 9))], new Dictionary<EmployeeId, EmployeePresence>(), Now, Today);
        var tag = TodayBoard.Tag(board);

        tag.ShouldMatch("^W/\"[A-Za-z0-9_-]{16}\"$");
        TodayBoard.Tag(board with { AsOf = "2027-03-10T15:20:30.000Z" }).ShouldBe(tag);
        TodayBoard.Tag(board with { Counters = board.Counters with { NotRegistered = 0 } }).ShouldNotBe(tag);
        TodayBoard.Tag(board with { Counters = board.Counters with { WithoutAgreement = null } }).ShouldNotBe(tag);
        TodayBoard.Tag(board with { Date = "2027-03-11" }).ShouldNotBe(tag);
        TodayBoard.Tag(board with { PresenceRate = board.PresenceRate with { Denominator = 2 } }).ShouldNotBe(tag);
    }

    [Theory]
    [InlineData("W/\"abc\"", true)]
    [InlineData("\"abc\"", true)]
    [InlineData("\"other\", W/\"abc\"", true)]
    [InlineData("*", true)]
    [InlineData("W/\"other\"", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void If_None_Match_compares_weakly_over_a_list_of_tags_or_any(string? ifNoneMatch, bool matches) =>
        TodayBoard.Matches(ifNoneMatch, "W/\"abc\"").ShouldBe(matches);

    [Fact]
    public void A_scope_is_described_by_ids_only_and_in_a_stable_order()
    {
        var employer = new OrganizationUnit(AssignmentScope.Employer, new Guid("e0000000-0000-0000-0000-000000000001"));
        var site = new OrganizationUnit(AssignmentScope.WorkSite, new Guid("5e000000-0000-0000-0000-000000000001"));

        TodayBoard.Describe(EmployeeScope.WholeTenant).ShouldBe("all");
        TodayBoard.Describe(EmployeeScope.Nothing).ShouldBe("none");
        TodayBoard.Describe(EmployeeScope.Within(employer).Union(EmployeeScope.Within(site)))
            .ShouldBe(TodayBoard.Describe(EmployeeScope.Within(site).Union(EmployeeScope.Within(employer))));
        TodayBoard.Describe(EmployeeScope.TeamOf(Worker(7), ManagerReach.WholeChain))
            .ShouldBe("e.00000000000000000000000000000008;s.0;t.WholeChain;u.");
        TodayBoard.Describe(EmployeeScope.TeamOf(Worker(7))).ShouldNotBe(TodayBoard.Describe(EmployeeScope.TeamOf(Worker(7), ManagerReach.WholeChain)));
    }

    [Fact]
    public void The_key_of_the_cache_separates_tenants_scopes_teams_filters_and_days_and_shares_the_same_scope()
    {
        var request = new TodayBoardRequest(EmployeeScope.WholeTenant, Team: null, WorkSiteId: null, DepartmentId: null);
        var key = TodayBoard.CacheKey(Tenant, request, Now);
        var other = TenantId.From(new Guid("7e000000-0000-0000-0000-000000000002"));

        key.ShouldBe("jornada:dashboards:today:7e000000000000000000000000000001:Team.View:all:-:-:-:2027-03-10");
        TodayBoard.CacheKey(Tenant, request, Now + Duration.FromMinutes(1)).ShouldBe(key);
        TodayBoard.CacheKey(other, request, Now).ShouldNotBe(key);
        TodayBoard.CacheKey(Tenant, request with { Scope = EmployeeScope.TeamOf(Worker(1)) }, Now).ShouldNotBe(key);
        TodayBoard.CacheKey(Tenant, request with { Team = EmployeeScope.TeamOf(Worker(1)) }, Now).ShouldNotBe(key);
        TodayBoard.CacheKey(Tenant, request with { WorkSiteId = Leon }, Now).ShouldNotBe(key);
        TodayBoard.CacheKey(Tenant, request with { DepartmentId = Leon }, Now).ShouldNotBe(key);
        TodayBoard.CacheKey(Tenant, request, At(2027, 3, 11, 0)).ShouldEndWith(":2027-03-11");
    }

    [Fact]
    public void The_key_of_the_cache_keeps_its_length_whatever_the_units_of_the_scope_and_still_tells_them_apart()
    {
        var units = Enumerable.Range(1, 60)
            .Select(static index => new OrganizationUnit(AssignmentScope.Department, new Guid($"de000000-0000-0000-0000-{index:D12}")))
            .ToArray();
        var wide = units.Aggregate(EmployeeScope.Nothing, static (scope, unit) => scope.Union(EmployeeScope.Within(unit)));
        var narrower = units[..^1].Aggregate(EmployeeScope.Nothing, static (scope, unit) => scope.Union(EmployeeScope.Within(unit)));
        var request = new TodayBoardRequest(wide, Team: wide, WorkSiteId: Leon, DepartmentId: Leon);
        var key = TodayBoard.CacheKey(Tenant, request, Now);

        TodayBoard.Describe(wide).Length.ShouldBeGreaterThan(1024);
        TodayBoard.ScopeKey(wide).Length.ShouldBe(43);
        TodayBoard.ScopeKey(EmployeeScope.WholeTenant).ShouldBe("all");
        TodayBoard.ScopeKey(EmployeeScope.Nothing).ShouldBe("none");
        key.Length.ShouldBeLessThan(256);
        TodayBoard.CacheKey(Tenant, request with { Scope = narrower }, Now).ShouldNotBe(key);
        TodayBoard.CacheKey(Tenant, request with { Team = narrower }, Now).ShouldNotBe(key);
        TeamToday.CacheKey(Tenant, new TeamTodayRequest(wide, wide, Shift: null, Date: null), Now).Length.ShouldBeLessThan(256);
    }

    private static DailyEmployeeFact Fact(
        int worker,
        LocalDate date,
        string zone = "America/Mexico_City",
        Instant? start = null,
        int? grace = 10,
        string mode = "OnSite",
        string kind = "Workday",
        string? agreement = "Accepted",
        int missing = 0) => new()
        {
            TenantId = Tenant,
            EmployeeId = Worker(worker),
            WorkdayDate = date.ToDateOnly(),
            EmployerId = Employer,
            WorkSiteId = Leon,
            DayKind = kind,
            ScheduleKind = kind == "Workday" ? "Fixed" : "None",
            ScheduledMinutes = kind == "Workday" ? 480 : 0,
            ExpectedStartUtc = start?.ToDateTimeUtc(),
            RegistrationGraceMinutes = grace,
            AgreementStatus = agreement,
            ReferenceTimeZone = zone,
            EffectiveWorkMode = mode,
            MissingPunchOpenCount = missing,
        };
}
