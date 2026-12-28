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
        var worked = Instants(closed);

        var alerts = new List<BreakAlert>();
        var matches = Match(pairing, plan.Breaks, rules.BreakOverrunGrace, alerts);
        var matched = new HashSet<PlannedBreak>(matches.Values, ReferenceEqualityComparer.Instance);
        var pending = Reserve(pairing, plan.Breaks, matched);

        // RN-026: a break taken with its type counts if its type counts in the schedule, or if it is a break to nurse. One without its type ("pausa sin
        // clasificar") is neither: it is kept apart, it is not deducted from W_d and it is not credited as a break of any type.
        var computable = Duration.Zero;
        var taken = new List<Interval>();
        var notCounted = new List<Interval>();
        var unclassified = new List<UnclassifiedBreak>();
        foreach (var segment in closed)
        {
            foreach (var breakTaken in segment.Breaks)
            {
                var interval = new Interval(breakTaken.Start.At, breakTaken.End!.At);
                taken.Add(interval);
                if (breakTaken.Start.BreakType is not { } type)
                {
                    unclassified.Add(new UnclassifiedBreak(breakTaken.Start.PunchId, interval));
                }
                else if (Counts(type, plan.Breaks))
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
        // One pending classification (Reserve) is neither deducted nor alerted.
        var free = worked.Except(IntervalSet.Of(taken));
        var deducted = new List<DeductedBreak>();
        var deductedSet = IntervalSet.Empty;
        var unmatched = plan.Breaks.Where((planned, ordinal) => !matched.Contains(planned) && !pending.ContainsKey(ordinal));
        foreach (var planned in unmatched.OrderBy(static planned => planned.Window.Start))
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

        // RN-027 ProvisionalMinutes: what W_d keeps of the segments with a punch "en revisión" (RN-030) and of the breaks without their type, as the union
        // of their instants, so a break without its type inside a segment under review is not counted twice.
        var unclassifiedSet = IntervalSet.Of(unclassified.Select(static breakTaken => breakTaken.Taken));
        var provisional = effective.Intersect(Instants(closed.Where(static segment => segment.Provisional)).Union(unclassifiedSet)).Total;
        var disputed = effective.Intersect(Instants(closed.Where(static segment => segment.Disputed))).Total;

        var pendingBreaks = pending.Select(reserved => Pending(plan.Breaks, reserved.Key, reserved.Value))
            .OrderBy(static candidate => candidate.Break.Window.Start)
            .ThenBy(static candidate => candidate.Ordinal)
            .ToList();

        return new WorkedTime(
            worked.Total,
            computable,
            nonComputable.Total,
            early.Total,
            effective.Total,
            provisional,
            disputed,
            unclassifiedSet.Total,
            effective.Intervals,
            unclassified,
            deducted,
            pendingBreaks,
            alerts);
    }

    /// <summary>Whether a break taken with its type counts (RN-026): a break to nurse always; another if a break of its type counts in the schedule.</summary>
    private static bool Counts(BreakKind type, IReadOnlyList<PlannedBreak> planned) =>
        type == BreakKind.Lactation || planned.Any(candidate => candidate.Type == type && candidate.IsComputable);

    /// <summary>
    /// Matches each break taken with its type with at most one break of the schedule of its type, at any distance, and each break of the schedule with at
    /// most one break taken (RN-026). Of every pair that can match, the best goes first, whatever the order of the breaks: the most overlap, the nearest
    /// start, the earliest window and the earliest break. A matched break of the schedule was punched; a closed break taken that lasted more than it plus
    /// the grace is an overrun. A break without its type matches none (<see cref="Reserve"/>). The matches go by the id of the <c>BreakStart</c>.
    /// </summary>
    private static Dictionary<Guid, PlannedBreak> Match(Pairing pairing, IReadOnlyList<PlannedBreak> planned, Duration grace, List<BreakAlert> alerts)
    {
        var taken = pairing.Segments.SelectMany(static segment => segment.Breaks).Where(static breakTaken => breakTaken.Start.BreakType is not null).ToArray();
        var pairs = new List<(TakenBreak Taken, PlannedBreak Planned, Duration Overlap, Duration Distance)>();
        foreach (var breakTaken in taken)
        {
            var start = breakTaken.Start.At;
            var end = breakTaken.End?.At ?? start;
            foreach (var candidate in planned.Where(candidate => candidate.Type == breakTaken.Start.BreakType))
            {
                pairs.Add((breakTaken, candidate, Overlap(start, end, candidate.Window), Distance(start, candidate.Window.Start)));
            }
        }

        var byPunch = new Dictionary<Guid, PlannedBreak>();
        var matched = new HashSet<PlannedBreak>(ReferenceEqualityComparer.Instance);
        foreach (var pair in pairs
            .OrderByDescending(static pair => pair.Overlap)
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

    /// <summary>
    /// The breaks of the schedule pending classification (RN-026 "Pausa sin clasificar"), by their ordinal in the plan, each with the breaks without their
    /// type that reserve it: those no break with its type matched (<see cref="Match"/>) whose window a break without its type overlaps or, while that break
    /// has no end, contains its start. Every candidate is pending, without choosing a type by a tie-break, and keeps every break that reserves it (many to
    /// many): reserving one is neither approving a type nor proof that it was taken, so it is not deducted and raises neither <see cref="BreakOverrun"/>
    /// nor <see cref="BreakNotRecorded"/>. One a break with its type already matched is never reserved.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (owner decision of 28-Dec-2026, docs PR #563, 03 RN-026 "Pausa sin clasificar", not merged yet; BLK-F1-016 part 16a of the
    /// alignment): until HR classifies a <c>BreakStart</c> without its type, no minute of the windows it touches is deducted automatically. Classifying it
    /// later is a new fact that recalculates its date (RN-223), never the history in bulk.
    /// </remarks>
    private static Dictionary<int, List<TakenBreak>> Reserve(Pairing pairing, IReadOnlyList<PlannedBreak> planned, HashSet<PlannedBreak> matched)
    {
        var pending = new Dictionary<int, List<TakenBreak>>();
        foreach (var breakTaken in pairing.Segments.SelectMany(static segment => segment.Breaks).Where(static breakTaken => breakTaken.Start.BreakType is null))
        {
            var start = breakTaken.Start.At;
            var end = breakTaken.End?.At ?? start;
            for (var ordinal = 0; ordinal < planned.Count; ordinal++)
            {
                var candidate = planned[ordinal];
                if (!matched.Contains(candidate)
                    && (Overlap(start, end, candidate.Window) > Duration.Zero || (breakTaken.End is null && candidate.Window.Contains(start))))
                {
                    if (!pending.TryGetValue(ordinal, out var reservedBy))
                    {
                        reservedBy = [];
                        pending.Add(ordinal, reservedBy);
                    }

                    reservedBy.Add(breakTaken);
                }
            }
        }

        return pending;
    }

    /// <summary>A break of the schedule pending classification, with the <c>BreakStart</c> that reserve it by their instant and then by their id.</summary>
    private static PendingBreak Pending(IReadOnlyList<PlannedBreak> planned, int ordinal, List<TakenBreak> reservedBy) =>
        new(planned[ordinal], ordinal, [.. reservedBy.OrderBy(static breakTaken => breakTaken.Start.At).ThenBy(static breakTaken => breakTaken.Start.PunchId)
            .Select(static breakTaken => breakTaken.Start.PunchId)]);

    /// <summary>The instants of some closed segments.</summary>
    private static IntervalSet Instants(IEnumerable<WorkSegment> segments) =>
        IntervalSet.Of(segments.Select(static segment => new Interval(segment.Start.At, segment.End!.At)));

    private static Duration Overlap(Instant start, Instant end, Interval window)
    {
        var from = start > window.Start ? start : window.Start;
        var to = end < window.End ? end : window.End;
        return from < to ? to - from : Duration.Zero;
    }

    private static Duration Distance(Instant first, Instant second) => first > second ? first - second : second - first;
}
