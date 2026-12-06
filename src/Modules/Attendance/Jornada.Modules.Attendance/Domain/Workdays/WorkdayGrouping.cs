using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>The values of RN-004, RN-005 and RN-023 in force for the worker (policies of the area <c>Attendance</c>, never constants).</summary>
/// <param name="AssociationWindow"><c>workday_association_window_minutes</c>: how far from the start of a shift an entry still belongs to it (RN-004).</param>
/// <param name="MergeGap"><c>segment_merge_gap_hours</c>: below this gap after an exit, a new entry continues the same workday (RN-005 b).</param>
/// <param name="MissingClockOutGrace"><c>missing_clockout_grace_hours</c>: how long after the scheduled end a workday without its exit stays open.</param>
/// <param name="OpenWorkdayMax"><c>open_workday_max_hours</c>: how long after its entry a workday stays open at most, and how far its punches reach.</param>
/// <param name="DuplicateWindow"><c>duplicate_window_seconds</c>: the window of RN-023 the pairing of each workday uses (<see cref="PunchPairing.Pair"/>).</param>
internal sealed record WorkdayGroupingRules(
    Duration AssociationWindow, Duration MergeGap, Duration MissingClockOutGrace, Duration OpenWorkdayMax, Duration DuplicateWindow);

/// <summary>A workday of a worker: its date (RN-004), its place among those of that date (RN-005), its zone (RN-002, RN-003) and its punches.</summary>
/// <param name="WorkdayDate">The date of the workday (RN-004).</param>
/// <param name="Ordinal">Its place among the workdays of that date, from 1 (06 ENT-WorkdayRecord); above 1, <c>DoubleShift</c> (RN-005).</param>
/// <param name="ReferenceZone">The zone fixed by its first punch (RN-003): that of the local date of the punch (RN-002).</param>
/// <param name="Scheduled">The scheduled hours of its date, when RN-004 gave it that shift (only one workday of a date takes it); null otherwise.</param>
/// <param name="Pairing">The pairing of its punches (RN-022).</param>
/// <param name="Late">
/// The late exit (RN-005): the first <c>ClockOut</c> after <c>ClockIn + open_workday_max_hours</c> while it had no exit, on the local date of that instant
/// at the latest, that RN-025 (c) does not give to another shift. It enters with <c>OutOfSequence</c> and is not paired. Empty or one punch.
/// </param>
/// <param name="OpenUntil">
/// When its last segment has no exit: <c>min(scheduled end + missing_clockout_grace_hours, ClockIn + open_workday_max_hours)</c> (RN-005). Before it the
/// workday is still open; from it on, its <c>MissingPunch(ClockOut)</c> stands and it is incomplete. Null when every segment is closed.
/// </param>
internal sealed record WorkdayGroup(
    LocalDate WorkdayDate,
    int Ordinal,
    DateTimeZone ReferenceZone,
    ScheduledHours? Scheduled,
    Pairing Pairing,
    IReadOnlyList<WorkdayPunch> Late,
    Instant? OpenUntil)
{
    /// <summary><c>DoubleShift</c> (RN-005): another workday of the same date came first.</summary>
    public bool DoubleShift => Ordinal > 1;

    /// <summary>Every punch of the workday, in the order of RN-021: the paired ones and then the late exit.</summary>
    public IReadOnlyList<WorkdayPunch> Punches { get; } = [.. Pairing.Punches, .. Late];

    /// <summary>The anomalies of the pairing and an <c>OutOfSequence</c> for the late exit.</summary>
    public IReadOnlyList<PairingAnomaly> Anomalies { get; } = [.. Pairing.Anomalies, .. Late.Select(static punch => new OutOfSequence(punch.PunchId))];
}

