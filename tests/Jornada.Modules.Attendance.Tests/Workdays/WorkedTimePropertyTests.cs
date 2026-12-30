using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// Properties of the hours worked and of the sets of instants they use, with a fixed seed: the sets against an oracle minute by minute, the
/// invariants INV-01, INV-02 and INV-06 of 11 §1.5 over days drawn at random with breaks taken and planned, and the breaks without their type of RN-026
/// ("Pausa sin clasificar").
/// </summary>
public sealed class WorkedTimePropertyTests
{
    private const int Cases = 2_000;
    private const int GridMinutes = 24 * 60;
    private static readonly Instant Base = At("2027-01-11T00:00");
    private static readonly PunchTypeCode[] Types = [PunchTypeCode.ClockIn, PunchTypeCode.ClockOut, PunchTypeCode.BreakStart, PunchTypeCode.BreakEnd];

    [Fact]
    public void The_operations_on_sets_of_instants_give_what_counting_minute_by_minute_gives()
    {
        var random = new Random(20_270_121);
        for (var i = 0; i < Cases; i++)
        {
            var (a, aMinutes) = DrawSet(random);
            var (b, bMinutes) = DrawSet(random);

            Minutes(a.Union(b)).ShouldBe(Zip(aMinutes, bMinutes, static (x, y) => x || y), $"case {i}");
            Minutes(a.Intersect(b)).ShouldBe(Zip(aMinutes, bMinutes, static (x, y) => x && y), $"case {i}");
            Minutes(a.Except(b)).ShouldBe(Zip(aMinutes, bMinutes, static (x, y) => x && !y), $"case {i}");
            a.Total.ShouldBe(Duration.FromMinutes(aMinutes.Count(static minute => minute)), $"case {i}");

            var amount = random.Next(0, 600);
            var taken = Minutes(a.TakeFromStart(Duration.FromMinutes(amount)));
            var expected = new bool[GridMinutes];
            for (int minute = 0, left = amount; minute < GridMinutes && left > 0; minute++)
            {
                if (aMinutes[minute])
                {
                    expected[minute] = true;
                    left--;
                }
            }

            taken.ShouldBe(expected, $"case {i}");

            // The set is kept in order, without overlaps, without empty intervals and with touching ones merged.
            foreach (var set in new[] { a, a.Union(b), a.Intersect(b), a.Except(b) })
            {
                for (var k = 0; k < set.Intervals.Count; k++)
                {
                    set.Intervals[k].Start.ShouldBeLessThan(set.Intervals[k].End, $"case {i}");
                    if (k > 0)
                    {
                        set.Intervals[k - 1].End.ShouldBeLessThan(set.Intervals[k].Start, $"case {i}");
                    }
                }
            }
        }
    }

