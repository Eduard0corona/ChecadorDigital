using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// The hours worked of a workday (RN-026, RN-027) from its pairing (RN-022) and what its schedule planned. Pure: every value it needs comes in, and the
/// same inputs give the same result.
/// </summary>
internal static class WorkedTimeCalculator
{
    /// <summary>Computes the hours worked.</summary>
    /// <param name="pairing">The segments and breaks of the workday.</param>
    /// <param name="plan">The breaks of the schedule, the expected start and the overtime authorized beforehand.</param>
    /// <param name="rules">The policies in force on the date of the workday.</param>
    /// <exception cref="ArgumentException">The grace is negative, or a break of the schedule has a window open at one end or does not last.</exception>
    public static WorkedTime Compute(Pairing pairing, WorkedTimePlan plan, WorkedTimeRules rules)
    {
        ArgumentNullException.ThrowIfNull(pairing);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.BreakOverrunGrace < Duration.Zero)
        {
            throw new ArgumentException("The grace of a break overrun is not negative.", nameof(rules));
        }

        foreach (var planned in plan.Breaks)
        {
            ArgumentNullException.ThrowIfNull(planned, nameof(plan));
            if (!planned.Window.HasStart || !planned.Window.HasEnd || planned.Expected <= Duration.Zero || !Enum.IsDefined(planned.Type))
            {
                throw new ArgumentException("A break of the schedule has a type, a window with a start and an end, and lasts.", nameof(plan));
            }
        }

        // RN-027 Gross_d: only closed segments add time (P-2).
        var closed = pairing.Segments.Where(static segment => segment.IsClosed).ToList();
        var worked = IntervalSet.Of(closed.Select(static segment => new Interval(segment.Start.At, segment.End!.At)));

        var alerts = new List<BreakAlert>();
        var matches = Match(pairing, plan.Breaks, rules.BreakOverrunGrace, alerts);
        var matched = new HashSet<PlannedBreak>(matches.Values, ReferenceEqualityComparer.Instance);

        // RN-026: a break taken counts if its type counts in the schedule, or if it is a break to nurse.
        var computable = Duration.Zero;
        var taken = new List<Interval>();
        var notCounted = new List<Interval>();
        foreach (var segment in closed)
        {
            foreach (var breakTaken in segment.Breaks)
            {
                var interval = new Interval(breakTaken.Start.At, breakTaken.End!.At);
                taken.Add(interval);
                if (Counts(breakTaken.Start.BreakType, matches.GetValueOrDefault(breakTaken.Start.PunchId), plan.Breaks))
                {
                    computable += interval.Duration;
                }
                else
                {
                    notCounted.Add(interval);
                }
            }
        }

        // RN-026: a break of the schedule not punched is deducted, min(ExpectedMinutes, |tramos ∩ Window|), only when it need not be punched and does not
        // count; it takes the time worked of its window that no break taken covers, from the start of its window, and two breaks never take the same time.
        var free = worked.Except(IntervalSet.Of(taken));
        var deducted = new List<DeductedBreak>();
        var deductedSet = IntervalSet.Empty;
        foreach (var planned in plan.Breaks.Where(planned => !matched.Contains(planned)).OrderBy(static planned => planned.Window.Start))
        {
            var window = IntervalSet.Between(planned.Window.Start, planned.Window.End);
            if (planned.PunchRequired)
            {
                // Not invented: it is not deducted, and it is an alert only if the worker was working during its window.
                if (worked.Intersect(window).Total > Duration.Zero)
                {
                    alerts.Add(new BreakNotRecorded(planned));
                }

                continue;
            }

            if (planned.IsComputable)
            {
                continue;
            }

            var part = free.Except(deductedSet).Intersect(window).TakeFromStart(planned.Expected);
            deducted.Add(new DeductedBreak(planned, part.Intervals));
            deductedSet = deductedSet.Union(part);
        }

        var nonComputable = IntervalSet.Of(notCounted).Union(deductedSet);
        var effective = worked.Except(nonComputable);

        // RN-027 EarlyExcl_d: with early_arrival_counts = false, the time worked between the first ClockIn and the expected start that overtime authorized
        // beforehand does not cover. It is taken from what already counts, so it never deducts a break twice.
        var early = IntervalSet.Empty;
        if (!rules.EarlyArrivalCounts && plan.ExpectedStart is { } expectedStart && pairing.Segments.Count > 0)
        {
            early = effective.Intersect(IntervalSet.Between(pairing.Segments[0].Start.At, expectedStart))
                .Except(IntervalSet.Of(plan.PreauthorizedOvertime));
            effective = effective.Except(early);
        }