/// <summary>
/// The grouping of the punches of a worker into workdays (RN-004, RN-005), from the set in force (RN-020) in the order of RN-021. It does not depend on
/// the order of arrival (RN-024, INV-02): a punch that syncs late regroups the workdays around it as if it had arrived in time.
/// </summary>
internal static class WorkdayGrouping
{
    /// <summary>Groups the punches of a worker into workdays, in order.</summary>
    /// <param name="punches">The punches with their value in force (RN-162), in any order. The first one does not continue a workday from before.</param>
    /// <param name="calendar">The days of the worker, with one more on each side of the local dates of the punches.</param>
    /// <param name="rules">The values of RN-004, RN-005 and RN-023.</param>
    /// <exception cref="ArgumentException">
    /// The punches are not a valid set (<see cref="PunchPairing.Pair"/>), a value of <paramref name="rules"/> is negative (or <c>open_workday_max_hours</c>
    /// is not positive), or the calendar does not cover a punch.
    /// </exception>
    public static IReadOnlyList<WorkdayGroup> Group(IEnumerable<WorkdayPunch> punches, WorkdayCalendar calendar, WorkdayGroupingRules rules)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.AssociationWindow < Duration.Zero || rules.MergeGap < Duration.Zero || rules.MissingClockOutGrace < Duration.Zero
            || rules.OpenWorkdayMax <= Duration.Zero || rules.DuplicateWindow < Duration.Zero)
        {
            throw new ArgumentException("The windows of RN-004, RN-005 and RN-023 are not negative, and open_workday_max_hours is positive.", nameof(rules));
        }

        var counted = PunchPairing.InForce(punches);
        var builders = new List<Builder>();
        var takenShifts = new HashSet<LocalDate>();
        Builder? current = null;
        for (var i = 0; i < counted.Count; i++)
        {
            var punch = counted[i];
            if (current is null)
            {
                current = Open(punch, calendar, rules, takenShifts, builders);
                continue;
            }

            if (punch.Type == PunchTypeCode.ClockIn)
            {
                // RN-005: the workday without its exit stays open until its deadline; an entry before it that RN-004 does not give to another shift is a
                // second entry in a row (RN-022). After an exit, (a) or (b) decide.
                var joins = current.IsOpen
                    ? punch.At < current.Deadline(rules) && !BelongsToAnotherShift(current, punch, calendar, rules)
                    : MayContinue(current, punch, counted, i, calendar, rules);
                if (joins)
                {
                    current.Add(punch);
                    continue;
                }

                current = Open(punch, calendar, rules, takenShifts, builders);
                continue;
            }

            var reach = current.Reach(rules);
            if (punch.At <= reach && (current.IsOpen || !BelongsToAnotherShift(current, punch, calendar, rules)))
            {
                // RN-005: with the workday open, its punches up to ClockIn + open_workday_max_hours join it. Closed, a punch within that reach joins it
                // only if RN-025 (c) does not give it to another shift.
                current.Add(punch);
            }
            else if (current.IsOpen && IsLateExit(current, punch, reach, calendar, rules))
            {
                // RN-005: the late exit enters the open workday with OutOfSequence.
                current.AddLate(punch);
            }
            else
            {
                current = Open(punch, calendar, rules, takenShifts, builders);
            }
        }

        var ordinals = new Dictionary<LocalDate, int>();
        var groups = new List<WorkdayGroup>(builders.Count);
        foreach (var builder in builders)
        {
            var ordinal = ordinals[builder.Date] = ordinals.GetValueOrDefault(builder.Date) + 1;
            var pairing = PunchPairing.Pair(builder.Punches, rules.DuplicateWindow);
            Instant? openUntil = builder.IsOpen ? builder.Deadline(rules) : null;
            groups.Add(new WorkdayGroup(builder.Date, ordinal, builder.Zone, builder.Shift, pairing, builder.Late, openUntil));
        }

        return groups;
    }

    /// <summary>
    /// RN-004 for an instant: the shift of the day before, the day or the day after its local date whose start is within the window (the nearest; on a
    /// tie, the earliest, because the days go in order of date); if none, the shift that contains it (a big lateness); if none, no shift and its local
    /// date. A punch that is not an entry opens a workday only without its entry, so it looks for the shift that contains it up to
    /// <c>missing_clockout_grace_hours</c> after its end.
    /// </summary>
    internal static (CalendarDay Day, ScheduledHours? Shift, DateTimeZone Zone) Associate(
        WorkdayPunch punch, WorkdayCalendar calendar, WorkdayGroupingRules rules)
    {
        var d = calendar.DayOf(punch.At);
        var zone = calendar.At(d).Zone;
        CalendarDay? nearest = null;
        var nearestDistance = Duration.MaxValue;
        CalendarDay? containing = null;
        for (var i = d - 1; i <= d + 1; i++)
        {
            var day = calendar.At(i);
            if (day.Scheduled is not { } shift)
            {
                continue;
            }

            var distance = punch.At >= shift.ExpectedStart ? punch.At - shift.ExpectedStart : shift.ExpectedStart - punch.At;
            if (punch.Type == PunchTypeCode.ClockIn && distance <= rules.AssociationWindow && distance < nearestDistance)
            {
                nearest = day;
                nearestDistance = distance;
            }

            var end = punch.Type == PunchTypeCode.ClockIn ? shift.ExpectedEnd : shift.ExpectedEnd + rules.MissingClockOutGrace;
            if (containing is null && shift.ExpectedStart <= punch.At && punch.At < end)
            {
                containing = day;
            }
        }

        var associated = nearest ?? containing;
        return associated is null ? (calendar.At(d), null, zone) : (associated, associated.Scheduled, zone);
    }

    /// <summary>
    /// RN-005 after an exit: a new entry continues the workday if (a) both belong to the same scheduled split shift, or (b) the gap is below
    /// <c>segment_merge_gap_hours</c> and RN-004 does not give the entry another shift. In both cases the punches of the segment it opens stay within
    /// <c>ClockIn + open_workday_max_hours</c> of the workday, so its <c>W_d</c> never passes that value (INV-01).
    /// </summary>
    private static bool MayContinue(
        Builder current, WorkdayPunch entry, List<WorkdayPunch> counted, int index, WorkdayCalendar calendar, WorkdayGroupingRules rules)
    {
        if (current.LastClockOut is not { } lastClockOut)
        {
            return false;
        }

        var reach = current.Reach(rules);
        for (var j = index; j < counted.Count && (j == index || counted[j].Type != PunchTypeCode.ClockIn); j++)
        {
            if (counted[j].At > reach)
            {
                return false;
            }
        }

        var (day, shift, _) = Associate(entry, calendar, rules);
        var anotherShift = IsAnotherShift(current, day, shift);
        if (shift is not null && !anotherShift && current.Shift!.Segments.Count > 1)
        {
            return true;
        }

        return entry.At - lastClockOut < rules.MergeGap && !anotherShift;
    }

    /// <summary>
    /// RN-005: the late exit of the open workday is the first <c>ClockOut</c> after <c>ClockIn + open_workday_max_hours</c>, on the local date of that
    /// instant at the latest, that RN-025 (c) does not give to another shift. Any other punch after that instant opens a workday of its own.
    /// </summary>
    private static bool IsLateExit(Builder current, WorkdayPunch punch, Instant reach, WorkdayCalendar calendar, WorkdayGroupingRules rules) =>
        punch.Type == PunchTypeCode.ClockOut
        && !current.HasLateExit
        && calendar.At(calendar.DayOf(punch.At)).LocalDay.Start <= reach
        && !BelongsToAnotherShift(current, punch, calendar, rules);

    /// <summary>RN-004 and RN-025 (c) for a punch after the first of the workday: whether they give it another shift (<see cref="IsAnotherShift"/>).</summary>
    private static bool BelongsToAnotherShift(Builder current, WorkdayPunch punch, WorkdayCalendar calendar, WorkdayGroupingRules rules)
    {
        var (day, shift, _) = Associate(punch, calendar, rules);
        return IsAnotherShift(current, day, shift);
    }

    /// <summary>
    /// "Otro turno" of RN-005 (b): a shift other than the one the workday took. A workday that took no shift has none of its own, so any shift is
    /// another one.
    /// </summary>
    private static bool IsAnotherShift(Builder current, CalendarDay day, ScheduledHours? shift) =>
        shift is not null && (current.Shift is null || day.Date != current.Date);

    private static Builder Open(
        WorkdayPunch punch, WorkdayCalendar calendar, WorkdayGroupingRules rules, HashSet<LocalDate> takenShifts, List<Builder> builders)
    {
        var (day, shift, zone) = Associate(punch, calendar, rules);

        // Only one workday of a date takes its shift: the first that RN-004 gives it to. The next ones of that date are DoubleShift, without schedule.
        var builder = new Builder(day.Date, zone, shift is not null && takenShifts.Add(day.Date) ? shift : null);
        builder.Add(punch);
        builders.Add(builder);
        return builder;
    }

    /// <summary>A workday while the punches are read.</summary>
    private sealed class Builder(LocalDate date, DateTimeZone zone, ScheduledHours? shift)
    {
        private readonly List<WorkdayPunch> punches = [];
        private readonly List<WorkdayPunch> late = [];
        private Instant? firstClockIn;
        private Instant openSince;

        public LocalDate Date { get; } = date;

        public DateTimeZone Zone { get; } = zone;

        public ScheduledHours? Shift { get; } = shift;

        public IReadOnlyList<WorkdayPunch> Punches => punches;

        public IReadOnlyList<WorkdayPunch> Late => late;

        /// <summary>Whether its late exit already came (RN-005).</summary>
        public bool HasLateExit => late.Count > 0;

        /// <summary>Whether its last segment has no exit: RN-022 seen as open or not (a break does not change it).</summary>
        public bool IsOpen { get; private set; }

        /// <summary>The exit that closed its last segment.</summary>
        public Instant? LastClockOut { get; private set; }

        public void Add(WorkdayPunch punch)
        {
            punches.Add(punch);
            switch (punch.Type)
            {
                case PunchTypeCode.ClockIn when !IsOpen:
                    firstClockIn ??= punch.At;
                    openSince = punch.At;
                    IsOpen = true;
                    break;
                case PunchTypeCode.ClockOut when IsOpen:
                    LastClockOut = punch.At;
                    IsOpen = false;
                    break;
            }
        }

        public void AddLate(WorkdayPunch punch) => late.Add(punch);

        /// <summary>How far its punches reach: <c>ClockIn + open_workday_max_hours</c>, from its first punch when it has no entry.</summary>
        public Instant Reach(WorkdayGroupingRules rules) => (firstClockIn ?? punches[0].At) + rules.OpenWorkdayMax;

        /// <summary>
        /// RN-005: <c>min(scheduled end + missing_clockout_grace_hours, ClockIn + open_workday_max_hours)</c>. A segment that opened at or after the
        /// scheduled end plus the grace (more time after the schedule, continued by RN-005 b) would be past that minimum before it starts, so only
        /// <c>ClockIn + open_workday_max_hours</c> bounds it.
        /// </summary>
        public Instant Deadline(WorkdayGroupingRules rules)
        {
            var reach = Reach(rules);
            if (Shift is null)
            {
                return reach;
            }

            var graceEnd = Shift.ExpectedEnd + rules.MissingClockOutGrace;
            return openSince < graceEnd ? Instant.Min(graceEnd, reach) : reach;
        }
    }
}