    [Fact]
    [Trait("INV", "INV-01")]
    public void INV_01_the_hours_worked_stay_between_zero_and_the_gross_time_and_add_up_exactly()
    {
        var random = new Random(20_270_122);
        for (var i = 0; i < Cases; i++)
        {
            var (punches, plan, rules) = DrawDay(random);
            var pairing = Pair(punches);
            var time = WorkedTimeCalculator.Compute(pairing, plan, rules);
            var span = pairing.Punches.Count == 0 ? Duration.Zero : pairing.Punches[^1].At - pairing.Punches[0].At;

            time.Effective.ShouldBeGreaterThanOrEqualTo(Duration.Zero, $"case {i}");
            time.Effective.ShouldBeLessThanOrEqualTo(time.Gross, $"case {i}");
            time.Gross.ShouldBe(pairing.Gross, $"case {i}");
            time.Gross.ShouldBeLessThanOrEqualTo(span, $"case {i}");
            (time.Effective + time.NonComputableBreaks + time.EarlyArrivalExcluded).ShouldBe(time.Gross, $"case {i}");
            time.Provisional.ShouldBeLessThanOrEqualTo(time.Effective, $"case {i}");
            time.Disputed.ShouldBeLessThanOrEqualTo(time.Effective, $"case {i}");
            IntervalSet.Of(time.EffectiveIntervals).Total.ShouldBe(time.Effective, $"case {i}");
            time.DeductedBreaks.ShouldAllBe(static deducted => deducted.Duration <= deducted.Break.Expected, $"case {i}");

            // What counts is inside the closed segments.
            var closed = IntervalSet.Of(pairing.Segments.Where(static segment => segment.IsClosed).Select(static segment => new Interval(segment.Start.At, segment.End!.At)));
            var effective = IntervalSet.Of(time.EffectiveIntervals);
            effective.Except(closed).Total.ShouldBe(Duration.Zero, $"case {i}");

            // RN-026 "Pausa sin clasificar": a break without its type is inside the closed segments and in no term of the identity but W_d or the early
            // time, so nothing of it is deducted; provisional is the union of its instants with the segments under review, never their sum.
            var unclassified = IntervalSet.Of(time.Unclassified.Select(static taken => taken.Taken));
            unclassified.Total.ShouldBe(time.UnclassifiedBreaks, $"case {i}");
            unclassified.Except(closed).Total.ShouldBe(Duration.Zero, $"case {i}");
            unclassified.Except(effective).Total.ShouldBeLessThanOrEqualTo(time.EarlyArrivalExcluded, $"case {i}");
            if (rules.EarlyArrivalCounts)
            {
                unclassified.Except(effective).Total.ShouldBe(Duration.Zero, $"case {i}");
            }

            var underReview = IntervalSet.Of(pairing.Segments.Where(static segment => segment.IsClosed && segment.Provisional)
                .Select(static segment => new Interval(segment.Start.At, segment.End!.At)));
            time.Provisional.ShouldBe(effective.Intersect(underReview.Union(unclassified)).Total, $"case {i}");
        }
    }

    [Fact]
    [Trait("INV", "INV-02")]
    public void INV_02_the_hours_worked_do_not_depend_on_the_order_of_arrival()
    {
        var random = new Random(20_270_123);
        for (var i = 0; i < Cases; i++)
        {
            var (punches, plan, rules) = DrawDay(random);
            var expected = WorkedTimeCalculator.Compute(Pair(punches), plan, rules);
            var shuffled = (WorkdayPunch[])punches.Clone();
            random.Shuffle(shuffled);

            var again = WorkedTimeCalculator.Compute(Pair(shuffled), plan, rules);

            again.Effective.ShouldBe(expected.Effective, $"case {i}");
            again.NonComputableBreaks.ShouldBe(expected.NonComputableBreaks, $"case {i}");
            again.EffectiveIntervals.ShouldBe(expected.EffectiveIntervals, $"case {i}");
            again.Alerts.Count.ShouldBe(expected.Alerts.Count, $"case {i}");
            again.Provisional.ShouldBe(expected.Provisional, $"case {i}");
            again.Unclassified.ShouldBe(expected.Unclassified, $"case {i}");
            again.PendingBreaks.Select(static pending => (pending.Ordinal, string.Join(',', pending.ReservedBy)))
                .ShouldBe(expected.PendingBreaks.Select(static pending => (pending.Ordinal, string.Join(',', pending.ReservedBy))), $"case {i}");
        }
    }

    [Fact]
    [Trait("INV", "INV-06")]
    public void INV_06_the_floors_of_the_parts_never_add_more_than_the_floor_of_the_total_and_the_engine_uses_the_total()
    {
        var random = new Random(20_270_124);
        for (var i = 0; i < Cases; i++)
        {
            var (punches, plan, rules) = DrawDay(random, seconds: true);
            var time = WorkedTimeCalculator.Compute(Pair(punches), plan, rules);

            var parts = time.EffectiveIntervals.Sum(static interval => WorkdayMinutes.Of(interval.Duration));
            parts.ShouldBeLessThanOrEqualTo(time.EffectiveMinutes, $"case {i}");
            time.EffectiveMinutes.ShouldBe((int)(time.Effective.TotalSeconds / 60), $"case {i}");
        }
    }

