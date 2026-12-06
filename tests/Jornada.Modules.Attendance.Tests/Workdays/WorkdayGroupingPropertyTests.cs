using System.Text;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// Properties of the grouping in workdays over random calendars (days with zones that change, a jump of spring in Ciudad Juárez, shifts of day, of
/// night and split) and random punches. Fixed seeds, so a failure is reproducible.
/// </summary>
public sealed class WorkdayGroupingPropertyTests
{
    private const int Cases = 2_000;
    private static readonly LocalDate First = new(2027, 3, 10);
    private static readonly DateTimeZone[] Zones =
    [
        DateTimeZoneProviders.Tzdb["America/Ciudad_Juarez"],
        DateTimeZoneProviders.Tzdb["America/Mexico_City"],
        DateTimeZoneProviders.Tzdb["America/Tijuana"],
    ];

    [Fact]
    public void INV_02_the_workdays_do_not_depend_on_the_order_of_arrival()
    {
        var random = new Random(20_270_131);
        for (var i = 0; i < Cases; i++)
        {
            var (calendar, punches) = Draw(random);
            var expected = Describe(WorkdayGrouping.Group(punches, calendar, Rules));
            for (var shuffle = 0; shuffle < 4; shuffle++)
            {
                Describe(WorkdayGrouping.Group(Shuffled(punches, random), calendar, Rules)).ShouldBe(expected, $"case {i}");
            }
        }
    }

    [Fact]
    public void P_4_every_punch_that_counts_is_in_exactly_one_workday_and_the_workdays_follow_the_order_of_RN_021()
    {
        var random = new Random(20_270_132);
        for (var i = 0; i < Cases; i++)
        {
            var (calendar, punches) = Draw(random);

            var groups = WorkdayGrouping.Group(punches, calendar, Rules);

            groups.SelectMany(group => group.Punches).ShouldBe(PunchPairing.InForce(punches), $"case {i}");
            groups.ShouldAllBe(group => group.Punches.Count > 0, $"case {i}");
        }
    }

    [Fact]
    public void INV_01_the_punches_paired_in_a_workday_stay_within_its_entry_plus_the_maximum_so_its_gross_time_never_passes_it()
    {
        var random = new Random(20_270_133);
        for (var i = 0; i < Cases; i++)
        {
            var (calendar, punches) = Draw(random);

            foreach (var group in WorkdayGrouping.Group(punches, calendar, Rules))
            {
                var paired = group.Pairing.Punches;
                var start = paired.FirstOrDefault(static punch => punch.Type == PunchTypeCode.ClockIn)?.At ?? paired[0].At;
                paired.ShouldAllBe(punch => punch.At >= paired[0].At && punch.At <= start + Rules.OpenWorkdayMax, $"case {i}");
                group.Pairing.Gross.ShouldBeLessThanOrEqualTo(Rules.OpenWorkdayMax, $"case {i}");
                group.Late.ShouldAllBe(punch => punch.At > start + Rules.OpenWorkdayMax, $"case {i}");
                // A late punch of a closed workday is only the near duplicate of the punch before it (RN-023); the late exit needs it open (RN-005).
                var all = group.Punches;
                for (var k = paired.Count; k < all.Count; k++)
                {
                    var nearDuplicate = all[k].Type == all[k - 1].Type && all[k].At - all[k - 1].At <= Rules.DuplicateWindow;
                    (group.OpenUntil is not null || nearDuplicate).ShouldBeTrue($"case {i}");
                }
            }
        }
    }

    [Fact]
    public void RN_004_and_RN_005_dates_ordinals_shifts_zones_and_open_workdays_are_consistent()
    {
        var random = new Random(20_270_134);
        for (var i = 0; i < Cases; i++)
        {
            var (calendar, punches) = Draw(random);

            var groups = WorkdayGrouping.Group(punches, calendar, Rules);

            var ordinals = new Dictionary<LocalDate, int>();
            var shifts = new HashSet<LocalDate>();
            foreach (var group in groups)
            {
                var ordinal = ordinals[group.WorkdayDate] = ordinals.GetValueOrDefault(group.WorkdayDate) + 1;
                group.Ordinal.ShouldBe(ordinal, $"case {i}");
                group.DoubleShift.ShouldBe(ordinal > 1, $"case {i}");

                // RN-004 looks at d − 1, d and d + 1 of the first punch; the zone is that of d (RN-002, RN-003).
                var d = calendar.DayOf(group.Punches[0].At);
                group.WorkdayDate.ShouldBeInRange(calendar.At(d - 1).Date, calendar.At(d + 1).Date, $"case {i}");
                group.ReferenceZone.ShouldBe(calendar.At(d).Zone, $"case {i}");

                if (group.Scheduled is not null)
                {
                    shifts.Add(group.WorkdayDate).ShouldBeTrue($"case {i}: one workday takes the shift of a date");
                    group.Scheduled.ShouldBeSameAs(calendar.Days.Single(day => day.Date == group.WorkdayDate).Scheduled, $"case {i}");
                }

                var segments = group.Pairing.Segments;
                (group.OpenUntil is not null).ShouldBe(segments.Count > 0 && !segments[^1].IsClosed, $"case {i}");
            }
        }
    }

