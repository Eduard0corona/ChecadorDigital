using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// A set of instants as closed-open intervals <c>[Start, End)</c>, kept in order, without overlaps, without empty intervals and with touching ones
/// merged. Every duration of the engine is a difference of UTC instants (RN-003), so the set never looks at a zone.
/// </summary>
internal sealed class IntervalSet
{
    private readonly List<Interval> intervals;

    private IntervalSet(List<Interval> intervals) => this.intervals = intervals;

    /// <summary>The empty set.</summary>
    public static IntervalSet Empty { get; } = new([]);

    /// <summary>The intervals of the set, in order.</summary>
    public IReadOnlyList<Interval> Intervals => intervals;

    /// <summary>The real time the set covers.</summary>
    public Duration Total => intervals.Aggregate(Duration.Zero, static (total, interval) => total + interval.Duration);

    /// <summary>The set of some intervals, in any order, overlapping or not; empty ones are dropped.</summary>
    /// <exception cref="ArgumentException">An interval is open at one end.</exception>
    public static IntervalSet Of(IEnumerable<Interval> intervals)
    {
        ArgumentNullException.ThrowIfNull(intervals);

        var ordered = new List<Interval>();
        foreach (var interval in intervals)
        {
            if (!interval.HasStart || !interval.HasEnd)
            {
                throw new ArgumentException("Every interval has a start and an end.", nameof(intervals));
            }

            if (interval.Start < interval.End)
            {
                ordered.Add(interval);
            }
        }

        ordered.Sort(static (x, y) => x.Start.CompareTo(y.Start));
        var merged = new List<Interval>(ordered.Count);
        foreach (var interval in ordered)
        {
            if (merged.Count > 0 && interval.Start <= merged[^1].End)
            {
                var last = merged[^1];
                merged[^1] = new Interval(last.Start, interval.End > last.End ? interval.End : last.End);
            }
            else
            {
                merged.Add(interval);
            }
        }

        return new IntervalSet(merged);
    }

    /// <summary>The set of one interval from <paramref name="start"/> to <paramref name="end"/>; empty if it does not go forward.</summary>
    public static IntervalSet Between(Instant start, Instant end) => start < end ? new IntervalSet([new Interval(start, end)]) : Empty;

    /// <summary>The instants in this set or in the other.</summary>
    public IntervalSet Union(IntervalSet other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Of(intervals.Concat(other.intervals));
    }

    /// <summary>The instants in this set and in the other.</summary>
    public IntervalSet Intersect(IntervalSet other)
    {
        ArgumentNullException.ThrowIfNull(other);

        var result = new List<Interval>();
        int i = 0, j = 0;
        while (i < intervals.Count && j < other.intervals.Count)
        {
            var start = Latest(intervals[i].Start, other.intervals[j].Start);
            var end = Earliest(intervals[i].End, other.intervals[j].End);
            if (start < end)
            {
                result.Add(new Interval(start, end));
            }

            if (intervals[i].End <= other.intervals[j].End)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return new IntervalSet(result);
    }

    /// <summary>The instants in this set and not in the other.</summary>
    public IntervalSet Except(IntervalSet other)
    {
        ArgumentNullException.ThrowIfNull(other);

        var result = new List<Interval>();
        var j = 0;
        foreach (var interval in intervals)
        {
            var start = interval.Start;
            while (j < other.intervals.Count && other.intervals[j].End <= start)
            {
                j++;
            }

            var k = j;
            while (k < other.intervals.Count && other.intervals[k].Start < interval.End)
            {
                if (other.intervals[k].Start > start)
                {
                    result.Add(new Interval(start, other.intervals[k].Start));
                }

                // The other set is in order and without overlaps, so each of its ends is after the instant reached so far.
                start = other.intervals[k].End;
                k++;
            }

            if (start < interval.End)
            {
                result.Add(new Interval(start, interval.End));
            }
        }

        return new IntervalSet(result);
    }

    /// <summary>
    /// The first <paramref name="amount"/> of real time of the set, from its earliest instant; all of it if the set is shorter.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The amount is negative.</exception>
    public IntervalSet TakeFromStart(Duration amount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, Duration.Zero);

        var result = new List<Interval>();
        var left = amount;
        foreach (var interval in intervals)
        {
            if (left <= Duration.Zero)
            {
                break;
            }

            if (interval.Duration <= left)
            {
                result.Add(interval);
                left -= interval.Duration;
            }
            else
            {
                result.Add(new Interval(interval.Start, interval.Start + left));
                left = Duration.Zero;
            }
        }

        return new IntervalSet(result);
    }

    private static Instant Earliest(Instant first, Instant second) => first < second ? first : second;

    private static Instant Latest(Instant first, Instant second) => first > second ? first : second;
}
