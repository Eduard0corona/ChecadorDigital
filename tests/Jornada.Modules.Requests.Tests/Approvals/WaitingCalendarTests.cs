using Jornada.Application;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Scheduling.Contracts.Approvers;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Shouldly;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The calendar of whoever a step waits for (03 RN-203 "Calendario de quien espera", RN-220, <c>PA-F2-004-45</c>, <c>-49</c> and the technical resolution
/// of <c>-75</c>; BLK-F2-004 part 4j-2): the examples of RN-203 and of 10 «Terminado cuando» (a change of zone, a holiday, a break), over the contracts of
/// Scheduling, Organization and Platform answered by hand.
/// </summary>
public sealed class WaitingCalendarTests
{
    private static readonly FallbackBusinessHours NineToSixOnWeekdays = Fallback(9, 18);

    private static readonly StatutoryHoliday ConstitutionDay = new(new LocalDate(2027, 2, 1), "constitution", null, false, "LFT art. 74 II");

    [Fact]
    public async Task RN_203_a_manager_without_a_schedule_takes_their_own_fallback_and_48_business_hours_from_friday_8_january_2027_at_17_are_monday_18_at_11()
    {
        var calendar = new Calendar(date => Unscheduled(date, MexicoCity));
        var fallbacks = new Fallbacks(NineToSixOnWeekdays, Fallback(7, 20));
        var opened = Local(MexicoCity, 2027, 1, 8, 17);

        var hours = await Reader(calendar, fallbacks).ReadAsync(Manager(M), opened, Duration.FromHours(48), Token);

        // 1 h on Friday, 45 h from Monday 11 to Friday 15 and 2 h on Monday 18 (RN-203); the value of the tenant (07:00–20:00) is never read.
        BusinessTime.Advance(opened, Duration.FromHours(48), hours.Hours).ShouldBe(Local(MexicoCity, 2027, 1, 18, 11));
        fallbacks.OfTenant.ShouldBeEmpty();
        fallbacks.ForApprover.ShouldAllBe(read => read.Approver == M);
    }

    [Fact]
    public async Task RN_203_HR_as_a_group_takes_the_fallback_of_the_tenant_in_its_zone_and_24_business_hours_from_friday_22_january_2027_at_17_are_wednesday_27_at_14()
    {
        var calendar = new Calendar(static _ => throw new InvalidOperationException("A group has no calendar of its own."));
        var fallbacks = new Fallbacks(Fallback(7, 20), NineToSixOnWeekdays);
        var opened = Local(MexicoCity, 2027, 1, 22, 17);

        var hours = await Reader(calendar, fallbacks, holidays: ConstitutionDay).ReadAsync(Assignment.Hr, opened, Duration.FromHours(24), Token);

        BusinessTime.Advance(opened, Duration.FromHours(24), hours.Hours).ShouldBe(Local(MexicoCity, 2027, 1, 27, 14), "1 h + 9 h + 9 h + 5 h");
        calendar.Reads.ShouldBeEmpty();
        fallbacks.ForApprover.ShouldBeEmpty("only the value of the level Tenant (PA-F2-004-49)");
    }

    [Fact]
    public async Task PA_F2_004_49_a_national_holiday_stops_the_fallback_of_a_group_a_local_one_does_not_and_a_user_without_a_record_counts_as_the_group()
    {
        var opened = Local(MexicoCity, 2027, 1, 29, 17);
        var local = new StatutoryHoliday(new LocalDate(2027, 2, 2), "local-election", "JAL", true, "LFT art. 74 IX");
        var withoutRecord = new Assignment(ApproverKind.SpecificUser, new Party(User(9), null));

        async Task<Instant?> DueAsync(Assignment waitingFor, params StatutoryHoliday[] holidays)
        {
            var hours = await Reader(new Calendar(static _ => throw new InvalidOperationException("No calendar.")), new Fallbacks(null, NineToSixOnWeekdays), holidays: holidays)
                .ReadAsync(waitingFor, opened, Duration.FromHours(24), Token);
            return BusinessTime.Advance(opened, Duration.FromHours(24), hours.Hours);
        }

        // 1 h on Friday, the national Monday 1-feb-2027 stops it, 9 h + 9 h + 5 h: Thursday 4-feb at 14:00, whatever the local holidays of the requester.
        (await DueAsync(Assignment.Hr, ConstitutionDay)).ShouldBe(Local(MexicoCity, 2027, 2, 4, 14));
        (await DueAsync(Assignment.Hr, ConstitutionDay, local)).ShouldBe(Local(MexicoCity, 2027, 2, 4, 14), "a holiday of a state never counts for the group");
        (await DueAsync(withoutRecord, ConstitutionDay)).ShouldBe(Local(MexicoCity, 2027, 2, 4, 14), "an approver without a record has the fallback of the group");
        (await DueAsync(Assignment.Hr)).ShouldBe(Local(MexicoCity, 2027, 2, 3, 14), "control: without the holiday it is Wednesday");
    }

    [Fact]
    public async Task RN_220_an_approver_with_a_record_and_without_a_schedule_uses_their_own_adjustment_of_the_key_never_the_one_of_the_tenant()
    {
        var fallbacks = new Fallbacks(Fallback(8, 12), NineToSixOnWeekdays);
        var opened = Local(MexicoCity, 2027, 1, 11, 8);

        var hours = await Reader(new Calendar(date => Unscheduled(date, MexicoCity)), fallbacks).ReadAsync(Manager(G), opened, Duration.FromHours(6), Token);

        BusinessTime.Advance(opened, Duration.FromHours(6), hours.Hours).ShouldBe(Local(MexicoCity, 2027, 1, 12, 10), "4 h on Monday and 2 h on Tuesday");
        fallbacks.ForApprover.ShouldNotBeEmpty();
        fallbacks.ForApprover.ShouldAllBe(read => read.Approver == G);
        fallbacks.OfTenant.ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_203_a_change_of_zone_counts_each_day_in_the_zone_of_the_approver_that_day()
    {
        var opened = Local(Tijuana, 2027, 1, 12, 17);
        var moved = new Calendar(date => Unscheduled(date, date < new LocalDate(2027, 1, 13) ? Tijuana : MexicoCity));
        var stayed = new Calendar(date => Unscheduled(date, Tijuana));

        var afterMoving = await Reader(moved, new Fallbacks(NineToSixOnWeekdays, NineToSixOnWeekdays)).ReadAsync(Manager(M), opened, Duration.FromHours(2), Token);
        var withoutMoving = await Reader(stayed, new Fallbacks(NineToSixOnWeekdays, NineToSixOnWeekdays)).ReadAsync(Manager(M), opened, Duration.FromHours(2), Token);

        // 1 h on Tuesday in Tijuana (UTC−8), then Wednesday from 09:00 in Ciudad de México (UTC−6).
        BusinessTime.Advance(opened, Duration.FromHours(2), afterMoving.Hours).ShouldBe(Instant.FromUtc(2027, 1, 13, 16, 0));
        BusinessTime.Advance(opened, Duration.FromHours(2), withoutMoving.Hours).ShouldBe(Instant.FromUtc(2027, 1, 13, 18, 0), "control: Wednesday in Tijuana");
        moved.Reads.Single().First.ShouldBe(new LocalDate(2027, 1, 12), "from the day before the date of the opening in UTC");
    }

    [Fact]
    public async Task RN_203_a_holiday_and_a_free_day_of_the_approver_count_nothing_and_never_take_the_fallback()
    {
        var calendar = new Calendar(static date => date.Day switch
        {
            11 or 14 => Working(date, MexicoCity, (9, 18)),
            12 => new ApproverDay(date, ApproverDayKind.Holiday, MexicoCity.Id, []),
            _ => new ApproverDay(date, ApproverDayKind.Off, MexicoCity.Id, []),
        });
        var fallbacks = new Fallbacks(NineToSixOnWeekdays, NineToSixOnWeekdays);
        var opened = Local(MexicoCity, 2027, 1, 11, 17);

        var hours = await Reader(calendar, fallbacks).ReadAsync(Manager(M), opened, Duration.FromHours(2), Token);

        BusinessTime.Advance(opened, Duration.FromHours(2), hours.Hours).ShouldBe(Local(MexicoCity, 2027, 1, 14, 10), "1 h on Monday, none on Tuesday or Wednesday");
        (fallbacks.ForApprover.Count, fallbacks.OfTenant.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task RN_203_a_break_declared_in_the_fallback_is_taken_away_once_and_the_hours_of_a_schedule_are_never_cut_again()
    {
        var withLunch = NineToSixOnWeekdays with { Breaks = [new FallbackBreak(new LocalTime(14, 0), new LocalTime(15, 0))] };
        var monday = Local(MexicoCity, 2027, 1, 11, 9);
        var tuesday = Local(MexicoCity, 2027, 1, 12, 9);

        var unscheduled = await Reader(new Calendar(date => Unscheduled(date, MexicoCity)), new Fallbacks(withLunch, withLunch))
            .ReadAsync(Manager(M), monday, Duration.FromHours(6), Token);
        // Continuous hours over the break of the fallback (hallazgo 5115259324 de la revisión de #609): cutting the break again would end at 16:00.
        var scheduled = await Reader(new Calendar(date => Working(date, MexicoCity, (9, 18))), new Fallbacks(withLunch, withLunch))
            .ReadAsync(Manager(M), tuesday, Duration.FromHours(6), Token);

        BusinessTime.Advance(monday, Duration.FromHours(6), unscheduled.Hours).ShouldBe(Local(MexicoCity, 2027, 1, 11, 16), "09–14 and 15–16");
        BusinessTime.Advance(tuesday, Duration.FromHours(6), scheduled.Hours).ShouldBe(Local(MexicoCity, 2027, 1, 12, 15), "its hours are its own: the break of the fallback is not taken from them");
    }

    [Fact]
    public async Task PA_F2_004_75_a_proved_absence_takes_the_fallback_of_the_tenant_in_its_zone_with_national_holidays_and_an_unscheduled_day_the_approvers()
    {
        // Placed in Tijuana until Friday 29-jan-2027 and proved not placed after it (a termination); the tenant sets 10:00–19:00.
        var calendar = new Calendar(static date => date <= new LocalDate(2027, 1, 29)
            ? Unscheduled(date, Tijuana)
            : new ApproverDay(date, ApproverDayKind.NotPlaced, null, []));
        var fallbacks = new Fallbacks(NineToSixOnWeekdays, Fallback(10, 19));
        var opened = Local(Tijuana, 2027, 1, 29, 17);

        var hours = await Reader(calendar, fallbacks, holidays: ConstitutionDay).ReadAsync(Manager(M), opened, Duration.FromHours(2), Token);

        // 1 h on Friday in Tijuana; the weekend and the national Monday count nothing; Tuesday from 10:00 in Ciudad de México (the zone of the tenant).
        BusinessTime.Advance(opened, Duration.FromHours(2), hours.Hours).ShouldBe(Local(MexicoCity, 2027, 2, 2, 11));
        fallbacks.ForApprover.Select(static read => read.Day).ShouldBe([new LocalDate(2027, 1, 29)], "only the day the approver is unscheduled");
        fallbacks.OfTenant.ShouldContain(new LocalDate(2027, 2, 2));
        fallbacks.OfTenant.ShouldAllBe(day => day > new LocalDate(2027, 1, 29), "never on a day the approver is placed");
    }

    [Fact]
    public async Task SUPUESTO_261_an_unknown_calendar_or_a_reading_that_does_not_agree_never_takes_the_fallback_nor_fixes_a_due_date_and_warns_without_ids()
    {
        var opened = Local(MexicoCity, 2027, 1, 11, 9);
        var fallbacks = new Fallbacks(NineToSixOnWeekdays, NineToSixOnWeekdays);
        var log = new Capture();

        var unknown = await Reader(new Calendar(static _ => throw new InvalidOperationException("Never read."), unknown: true), fallbacks, log)
            .ReadAsync(Manager(M), opened, Duration.FromHours(4), Token);
        var notPlacedByOrganization = await Reader(new Calendar(date => Unscheduled(date, MexicoCity)), new Fallbacks(null, NineToSixOnWeekdays), log)
            .ReadAsync(Manager(M), opened, Duration.FromHours(4), Token);
        var notOfTzdb = await Reader(new Calendar(static date => new ApproverDay(date, ApproverDayKind.Unscheduled, "Mars/Olympus", [])), fallbacks, log)
            .ReadAsync(Manager(M), opened, Duration.FromHours(4), Token);
        var aDayMissing = await Reader(new Calendar(date => Working(date, MexicoCity, (9, 18)), tamper: static days => [.. days.Skip(1)]), fallbacks, log)
            .ReadAsync(Manager(M), opened, Duration.FromHours(4), Token);
        // The same count with a date repeated and one missing (hallazgo 5115388736 de la revisión de #609): the dates are checked, not only the count.
        var aDateRepeated = await Reader(new Calendar(date => Working(date, MexicoCity, (9, 18)), tamper: static days => [days[0], days[0], .. days.Skip(2)]), fallbacks, log)
            .ReadAsync(Manager(M), opened, Duration.FromHours(4), Token);
        var control = await Reader(new Calendar(date => Working(date, MexicoCity, (9, 18))), fallbacks, log).ReadAsync(Manager(M), opened, Duration.FromHours(4), Token);

        new[] { unknown, notPlacedByOrganization, notOfTzdb, aDayMissing, aDateRepeated }.ShouldAllBe(hours => hours == WaitingHours.Unknown);
        control.Status.ShouldBe(WaitingStatus.Known);
        fallbacks.OfTenant.ShouldBeEmpty("an unknown approver never takes the fallback of the tenant");
        Should.Throw<InvalidOperationException>(() => unknown.BusinessHoursOf());

        // One bounded warning each, with its reason and no id (D26).
        log.Entries.Select(static entry => (entry.Id, entry.Level)).ShouldBe(Enumerable.Repeat((1919, LogLevel.Warning), 5));
        log.Entries.Select(static entry => entry.Values["Gap"]).ShouldBe([WaitingGap.NotProved, WaitingGap.NotCoherent, WaitingGap.NotCoherent, WaitingGap.NotCoherent, WaitingGap.NotCoherent]);
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(M.ToString(), StringComparison.OrdinalIgnoreCase) && entry.Values.Count == 2);
    }

    [Fact]
    public async Task RN_203_the_calendar_is_read_in_stretches_and_a_shift_over_midnight_is_merged_with_the_next_day_across_the_boundary_to_the_exact_end()
    {
        // Off until Tuesday 2-feb-2027, the last day of the first stretch (from 3-jan); a shift 22:00–06:00 that day and 06:00–10:00 on Wednesday.
        var calendar = new Calendar(static date => date.Day switch
        {
            2 when date.Month == 2 => Working(date, MexicoCity, (22, 30)),
            3 when date.Month == 2 => Working(date, MexicoCity, (6, 10)),
            _ => new ApproverDay(date, ApproverDayKind.Off, MexicoCity.Id, []),
        });
        var opened = Local(MexicoCity, 2027, 1, 4, 9);

        var hours = await Reader(calendar, new Fallbacks(NineToSixOnWeekdays, NineToSixOnWeekdays)).ReadAsync(Manager(M), opened, Duration.FromHours(12), Token);

        calendar.Reads.Select(static read => (read.First, read.Last))
            .ShouldBe([(new LocalDate(2027, 1, 3), new LocalDate(2027, 2, 2)), (new LocalDate(2027, 2, 3), new LocalDate(2027, 3, 5))]);
        hours.Hours.ShouldBe([new Interval(Local(MexicoCity, 2027, 2, 2, 22), Local(MexicoCity, 2027, 2, 3, 10))], "one stretch, never two");
        BusinessTime.Advance(opened, Duration.FromHours(12), hours.Hours).ShouldBe(Local(MexicoCity, 2027, 2, 3, 10), "the exact end");
    }

    [Fact]
    public async Task RN_203_a_later_day_in_another_zone_can_fill_a_gap_before_the_instant_so_the_reading_goes_on_until_no_later_day_can_move_it()
    {
        // Monday 11-jan-2027 in Tijuana, 20:00–21:00 and 23:00–24:00 (04:00–05:00Z and 07:00–08:00Z on Tuesday); on Tuesday a proved absence takes the
        // fallback of the tenant, 00:00–01:00 in Ciudad de México (06:00–07:00Z), which falls in the gap.
        ApproverDay DayOf(LocalDate date, bool absentOnTuesday) => date.Day switch
        {
            11 => Working(date, Tijuana, (20, 21), (23, 24)),
            12 when absentOnTuesday => new ApproverDay(date, ApproverDayKind.NotPlaced, null, []),
            _ => new ApproverDay(date, ApproverDayKind.Off, Tijuana.Id, []),
        };
        var opened = Instant.FromUtc(2027, 1, 12, 4, 0);
        var fallbacks = new Fallbacks(NineToSixOnWeekdays, Fallback(0, 1));

        var absent = await Reader(new Calendar(date => DayOf(date, absentOnTuesday: true)), fallbacks).ReadAsync(Manager(M), opened, Duration.FromHours(2), Token);
        var off = await Reader(new Calendar(date => DayOf(date, absentOnTuesday: false)), fallbacks).ReadAsync(Manager(M), opened, Duration.FromHours(2), Token);

        BusinessTime.Advance(opened, Duration.FromHours(2), absent.Hours).ShouldBe(Instant.FromUtc(2027, 1, 12, 7, 0));
        BusinessTime.Advance(opened, Duration.FromHours(2), off.Hours).ShouldBe(Instant.FromUtc(2027, 1, 12, 8, 0), "control: Tuesday off");
        WaitingDays.Settled(Instant.FromUtc(2027, 1, 12, 0, 0), new LocalDate(2027, 1, 12)).ShouldBeTrue();
        WaitingDays.Settled(Instant.FromUtc(2027, 1, 12, 0, 0) + Duration.Epsilon, new LocalDate(2027, 1, 12)).ShouldBeFalse();
    }

    [Fact]
    public void RN_203_hours_that_overlap_or_touch_are_one_stretch_and_an_hour_is_never_counted_twice()
    {
        var day = Local(MexicoCity, 2027, 2, 2, 20);
        Interval At(int from, int to) => new(day + Duration.FromHours(from), day + Duration.FromHours(to));

        var merged = WaitingDays.Merge([At(4, 8), At(0, 6), At(8, 9), At(11, 12), At(11, 11)]);

        merged.ShouldBe([At(0, 9), At(11, 12)]);
        BusinessTime.Advance(day, Duration.FromHours(10), merged).ShouldBe(day + Duration.FromHours(12), "9 h + 1 h: the overlap of 2 h counts once");
        BusinessTime.Advance(day, Duration.FromHours(11), merged).ShouldBeNull();
    }

    [Fact]
    public async Task RN_203_the_hours_read_are_the_business_hours_of_the_escalation_for_its_destination_and_no_one_else()
    {
        // The step waits for M and is due on Monday 11-jan-2027 at 17:00; it escalates to G, who works 09:00–18:00 in Tijuana, and then to HR.
        var due = Local(MexicoCity, 2027, 1, 11, 17);
        var step = new EscalationState(StepStatus.Pending, due, Manager(M), 0, []);
        var rule = new EscalationRule(Duration.FromHours(2), EscalationClock.Business, [Spec(ApproverKind.ManagerOfManager), Spec(ApproverKind.HrOfScope)]);
        var calendar = new Calendar(static date => date.DayOfWeek < IsoDayOfWeek.Saturday
            ? Working(date, Tijuana, (9, 18))
            : new ApproverDay(date, ApproverDayKind.Off, Tijuana.Id, []));

        // Evaluate is pure: whoever escalates learns the destination, reads its hours and evaluates again.
        var destination = ApprovalEscalations.Evaluate(step, rule, due, Context(), [], static (_, _) => []).To!;
        var hours = await Reader(calendar, new Fallbacks(null, NineToSixOnWeekdays)).ReadAsync(destination, due, rule.Window, Token);
        var outcome = ApprovalEscalations.Evaluate(step, rule, due, Context(), [], hours.BusinessHoursOf());

        outcome.ShouldBe(new EscalationOutcome(EscalationVerdict.Escalate, Manager(G, ApproverKind.ManagerOfManager), 1, Local(Tijuana, 2027, 1, 11, 17)));
        calendar.Reads.ShouldAllBe(read => read.Approver == G);
        Should.Throw<InvalidOperationException>(() => hours.BusinessHoursOf()(Assignment.Hr, due));
    }

    [Fact]
    public async Task RN_203_without_hours_in_the_most_days_nothing_is_due_and_a_window_is_positive()
    {
        var calendar = new Calendar(static date => new ApproverDay(date, ApproverDayKind.Off, MexicoCity.Id, []));
        var reader = Reader(calendar, new Fallbacks(NineToSixOnWeekdays, NineToSixOnWeekdays));
        var opened = Local(MexicoCity, 2027, 1, 11, 9);

        var hours = await reader.ReadAsync(Manager(M), opened, Duration.FromHours(1), Token);

        (hours.Status, hours.Hours.Count).ShouldBe((WaitingStatus.Known, 0));
        calendar.Reads.Count.ShouldBe(12);
        calendar.Reads.Sum(static read => Period.DaysBetween(read.First, read.Last) + 1).ShouldBe(WaitingCalendar.MaxDays);
        new EscalationRule(Duration.FromHours(1), EscalationClock.Business, []).DueAfter(opened, hours.BusinessHoursOf()(Manager(M), opened)).ShouldBeNull();
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await reader.ReadAsync(Manager(M), opened, Duration.Zero, Token));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FallbackBusinessHours Fallback(int from, int to) =>
        new([IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday], new LocalTime(from, 0), new LocalTime(to, 0), []);

    private static ApproverDay Unscheduled(LocalDate date, DateTimeZone zone) => new(date, ApproverDayKind.Unscheduled, zone.Id, []);

    /// <summary>A day with hours, each from an hour of the day to another (past 24 for the next day).</summary>
    private static ApproverDay Working(LocalDate date, DateTimeZone zone, params (int From, int To)[] stretches) =>
        new(date, ApproverDayKind.Working, zone.Id, [.. stretches.Select(stretch => new Interval(At(date, zone, stretch.From), At(date, zone, stretch.To)))]);

    private static Instant At(LocalDate date, DateTimeZone zone, int hour) => zone.AtLeniently(date.AtMidnight().PlusHours(hour)).ToInstant();

    private static WaitingCalendar Reader(IApproverCalendar calendar, Fallbacks fallbacks, Capture? log = null, params StatutoryHoliday[] holidays) =>
        new(calendar, fallbacks, new Legal(holidays), new TenantCalendar(new Tenant(), new Zones(), NullLogger<TenantCalendar>.Instance), log ?? new Capture());

    private sealed class Calendar(Func<LocalDate, ApproverDay> dayOf, bool unknown = false, Func<IReadOnlyList<ApproverDay>, IReadOnlyList<ApproverDay>>? tamper = null)
        : IApproverCalendar
    {
        public List<(EmployeeId Approver, LocalDate First, LocalDate Last)> Reads { get; } = [];

        public ValueTask<ApproverCalendarResult> GetDaysAsync(EmployeeId approver, LocalDate first, LocalDate last, CancellationToken cancellationToken)
        {
            Reads.Add((approver, first, last));
            if (unknown)
            {
                return ValueTask.FromResult(ApproverCalendarResult.Unknown);
            }

            List<ApproverDay> days = [];
            for (var date = first; date <= last; date = date.PlusDays(1))
            {
                days.Add(dayOf(date));
            }

            return ValueTask.FromResult(ApproverCalendarResult.Known(tamper?.Invoke(days) ?? days));
        }
    }

    private sealed class Fallbacks(FallbackBusinessHours? ofApprover, FallbackBusinessHours ofTenant) : IFallbackBusinessHours
    {
        public List<(EmployeeId Approver, LocalDate Day)> ForApprover { get; } = [];

        public List<LocalDate> OfTenant { get; } = [];

        public ValueTask<FallbackBusinessHours?> GetForApproverAsync(EmployeeId approver, LocalDate day, CancellationToken cancellationToken)
        {
            ForApprover.Add((approver, day));
            return ValueTask.FromResult(ofApprover);
        }

        public ValueTask<FallbackBusinessHours> GetOfTenantAsync(LocalDate day, CancellationToken cancellationToken)
        {
            OfTenant.Add(day);
            return ValueTask.FromResult(ofTenant);
        }
    }

    private sealed class Legal(IReadOnlyList<StatutoryHoliday> holidays) : ILegalParameters
    {
        public Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StatutoryHoliday>>([.. holidays.Where(holiday => holiday.Date.Year == year)]);

        public Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Tenant : ITenantContext
    {
        public TenantId? TenantId { get; } = Jornada.SharedKernel.TenantId.From(Guid.CreateVersion7());
    }

    private sealed class Zones : ITenantTimeZones
    {
        public Task<string?> FindDefaultTimeZoneAsync(TenantId tenant, CancellationToken cancellationToken) => Task.FromResult<string?>("America/Mexico_City");

        public Task<Instant?> FindCreatedAtAsync(TenantId tenant, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed record LogEntry(int Id, LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Values);

    private sealed class Capture : ILogger<WaitingCalendar>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? pairs.ToDictionary(static pair => pair.Key, static pair => pair.Value) : [];
            Entries.Add(new(eventId.Id, logLevel, formatter(state, exception), values));
        }
    }
}
