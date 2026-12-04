using NodaTime;

namespace Jornada.Modules.Scheduling.Contracts.Workdays;

/// <summary>
/// The classification of art. 60 LFT (RN-045), shared by the schedule (Scheduling, on the scheduled intervals) and the real workday (Attendance, on the
/// worked intervals): <c>Day</c> if N = 0; <c>Night</c> if D = 0; <c>Mixed</c> if N &lt; the threshold of a mixed workday; else <c>Night</c>.
/// </summary>
/// <remarks>
/// Every real instant (UTC) counts, labelled by its local hour in the reference zone: on a change of offset the repeated hour counts twice when it is night,
/// and the skipped hour does not exist. The intervals are swept between the hours of the window and the changes of offset of the zone, so the cost is a few
/// steps per interval and does not grow with its length in minutes.
/// </remarks>
public static class WorkdayClassifier
{
    /// <summary>Classifies the effective intervals of a workday (segments minus the breaks that do not count, RN-045).</summary>
    /// <param name="intervals">The intervals, in order and without overlaps, each with a start and an end.</param>
    /// <param name="zone">The reference zone of the workday (RN-002).</param>
    /// <param name="night">The night window of the catalog in force (<c>shift_window.night</c>).</param>
    /// <param name="mixedNightThreshold">The threshold of a mixed workday (<c>mixed_night_threshold_hours</c>, 3.5 h).</param>
    /// <exception cref="ArgumentException">An interval is open, the intervals overlap or go out of order, or the threshold is not positive.</exception>
    public static WorkdayClassification Classify(IEnumerable<Interval> intervals, DateTimeZone zone, NightWindow night, Duration mixedNightThreshold)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(night);
        if (mixedNightThreshold <= Duration.Zero)
        {
            throw new ArgumentException("The threshold of a mixed workday is positive.", nameof(mixedNightThreshold));
        }

        var worked = Duration.Zero;
        var nightTime = Duration.Zero;
        Instant? previousEnd = null;
        foreach (var interval in intervals)
        {
            if (!interval.HasStart || !interval.HasEnd)
            {
                throw new ArgumentException("Every interval has a start and an end.", nameof(intervals));
            }

            if (previousEnd is { } end && interval.Start < end)
            {
                throw new ArgumentException("The intervals go in order and without overlaps.", nameof(intervals));
            }

            worked += interval.Duration;
            nightTime += NightTime(interval, zone, night);
            previousEnd = interval.End;
        }

        var type = nightTime == Duration.Zero ? WorkdayType.Day
            : nightTime == worked ? WorkdayType.Night
            : nightTime < mixedNightThreshold ? WorkdayType.Mixed
            : WorkdayType.Night;
        return new WorkdayClassification(type, worked, nightTime);
    }

    /// <summary>
    /// The real time of an interval whose local hour is night. Inside one interval of the zone the offset is fixed, so the local hour moves with the instant
    /// and the next hour of the window is one instant; each step ends at that instant, at the next change of offset or at the end of the interval.
    /// </summary>
    private static Duration NightTime(Interval interval, DateTimeZone zone, NightWindow night)
    {
        var total = Duration.Zero;
        var at = interval.Start;
        while (at < interval.End)
        {
            var offsets = zone.GetZoneInterval(at);
            var local = at.WithOffset(offsets.WallOffset).LocalDateTime;
            var until = Earliest(interval.End, NextHourOfTheWindow(local, night).WithOffset(offsets.WallOffset).ToInstant());
            if (offsets.HasEnd)
            {
                until = Earliest(until, offsets.End);
            }

            if (night.Contains(local.TimeOfDay))
            {
                total += until - at;
            }

            at = until;
        }

        return total;
    }

    /// <summary>The first hour of the window (its start or its end) strictly after a local date and time: today or tomorrow.</summary>
    private static LocalDateTime NextHourOfTheWindow(LocalDateTime local, NightWindow night)
    {
        var next = local.Date.PlusDays(2).AtMidnight();
        foreach (var date in (ReadOnlySpan<LocalDate>)[local.Date, local.Date.PlusDays(1)])
        {
            foreach (var hour in (ReadOnlySpan<LocalTime>)[night.From, night.To])
            {
                var candidate = date.At(hour);
                if (candidate > local && candidate < next)
                {
                    next = candidate;
                }
            }
        }

        return next;
    }

    private static Instant Earliest(Instant first, Instant second) => first < second ? first : second;
}