    [Fact]
    public void RN_026_a_break_without_its_type_only_reserves_the_breaks_of_the_schedule_it_touches_and_they_are_neither_deducted_nor_alerted()
    {
        var random = new Random(20_270_125);
        for (var i = 0; i < Cases; i++)
        {
            var (punches, plan, rules) = DrawDay(random);
            var pairing = Pair(punches);
            var time = WorkedTimeCalculator.Compute(pairing, plan, rules);
            var taken = pairing.Segments.SelectMany(static segment => segment.Breaks).ToArray();
            var untyped = taken.Where(static breakTaken => breakTaken.Start.BreakType is null).ToArray();

            // A break of the schedule is pending exactly when a break without its type touches its window and no break with its type took it: when the day has
            // no break taken of its type, nothing could take it. A pending one keeps its ordinal in the plan and exactly the breaks that touch it, by their
            // instant and then by their id (many to many).
            for (var ordinal = 0; ordinal < plan.Breaks.Count; ordinal++)
            {
                var planned = plan.Breaks[ordinal];
                var touching = untyped.Where(breakTaken => Touches(breakTaken, planned.Window)).ToArray();
                var pending = time.PendingBreaks.SingleOrDefault(candidate => candidate.Ordinal == ordinal);
                if (pending is not null)
                {
                    pending.Break.ShouldBeSameAs(planned, $"case {i}");
                    pending.ReservedBy.ShouldBe(
                        touching.OrderBy(static breakTaken => breakTaken.Start.At).ThenBy(static breakTaken => breakTaken.Start.PunchId).Select(static breakTaken => breakTaken.Start.PunchId),
                        $"case {i}");
                    pending.ReservedBy.ShouldNotBeEmpty($"case {i}");
                }
                else if (touching.Length > 0)
                {
                    taken.ShouldContain(breakTaken => breakTaken.Start.BreakType == planned.Type, $"case {i}");
                }
            }

            // Pending is neither deducted nor alerted; a break without its type never overruns.
            Func<PlannedBreak, bool> reserved = planned => time.PendingBreaks.Any(candidate => ReferenceEquals(candidate.Break, planned));
            time.DeductedBreaks.ShouldAllBe(deducted => !reserved(deducted.Break), $"case {i}");
            time.Alerts.OfType<BreakNotRecorded>().ShouldAllBe(alert => !reserved(alert.Break), $"case {i}");
            time.Alerts.OfType<BreakOverrun>().ShouldAllBe(alert => untyped.All(breakTaken => breakTaken.Start.PunchId != alert.BreakStartPunchId), $"case {i}");
            time.PendingBreaks.Select(static pending => pending.Break.Window.Start).ShouldBeInOrder(SortDirection.Ascending, $"case {i}");
            if (untyped.Length == 0)
            {
                time.PendingBreaks.ShouldBeEmpty($"case {i}");
                time.Unclassified.ShouldBeEmpty($"case {i}");
            }
        }
    }

    private static bool Touches(TakenBreak breakTaken, Interval window)
    {
        var start = breakTaken.Start.At;
        var end = breakTaken.End?.At ?? start;
        return (start < window.End && window.Start < end) || (breakTaken.End is null && window.Contains(start));
    }

    /// <summary>A set of up to 6 intervals of whole minutes inside one day, and its minutes as booleans (the oracle).</summary>
    private static (IntervalSet Set, bool[] Minutes) DrawSet(Random random)
    {
        var minutes = new bool[GridMinutes];
        var intervals = new List<Interval>();
        for (var k = random.Next(0, 7); k > 0; k--)
        {
            var start = random.Next(0, GridMinutes);
            var end = Math.Min(GridMinutes, start + random.Next(0, 240));
            intervals.Add(new Interval(Base + Duration.FromMinutes(start), Base + Duration.FromMinutes(end)));
            for (var minute = start; minute < end; minute++)
            {
                minutes[minute] = true;
            }
        }

        return (IntervalSet.Of(intervals), minutes);
    }

