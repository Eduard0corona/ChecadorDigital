using System.Reflection;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Approvers;
using Jornada.Modules.Scheduling.Contracts.Approvers;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests.Approvers;

/// <summary>
/// What the business clock of RN-203 counts of a day of an approver (<see cref="ApproverDays"/>; BLK-F2-004 part 4j-1, ADR-020 §2): the hours of their
/// schedule without the breaks that do not count, in their zone; nothing on a holiday that applies to them (RN-048) nor on a day off; a day without
/// schedule (RN-044) and a day they are proved not placed are said as such, for the fallback of S-18 that the caller applies; an approver who is no worker
/// of the tenant, or a reading that does not agree, is unknown (recomendación técnica del asistente autorizado por Eduardo, comentario 8270445382 de #606).
/// </summary>
public sealed class ApproverDaysTests
{
    private const string Meal = """{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}""";

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.CreateVersion7());
    private static readonly LocalDate Monday = new(2027, 3, 1);
    private static readonly DateTimeZone Tijuana = Zone("America/Tijuana");
    private static readonly DaySchedule Fixed = new(Guid.CreateVersion7(), ScheduleAssignmentTarget.Employee, Guid.CreateVersion7(), false, Guid.CreateVersion7(), Guid.CreateVersion7(), 1, false, "Fixed");

    [Fact]
    public void RN_203_a_working_day_counts_the_hours_of_its_schedule_without_the_breaks_that_do_not_count_in_the_zone_of_the_approver()
    {
        // 09:00–18:00 with a meal of 14:00–15:00 that does not count, in Tijuana before the change of offset (UTC−8): 17:00Z–22:00Z and 23:00Z–02:00Z.
        var scheduled = Day("09:00", "18:00", Meal).Resolve(Monday, Tijuana);
        var day = ApproverDays.Of(Effective(Monday, DayKind.Workday, Fixed, scheduled));

        (day.Date, day.Kind, day.TimeZone).ShouldBe((Monday, ApproverDayKind.Working, "America/Tijuana"));
        day.Hours.ShouldBe([
            new Interval(Instant.FromUtc(2027, 3, 1, 17, 0), Instant.FromUtc(2027, 3, 1, 22, 0)),
            new Interval(Instant.FromUtc(2027, 3, 1, 23, 0), Instant.FromUtc(2027, 3, 2, 2, 0)),
        ]);
        day.Hours.ShouldBe(scheduled.Effective, "the effective hours (RN-026), so a break is never deducted twice (PA-F2-004-45)");
        day.Hours.ShouldNotBe(scheduled.Segments, "never the segments with the meal inside");
    }

    [Fact]
    public void RN_048_a_holiday_that_applies_to_the_approver_counts_no_hours_whatever_the_schedule_says()
    {
        var scheduled = Day("09:00", "18:00", Meal).Resolve(Monday, Tijuana);
        EffectiveDay[] holidays =
        [
            // A holiday of the schedule: nothing scheduled.
            Effective(Monday, DayKind.Holiday, Fixed, null, isHoliday: true),

            // SUPUESTO 256: a change of shift that designates the approver to work the holiday (art. 75) still counts nothing for RN-203.
            Effective(Monday, DayKind.Holiday, Fixed, scheduled, isHoliday: true, designated: true) with
            {
                Override = new DayOverride(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), 1, "Fixed", IsHolidayWorkDesignation: true),
            },

            // On the weekly rest, which stays a rest day with IsHoliday (RN-041), and on a day without schedule.
            Effective(Monday, DayKind.RestDay, Fixed, null, isHoliday: true),
            Effective(Monday, DayKind.Workday, null, null, isHoliday: true),
        ];

        foreach (var holiday in holidays)
        {
            var day = ApproverDays.Of(holiday);
            (day.Kind, day.TimeZone, day.Hours.Count).ShouldBe((ApproverDayKind.Holiday, "America/Tijuana", 0), holiday.ToString());
        }

        // Control of the same shape: the same days without the holiday.
        ApproverDays.Of(Effective(Monday, DayKind.Workday, Fixed, scheduled)).Kind.ShouldBe(ApproverDayKind.Working);
        ApproverDays.Of(Effective(Monday, DayKind.Workday, null, null)).Kind.ShouldBe(ApproverDayKind.Unscheduled);
    }

    [Fact]
    public void RN_044_a_day_without_schedule_is_unscheduled_with_the_zone_of_the_approver_and_no_hours_of_their_own()
    {
        var unscheduledTemplate = Fixed with { Unscheduled = true, TemplateKind = "Unscheduled" };
        foreach (var schedule in new DaySchedule?[] { null, unscheduledTemplate })
        {
            var day = ApproverDays.Of(Effective(Monday, DayKind.Workday, schedule, null));
            (day.Kind, day.TimeZone, day.Hours.Count).ShouldBe((ApproverDayKind.Unscheduled, "America/Tijuana", 0));
        }

        // A change of shift on a day without an assignment governs the day (RN-040 step 1): its hours count.
        var shift = Day("10:00", "14:00").Resolve(Monday, Tijuana);
        var changed = Effective(Monday, DayKind.Workday, null, shift) with
        {
            Override = new DayOverride(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), 1, "Fixed", IsHolidayWorkDesignation: false),
        };
        var working = ApproverDays.Of(changed);
        (working.Kind, working.Hours.Single()).ShouldBe((ApproverDayKind.Working, new Interval(Instant.FromUtc(2027, 3, 1, 18, 0), Instant.FromUtc(2027, 3, 1, 22, 0))));
    }

    [Fact]
    public void RN_041_a_free_day_or_the_weekly_rest_counts_no_hours_and_a_shift_on_the_weekly_rest_counts_its_own()
    {
        var saturday = Monday.PlusDays(5);
        var rotationRest = Fixed with { WorkScheduleId = null, VersionId = null, VersionNumber = null, TemplateKind = null, ShiftRotationId = Guid.CreateVersion7() };
        foreach (var free in new[]
                 {
                     Effective(saturday, DayKind.NonWorkingDay, Fixed, null),
                     Effective(saturday.PlusDays(1), DayKind.RestDay, Fixed, null),
                     Effective(saturday, DayKind.RestDay, rotationRest, null),
                 })
        {
            var day = ApproverDays.Of(free);
            (day.Kind, day.TimeZone, day.Hours.Count).ShouldBe((ApproverDayKind.Off, "America/Tijuana", 0), free.ToString());
        }

        // A change of shift on the weekly rest leaves it a rest day with its shift scheduled (SUPUESTO of BLK-F2-003 part 3f): the approver works it.
        var shift = Day("09:00", "13:00").Resolve(saturday, Tijuana);
        var rest = ApproverDays.Of(Effective(saturday, DayKind.RestDay, Fixed, shift));
        (rest.Kind, rest.Hours.Count).ShouldBe((ApproverDayKind.Working, 1));
        rest.Hours.ShouldBe(shift.Effective);
    }

    [Fact]
    public void RN_043_a_day_of_a_flexible_schedule_counts_the_span_it_classifies()
    {
        // SUPUESTO 257: the target from the start of the band (07:00 + 8 h), in Mexico City (UTC−6).
        var mexicoCity = Zone("America/Mexico_City");
        var flexible = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}""").Resolve(Monday, mexicoCity, Limits());
        var day = ApproverDays.Of(Effective(Monday, DayKind.Workday, Fixed with { TemplateKind = "Flexible" }, null, zone: mexicoCity) with { Flexible = flexible });

        (day.Kind, day.TimeZone).ShouldBe((ApproverDayKind.Working, "America/Mexico_City"));
        day.Hours.ShouldBe(flexible.Classified);
        day.Hours.ShouldBe([new Interval(Instant.FromUtc(2027, 3, 1, 13, 0), Instant.FromUtc(2027, 3, 1, 21, 0))]);
    }

    [Fact]
    public void A_range_gives_one_day_per_date_in_order_and_only_a_day_proved_before_the_hire_after_the_termination_or_in_a_gap_is_not_placed()
    {
        // Ana: hired on Monday 1-mar and terminated on Wednesday 3-mar; adscribed to Tijuana on Monday and again from Wednesday, with a real gap on Tuesday.
        var placements = Placements(
            [new EmploymentPeriod(Guid.CreateVersion7(), Guid.CreateVersion7(), Monday, Monday.PlusDays(2))],
            [Adscription("America/Tijuana", Monday, Monday.PlusDays(1)), Adscription("America/Tijuana", Monday.PlusDays(2), null)]);
        var scheduled = Day("09:00", "18:00", Meal).Resolve(Monday.PlusDays(2), Tijuana);
        EffectiveDay[] placed = [Effective(Monday.PlusDays(2), DayKind.Workday, Fixed, scheduled), Effective(Monday, DayKind.Workday, null, null)];

        var result = ApproverDays.Project(Ana, Monday.PlusDays(-1), Monday.PlusDays(3), placements, placed);

        result.Status.ShouldBe(ApproverCalendarStatus.Known);
        result.Days.Select(static day => (day.Date, day.Kind, day.TimeZone)).ShouldBe([
            (Monday.PlusDays(-1), ApproverDayKind.NotPlaced, null),
            (Monday, ApproverDayKind.Unscheduled, "America/Tijuana"),
            (Monday.PlusDays(1), ApproverDayKind.NotPlaced, null),
            (Monday.PlusDays(2), ApproverDayKind.Working, "America/Tijuana"),
            (Monday.PlusDays(3), ApproverDayKind.NotPlaced, null),
        ]);
        result.Days.Where(static day => day.Kind == ApproverDayKind.NotPlaced).ShouldAllBe(static day => day.Hours.Count == 0);

        // A worker of the tenant with no labour relation in the range is known, and not placed on each day.
        var hiredLater = Placements([new EmploymentPeriod(Guid.CreateVersion7(), Guid.CreateVersion7(), Monday.PlusDays(10), null)], [Adscription("America/Tijuana", Monday, null)]);
        var before = ApproverDays.Project(Ana, Monday, Monday.PlusDays(1), hiredLater, []);
        before.Status.ShouldBe(ApproverCalendarStatus.Known);
        before.Days.Select(static day => day.Kind).ShouldBe([ApproverDayKind.NotPlaced, ApproverDayKind.NotPlaced]);
    }

    [Fact]
    public void An_approver_who_is_no_worker_of_the_tenant_is_unknown_with_no_days_and_an_id_of_nobody_is_answered_as_one_of_another_tenant()
    {
        // Organization answers null for an id of nobody and for one of another tenant alike (row-level security): both unknown, the same answer.
        var nobody = ApproverDays.Project(Ana, Monday, Monday.PlusDays(1), null, []);
        nobody.ShouldBeSameAs(ApproverCalendarResult.Unknown);
        (nobody.Status, nobody.Days.Count).ShouldBe((ApproverCalendarStatus.Unknown, 0));

        // Placements of another worker than the one asked for prove nothing of this one.
        ApproverDays.Project(EmployeeId.From(Guid.CreateVersion7()), Monday, Monday, Placements([], []), []).ShouldBeSameAs(ApproverCalendarResult.Unknown);

        // Control of the same shape: the worker asked for, with nothing in force, is known and not placed.
        ApproverDays.Project(Ana, Monday, Monday, Placements([], []), []).Days.ShouldHaveSingleItem().Kind.ShouldBe(ApproverDayKind.NotPlaced);

        // A proved calendar always has its days.
        Should.Throw<ArgumentException>(() => ApproverCalendarResult.Known([]));
    }

    [Fact]
    public void A_reading_that_does_not_agree_is_unknown_and_never_not_placed_nor_fallback()
    {
        var employment = new EmploymentPeriod(Guid.CreateVersion7(), Guid.CreateVersion7(), Monday.PlusDays(-30), null);
        var tijuana = Adscription("America/Tijuana", Monday.PlusDays(-30), null);
        var coherent = Placements([employment], [tijuana]);
        var monday = Effective(Monday, DayKind.Workday, null, null);

        // Control: the coherent reading is known.
        ApproverDays.Project(Ana, Monday, Monday, coherent, [monday]).Status.ShouldBe(ApproverCalendarStatus.Known);

        (EmployeePlacements Placements, EffectiveDay[] Days, string Why)[] incoherent =
        [
            (Placements([employment], [tijuana, Adscription("America/Mexico_City", Monday, null)]), [monday], "two adscriptions in force on one day"),
            (Placements([employment, employment with { EmploymentId = Guid.CreateVersion7() }], [tijuana]), [monday], "two labour relations in force on one day"),
            (Placements([employment], [Adscription("Mexico/Nowhere", Monday.PlusDays(-30), null)]), [monday], "an adscription with a zone that is not of tzdb"),
            (coherent, [], "a placed day without its effective day (a join without its row)"),
            (coherent, [monday, monday], "the same day twice"),
            (coherent, [monday, Effective(Monday.PlusDays(1), DayKind.Workday, null, null)], "a day out of the range"),
            (coherent, [Effective(Monday, DayKind.Workday, null, null, zone: Zone("America/Mexico_City"))], "a day in another zone than its adscription"),
            (Placements([employment with { TerminationDate = Monday.PlusDays(-1) }], [tijuana]), [monday], "an effective day on a day the approver is not placed"),
        ];
        foreach (var (placements, days, why) in incoherent)
        {
            ApproverDays.Project(Ana, Monday, Monday, placements, days).ShouldBeSameAs(ApproverCalendarResult.Unknown, why);
        }

        ApproverDays.Coherent(Ana, Monday, Monday, incoherent[0].Placements).ShouldBeFalse("checked before the schedule is read");
        ApproverDays.Coherent(Ana, Monday, Monday, coherent).ShouldBeTrue();
    }

    [Fact]
    public void A_change_of_work_site_changes_the_zone_of_the_days_from_its_date()
    {
        // Ana moves from Tijuana (UTC−8) to Mexico City (UTC−6) on Wednesday 3-mar: each day in the zone of the adscription of its date (SUPUESTO 255).
        var mexicoCity = Zone("America/Mexico_City");
        var placements = Placements(
            [new EmploymentPeriod(Guid.CreateVersion7(), Guid.CreateVersion7(), Monday.PlusDays(-30), null)],
            [Adscription("America/Tijuana", Monday.PlusDays(-30), Monday.PlusDays(2)), Adscription("America/Mexico_City", Monday.PlusDays(2), null)]);
        EffectiveDay[] days =
        [
            Effective(Monday.PlusDays(1), DayKind.Workday, Fixed, Day("09:00", "18:00").Resolve(Monday.PlusDays(1), Tijuana)),
            Effective(Monday.PlusDays(2), DayKind.Workday, Fixed, Day("09:00", "18:00").Resolve(Monday.PlusDays(2), mexicoCity), zone: mexicoCity),
        ];

        var result = ApproverDays.Project(Ana, Monday.PlusDays(1), Monday.PlusDays(2), placements, days);

        result.Days.Select(static day => (day.TimeZone, day.Hours.Single().Start)).ShouldBe([
            ("America/Tijuana", Instant.FromUtc(2027, 3, 2, 17, 0)),
            ("America/Mexico_City", Instant.FromUtc(2027, 3, 3, 15, 0)),
        ]);

        // Control of the same shape: the day after the move read in the old zone does not agree with its adscription.
        ApproverDays.Project(Ana, Monday.PlusDays(1), Monday.PlusDays(2), placements, [days[0], Effective(Monday.PlusDays(2), DayKind.Workday, null, null)])
            .ShouldBeSameAs(ApproverCalendarResult.Unknown);
    }

    [Fact]
    public async Task A_failure_of_the_reading_is_thrown_and_an_unknown_approver_is_answered_before_the_schedule_is_read()
    {
        var failure = new InvalidOperationException("the database did not answer");
        var throwing = new ApproverCalendar(Organization.Answering(() => ValueTask.FromException<EmployeePlacements?>(failure)), null!);
        (await Should.ThrowAsync<InvalidOperationException>(async () => await throwing.GetDaysAsync(Ana, Monday, Monday, CancellationToken.None))).ShouldBeSameAs(failure);

        // The schedule (null here) is never read for an approver who is no worker of the tenant, nor for placements that do not agree.
        var nobody = new ApproverCalendar(Organization.Answering(() => ValueTask.FromResult<EmployeePlacements?>(null)), null!);
        (await nobody.GetDaysAsync(Ana, Monday, Monday, CancellationToken.None)).ShouldBeSameAs(ApproverCalendarResult.Unknown);
        var overlapping = Placements(
            [new EmploymentPeriod(Guid.CreateVersion7(), Guid.CreateVersion7(), Monday, null)], [Adscription("America/Tijuana", Monday, null), Adscription("America/Tijuana", Monday, null)]);
        var incoherent = new ApproverCalendar(Organization.Answering(() => ValueTask.FromResult<EmployeePlacements?>(overlapping)), null!);
        (await incoherent.GetDaysAsync(Ana, Monday, Monday, CancellationToken.None)).ShouldBeSameAs(ApproverCalendarResult.Unknown);
    }

    [Fact]
    public void The_range_goes_forward_and_is_at_most_a_leap_year_as_the_effective_schedule_resolves_at_once()
    {
        var unplaced = Placements([], []);
        ApproverCalendarLimits.MaxDays.ShouldBe(EffectiveSchedules.MaxDays);
        ApproverDays.Project(Ana, Monday, Monday, unplaced, []).Days.ShouldHaveSingleItem();
        ApproverDays.Project(Ana, Monday, Monday.PlusDays(ApproverCalendarLimits.MaxDays - 1), unplaced, []).Days.Count.ShouldBe(ApproverCalendarLimits.MaxDays);

        Should.Throw<ArgumentOutOfRangeException>(() => ApproverDays.CheckRange(Monday, Monday.PlusDays(-1)));
        Should.Throw<ArgumentOutOfRangeException>(() => ApproverDays.CheckRange(Monday, Monday.PlusDays(ApproverCalendarLimits.MaxDays)));
        Should.Throw<ArgumentOutOfRangeException>(() => ApproverDays.Project(Ana, Monday, Monday.PlusDays(ApproverCalendarLimits.MaxDays), unplaced, []));
    }

    private static EmployeePlacements Placements(IReadOnlyList<EmploymentPeriod> employments, IReadOnlyList<AdscriptionPeriod> adscriptions) =>
        new(Ana, employments, adscriptions, [], [], []);

    private static AdscriptionPeriod Adscription(string zone, LocalDate from, LocalDate? to) => new(Guid.CreateVersion7(), zone, from, to);

    private static EffectiveDay Effective(
        LocalDate date, DayKind kind, DaySchedule? schedule, ScheduledDay? scheduled, bool isHoliday = false, bool designated = false, DateTimeZone? zone = null) =>
        new(date, zone ?? Tijuana, schedule, kind, isHoliday, designated, isHoliday ? [new DayHoliday("National", "Statutory", "holiday.benito_juarez", null)] : [], scheduled, null);

    private static ScheduleLimits Limits() => new(
        Monday, Night, MixedThreshold, Duration.FromMinutes(480), Duration.FromMinutes(420), Duration.FromMinutes(450), Duration.FromHours(46), 30, 1);

    /// <summary>A stand-in for Organization that answers the placements with <c>answer</c> and fails on any other query.</summary>
    public class Organization : DispatchProxy
    {
        private Func<ValueTask<EmployeePlacements?>> answer = static () => throw new InvalidOperationException("No answer.");

        internal static IOrganizationQueries Answering(Func<ValueTask<EmployeePlacements?>> answer)
        {
            var proxy = Create<IOrganizationQueries, Organization>();
            ((Organization)(object)proxy).answer = answer;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IOrganizationQueries.GetEmployeePlacementsAsync))
            {
                throw new InvalidOperationException("The calendar of an approver reads only the placements of Organization.");
            }

            return new ValueTask<EmployeePlacements?>(answer().AsTask());
        }
    }
}
