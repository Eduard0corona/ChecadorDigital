using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// A day of the week of a schedule (a <c>Shift</c> of the glossary; <c>days.Mon</c> of the definition, 06 ENT-WorkScheduleVersion): its segments and
/// breaks in wall-clock time and whether it is a continuous shift. It holds no date and no zone: <see cref="Resolve"/> gives them.
/// </summary>
/// <param name="Segments">The segments, in order, without overlaps, within 24 hours of the start of the first one.</param>
/// <param name="Breaks">The scheduled breaks, each with a window that overlaps the span of the segments.</param>
/// <param name="Continuous">Whether it is a continuous shift (art. 63).</param>
internal sealed record DayDefinition(IReadOnlyList<WallSpan> Segments, IReadOnlyList<ScheduledBreak> Breaks, bool Continuous)
{
    /// <summary>
    /// The rest that <paramref name="scheduledBreak"/> gives inside the day: the wall-clock minutes of its window within the segments, up to its expected
    /// minutes (<c>min(expectedMinutes, |segments ∩ window|)</c>, as <see cref="Resolve"/> deducts, whether the break counts or not). A window may overlap the
    /// span of the segments by a single minute, so its expected minutes alone say nothing of the rest within the workday (art. 63; MAJOR of #126).
    /// </summary>
    public int MinutesWithin(ScheduledBreak scheduledBreak)
    {
        ArgumentNullException.ThrowIfNull(scheduledBreak);
        var window = scheduledBreak.Window;
        var inside = Segments.Sum(segment => Math.Max(0, Math.Min(segment.End, window.End) - Math.Max(segment.Start, window.Start)));
        return Math.Min(scheduledBreak.ExpectedMinutes, inside);
    }

    /// <summary>
    /// The day on a date and in a reference zone (RN-040, RN-003): every wall-clock minute becomes an instant with <see cref="ReferenceTime"/>, the windows
    /// of the breaks included; each break that does not count takes, from the start of its window, <c>min(expectedMinutes, |segments ∩ window|)</c> of real time (RN-026) out of what the
    /// earlier breaks left, and <c>S_d</c> is what remains.
    /// </summary>
    public ScheduledDay Resolve(LocalDate date, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var midnight = date.AtMidnight();
        Instant At(int minute) => ReferenceTime.InZone(midnight.PlusMinutes(minute), zone).ToInstant();

        List<Interval> segments = [.. Segments.Select(segment => new Interval(At(segment.Start), At(segment.End)))];
        var effective = segments.Where(static segment => segment.Duration > Duration.Zero).ToList();
        List<Interval> deducted = [];
        foreach (var scheduledBreak in Breaks.Where(static scheduledBreak => !scheduledBreak.Computable))
        {
            var window = new Interval(At(scheduledBreak.Window.Start), At(scheduledBreak.Window.End));
            var taken = IntervalSets.TakeFirst(IntervalSets.Intersect(effective, window), Duration.FromMinutes(scheduledBreak.ExpectedMinutes));
            deducted.AddRange(taken);
            effective = IntervalSets.Subtract(effective, taken);
        }

        List<ScheduledBreakOfDay> breaks = [.. Breaks.Select(scheduledBreak => new ScheduledBreakOfDay(
            scheduledBreak.Type.ToCode(),
            new Interval(At(scheduledBreak.Window.Start), At(scheduledBreak.Window.End)),
            Duration.FromMinutes(scheduledBreak.ExpectedMinutes),
            scheduledBreak.PunchRequired,
            scheduledBreak.Computable))];
        var scheduled = effective.Aggregate(Duration.Zero, static (sum, interval) => sum + interval.Duration);
        return new ScheduledDay(date, zone, segments, breaks, [.. deducted.OrderBy(static interval => interval.Start)], effective, scheduled, Continuous);
    }
}