    private static (WorkdayCalendar Calendar, List<WorkdayPunch> Punches) Draw(Random random)
    {
        var days = new List<CalendarDay>();
        for (var i = 0; i < 9; i++)
        {
            var date = First.PlusDays(i);
            var zone = random.Next(4) == 0 ? Zones[random.Next(Zones.Length)] : Zones[0];
            days.Add(new CalendarDay(date, zone, DrawShift(random, date, zone)));
        }

        var calendar = WorkdayCalendar.Of(days);

        // Only within the third to the seventh day, so every punch has the day before and the day after even when the zones change.
        var low = calendar.At(2).LocalDay.Start;
        var steps = (int)((calendar.At(6).LocalDay.End - low).TotalMinutes / 15) - 1;
        var high = low + Duration.FromMinutes(15 * steps);
        Instant Clamp(Instant at) => at > high ? high : at;

        var punches = new List<WorkdayPunch>();
        for (var session = random.Next(7); session > 0; session--)
        {
            var start = low + Duration.FromMinutes(15 * random.Next(steps));
            var end = Clamp(start + Duration.FromMinutes(15 * random.Next(1, 64)));
            Add(PunchTypeCode.ClockIn, start);
            if (random.Next(3) == 0 && end - start > Duration.FromHours(1))
            {
                var breakStart = start + Duration.FromMinutes(15 * random.Next(1, (int)((end - start).TotalMinutes / 15)));
                Add(PunchTypeCode.BreakStart, breakStart);
                Add(PunchTypeCode.BreakEnd, Clamp(breakStart + Duration.FromMinutes(15 * random.Next(0, 5))));
            }

            Add(PunchTypeCode.ClockOut, end);
            if (random.Next(20) == 0)
            {
                Add(PunchTypeCode.ClockOut, end + Duration.FromSeconds(random.Next(0, 90)), drop: false);
            }
        }

        for (var noise = random.Next(3); noise > 0; noise--)
        {
            Add((PunchTypeCode)random.Next(4), low + Duration.FromMinutes(15 * random.Next(steps)));
        }

        return (calendar, punches);

        void Add(PunchTypeCode type, Instant at, bool drop = true)
        {
            if (drop && random.Next(8) == 0)
            {
                return;
            }

            var status = random.Next(10) switch
            {
                0 => PunchStatusCode.Invalidated,
                1 => PunchStatusCode.UnderReview,
                _ => PunchStatusCode.Valid,
            };
            var receivedAt = at + Duration.FromMinutes(random.Next(3) == 0 ? random.Next(0, 600) : 0);
            punches.Add(new WorkdayPunch(
                Punches.NewId(), type, at, receivedAt, status, BreakType: type == PunchTypeCode.BreakStart ? BreakKind.Meal : null));
        }
    }

    private static ScheduledHours? DrawShift(Random random, LocalDate date, DateTimeZone zone)
    {
        LocalDateTime Local(int minutes) => date.AtMidnight().PlusMinutes(minutes);
        Interval Segment(int from, int to) => new(ReferenceTime.InZone(Local(from), zone).ToInstant(), ReferenceTime.InZone(Local(to), zone).ToInstant());

        Interval[] segments;
        switch (random.Next(10))
        {
            case < 3:
                return null;
            case < 8:
                var start = 30 * random.Next(48);
                segments = [Segment(start, start + (60 * random.Next(4, 11)))];
                break;
            default:
                var first = 30 * random.Next(28);
                var firstEnd = first + (60 * random.Next(3, 6));
                var second = firstEnd + (60 * random.Next(2, 8));
                segments = [Segment(first, firstEnd), Segment(second, second + (60 * random.Next(3, 6)))];
                break;
        }

        var scheduled = segments.Aggregate(Duration.Zero, static (total, segment) => total + segment.Duration);
        return new ScheduledHours(segments, [], segments, scheduled, Continuous: false);
    }

    private static List<WorkdayPunch> Shuffled(List<WorkdayPunch> punches, Random random)
    {
        var copy = punches.ToList();
        for (var i = copy.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }

        return copy;
    }

    private static string Describe(IReadOnlyList<WorkdayGroup> groups)
    {
        var text = new StringBuilder();
        foreach (var group in groups)
        {
            text.Append(group.WorkdayDate).Append('#').Append(group.Ordinal).Append('@').Append(group.ReferenceZone.Id)
                .Append('|').Append(group.Scheduled?.ExpectedStart.ToString() ?? "-")
                .Append('|').AppendJoin(',', group.Pairing.Punches.Select(static punch => punch.PunchId))
                .Append("|late:").AppendJoin(',', group.Late.Select(static punch => punch.PunchId))
                .Append("|anomalies:").AppendJoin(',', group.Anomalies)
                .Append("|open:").Append(group.OpenUntil?.ToString() ?? "-")
                .Append("|gross:").Append(group.Pairing.Gross)
                .AppendLine();
        }

        return text.ToString();
    }
}