    private static bool[] Minutes(IntervalSet set)
    {
        var minutes = new bool[GridMinutes];
        foreach (var interval in set.Intervals)
        {
            for (var minute = (int)(interval.Start - Base).TotalMinutes; minute < (int)(interval.End - Base).TotalMinutes; minute++)
            {
                minutes[minute] = true;
            }
        }

        return minutes;
    }

    private static bool[] Zip(bool[] first, bool[] second, Func<bool, bool, bool> combine) =>
        [.. first.Zip(second, combine)];

    /// <summary>
    /// A day between 06:00 and 22:00: a well-formed sequence of entries, breaks and exits most of the time (and a random one otherwise), with up to three
    /// breaks planned of random types, windows and rules, and random policies.
    /// </summary>
    private static (WorkdayPunch[] Punches, WorkedTimePlan Plan, WorkedTimeRules Rules) DrawDay(Random random, bool seconds = false)
    {
        var instants = Enumerable.Range(0, random.Next(0, 13))
            .Select(_ => Base + Duration.FromHours(6) + Duration.FromMinutes(random.Next(0, 16 * 60)) + (seconds ? Duration.FromSeconds(random.Next(0, 60)) : Duration.Zero))
            .Order()
            .ToArray();
        var wellFormed = random.Next(4) != 0;
        var punches = new WorkdayPunch[instants.Length];
        var working = false;
        var onBreak = false;
        for (var k = 0; k < instants.Length; k++)
        {
            PunchTypeCode type;
            if (!wellFormed)
            {
                type = Types[random.Next(Types.Length)];
            }
            else if (!working)
            {
                type = PunchTypeCode.ClockIn;
                working = true;
            }
            else if (onBreak)
            {
                type = random.Next(4) == 0 ? PunchTypeCode.ClockOut : PunchTypeCode.BreakEnd;
                onBreak = false;
                working = type != PunchTypeCode.ClockOut;
            }
            else
            {
                type = random.Next(2) == 0 ? PunchTypeCode.BreakStart : PunchTypeCode.ClockOut;
                onBreak = type == PunchTypeCode.BreakStart;
                working = type != PunchTypeCode.ClockOut;
            }

            var status = random.Next(6) == 0 ? PunchStatusCode.UnderReview : PunchStatusCode.Valid;
            BreakKind? breakType = type == PunchTypeCode.BreakStart && random.Next(6) != 0 ? (BreakKind)random.Next(5) : null;
            punches[k] = new WorkdayPunch(NewId(), type, instants[k], instants[k], status, Disputed: random.Next(8) == 0, BreakType: breakType);
        }

        var breaks = Enumerable.Range(0, random.Next(0, 4)).Select(_ =>
        {
            var start = Base + Duration.FromHours(8) + Duration.FromMinutes(15 * random.Next(0, 40));
            var window = Duration.FromMinutes(15 * random.Next(1, 9));
            return new PlannedBreak(
                (BreakKind)random.Next(5),
                new Interval(start, start + window),
                Duration.FromMinutes(random.Next(1, (int)window.TotalMinutes + 1)),
                PunchRequired: random.Next(4) == 0,
                Computable: random.Next(3) == 0);
        }).ToArray();

        Instant? expectedStart = random.Next(3) == 0 ? null : Base + Duration.FromHours(7) + Duration.FromMinutes(30 * random.Next(0, 6));
        Interval[] preauthorized = random.Next(4) == 0 ? [new Interval(Base + Duration.FromHours(6), Base + Duration.FromHours(7) + Duration.FromMinutes(random.Next(0, 90)))] : [];
        var rules = new WorkedTimeRules(Duration.FromMinutes(random.Next(0, 3) * 5), EarlyArrivalCounts: random.Next(2) == 0);
        return (punches, new WorkedTimePlan(breaks, expectedStart, preauthorized), rules);
    }
}