        var provisional = Duration.Zero;
        var disputed = Duration.Zero;
        foreach (var segment in closed)
        {
            var adds = effective.Intersect(IntervalSet.Between(segment.Start.At, segment.End!.At)).Total;
            provisional += segment.Provisional ? adds : Duration.Zero;
            disputed += segment.Disputed ? adds : Duration.Zero;
        }

        return new WorkedTime(
            worked.Total,
            computable,
            nonComputable.Total,
            early.Total,
            effective.Total,
            provisional,
            disputed,
            effective.Intervals,
            deducted,
            alerts);
    }

    /// <summary>
    /// Whether a break taken counts (RN-026): a break to nurse always; another if a break of its type counts in the schedule. One without its type is the
    /// break of the schedule it matched: it counts if that one counts, and without one it does not (its type is not invented).
    /// </summary>
    private static bool Counts(BreakKind? type, PlannedBreak? match, IReadOnlyList<PlannedBreak> planned) => type switch
    {
        null => match?.IsComputable ?? false,
        BreakKind.Lactation => true,
        { } kind => planned.Any(candidate => candidate.Type == kind && candidate.IsComputable),
    };

    /// <summary>
    /// Matches each break taken with at most one break of the schedule, and each break of the schedule with at most one break taken (RN-026). A break with
    /// its type can match a break of the schedule of its type, at any distance; one without its type (SUPUESTO) only a break of the schedule of any type
    /// whose window it overlaps, or, while it has no end, that contains its start. Of every pair that can match, the best goes first, whatever the order
    /// of the breaks: with its type before without it, then the most overlap, the nearest start, the earliest window and the earliest break. A matched
    /// break of the schedule was punched; a closed break taken that lasted more than it plus the grace is an overrun. The matches go by the id of the
    /// <c>BreakStart</c>.
    /// </summary>
    private static Dictionary<Guid, PlannedBreak> Match(Pairing pairing, IReadOnlyList<PlannedBreak> planned, Duration grace, List<BreakAlert> alerts)
    {
        var taken = pairing.Segments.SelectMany(static segment => segment.Breaks).ToArray();
        var pairs = new List<(TakenBreak Taken, PlannedBreak Planned, bool Typed, Duration Overlap, Duration Distance)>();
        foreach (var breakTaken in taken)
        {
            var type = breakTaken.Start.BreakType;
            var start = breakTaken.Start.At;
            var end = breakTaken.End?.At ?? start;
            foreach (var candidate in planned)
            {
                var overlap = Overlap(start, end, candidate.Window);
                var matches = type is { } kind
                    ? candidate.Type == kind
                    : overlap > Duration.Zero || (breakTaken.End is null && candidate.Window.Contains(start));
                if (matches)
                {
                    pairs.Add((breakTaken, candidate, type is not null, overlap, Distance(start, candidate.Window.Start)));
                }
            }
        }

        var byPunch = new Dictionary<Guid, PlannedBreak>();
        var matched = new HashSet<PlannedBreak>(ReferenceEqualityComparer.Instance);
        foreach (var pair in pairs
            .OrderByDescending(static pair => pair.Typed)
            .ThenByDescending(static pair => pair.Overlap)
            .ThenBy(static pair => pair.Distance)
            .ThenBy(static pair => pair.Planned.Window.Start)
            .ThenBy(static pair => pair.Taken.Start.At))
        {
            if (!byPunch.ContainsKey(pair.Taken.Start.PunchId) && matched.Add(pair.Planned))
            {
                byPunch.Add(pair.Taken.Start.PunchId, pair.Planned);
            }
        }

        // The overruns in the order of the breaks taken.
        foreach (var breakTaken in taken)
        {
            if (breakTaken.IsClosed && byPunch.TryGetValue(breakTaken.Start.PunchId, out var best) && breakTaken.Duration - best.Expected - grace is var over
                && over > Duration.Zero)
            {
                alerts.Add(new BreakOverrun(breakTaken.Start.PunchId, best, over));
            }
        }

        return byPunch;
    }

    private static Duration Overlap(Instant start, Instant end, Interval window)
    {
        var from = start > window.Start ? start : window.Start;
        var to = end < window.End ? end : window.End;
        return from < to ? to - from : Duration.Zero;
    }

    private static Duration Distance(Instant first, Instant second) => first > second ? first - second : second - first;
}
