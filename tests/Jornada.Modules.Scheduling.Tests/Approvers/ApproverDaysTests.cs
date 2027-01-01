using Jornada.Modules.Scheduling.Approvers;
using Jornada.Modules.Scheduling.Contracts.Approvers;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using NodaTime;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests.Approvers;

/// <summary>
/// What the business clock of RN-203 counts of a day of an approver (<see cref="ApproverDays"/>; BLK-F2-004 part 4j-1, ADR-020 §2): the hours of their
/// schedule without the breaks that do not count, in their zone; nothing on a holiday that applies to them (RN-048) nor on a day off; a day without
/// schedule (RN-044) and a day they are not placed are said as such, for the fallback of S-18 that the caller applies.
/// </summary>
public sealed class ApproverDaysTests
{
    private const string Meal = """{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}""";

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
    public void A_range_gives_one_day_per_date_in_order_and_the_days_the_approver_is_not_placed_have_no_zone_nor_hours()
    {
        var scheduled = Day("09:00", "18:00", Meal).Resolve(Monday.PlusDays(2), Tijuana);
        EffectiveDay[] placed = [Effective(Monday.PlusDays(2), DayKind.Workday, Fixed, scheduled), Effective(Monday, DayKind.Workday, null, null)];

        var days = ApproverDays.Project(Monday, Monday.PlusDays(3), placed);

        days.Select(static day => (day.Date, day.Kind, day.TimeZone)).ShouldBe([
            (Monday, ApproverDayKind.Unscheduled, "America/Tijuana"),
            (Monday.PlusDays(1), ApproverDayKind.NotPlaced, null),
            (Monday.PlusDays(2), ApproverDayKind.Working, "America/Tijuana"),
            (Monday.PlusDays(3), ApproverDayKind.NotPlaced, null),
        ]);
        days.Where(static day => day.Kind == ApproverDayKind.NotPlaced).ShouldAllBe(static day => day.Hours.Count == 0);

        // A worker who is not placed on any day of the range (or no worker of the tenant) is not placed on each one.
        ApproverDays.Project(Monday, Monday.PlusDays(1), []).Select(static day => day.Kind).ShouldBe([ApproverDayKind.NotPlaced, ApproverDayKind.NotPlaced]);
    }

    [Fact]
    public void The_range_goes_forward_and_is_at_most_a_leap_year_as_the_effective_schedule_resolves_at_once()
    {
        ApproverCalendarLimits.MaxDays.ShouldBe(EffectiveSchedules.MaxDays);
        ApproverDays.Project(Monday, Monday, []).ShouldHaveSingleItem();
        ApproverDays.Project(Monday, Monday.PlusDays(ApproverCalendarLimits.MaxDays - 1), []).Count.ShouldBe(ApproverCalendarLimits.MaxDays);

        Should.Throw<ArgumentOutOfRangeException>(() => ApproverDays.CheckRange(Monday, Monday.PlusDays(-1)));
        Should.Throw<ArgumentOutOfRangeException>(() => ApproverDays.CheckRange(Monday, Monday.PlusDays(ApproverCalendarLimits.MaxDays)));
        Should.Throw<ArgumentOutOfRangeException>(() => ApproverDays.Project(Monday, Monday.PlusDays(ApproverCalendarLimits.MaxDays), []));
    }

    private static EffectiveDay Effective(
        LocalDate date, DayKind kind, DaySchedule? schedule, ScheduledDay? scheduled, bool isHoliday = false, bool designated = false, DateTimeZone? zone = null) =>
        new(date, zone ?? Tijuana, schedule, kind, isHoliday, designated, isHoliday ? [new DayHoliday("National", "Statutory", "holiday.benito_juarez", null)] : [], scheduled, null);

    private static ScheduleLimits Limits() => new(
        Monday, Night, MixedThreshold, Duration.FromMinutes(480), Duration.FromMinutes(420), Duration.FromMinutes(450), Duration.FromHours(46), 30, 1);
}
