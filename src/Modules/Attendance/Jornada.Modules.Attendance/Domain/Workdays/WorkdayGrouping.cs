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
/// The punches after <c>ClockIn + open_workday_max_hours</c> that enter it with <c>OutOfSequence</c> and are not paired: its late exit (RN-005: the first
/// <c>ClockOut</c> after that instant while it had no exit, if RN-025 (c) does not give it to another shift) and the near duplicates of its last punch
/// (RN-023).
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

    /// <summary>Every punch of the workday, in the order of RN-021: the paired ones and then the late ones.</summary>
    public IReadOnlyList<WorkdayPunch> Punches { get; } = [.. Pairing.Punches, .. Late];

    /// <summary>The anomalies of the pairing and an <c>OutOfSequence</c> for each late punch.</summary>
    public IReadOnlyList<PairingAnomaly> Anomalies { get; } = [.. Pairing.Anomalies, .. Late.Select(static punch => new OutOfSequence(punch.PunchId))];
}

/// <summary>
/// The grouping of the punches of a worker into workdays (RN-004, RN-005), from the set in force (RN-020) in the order of RN-021. It does not depend on
/// the order of arrival (RN-024, INV-02): a punch that syncs late regroups the workdays around it as if it had arrived in time.
/// </summary>
/// <remarks>
/// <para>
/// A date given by an accepted <c>ReassignWorkdayDate</c> (<see cref="WorkdayPunch.AssignedDate"/>, BLK-F1-019 part 19e-3) wins over RN-004, which
/// "solo cambia por corrección": the workday of that punch takes it.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an entry with an assigned date opens its own workday of that date (the zone stays that of its own day, RN-003); an entry assigned
/// elsewhere than the open workday does not join it. Any other punch with an assigned date moves the workday it falls in to that date (the first such
/// punch of the workday decides), and the workday gives up its shift. Either way the workday takes the shift of the new date when no workday took it
/// first and the workday starts before that shift ends (before its end plus <c>missing_clockout_grace_hours</c> when it starts with another type), as
/// RN-004 reads a shift that contains a punch; otherwise it has none.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the date holds only while the workday starts and ends within the day before and the day after it, as any workday of a date
/// (RN-024): a date more than one day from the local date of its punch is ignored, and so is the date of a workday with a punch more than one day from
/// it (the entry that took it still opens a workday of its own). Either way RN-004 decides, with the shift it gives. The recalculation of a date reads
/// the punches of <c>d−2..d+2</c> (<c>WorkdayInputsReader</c>), so it sees whole every workday with a punch on <c>d−1..d+1</c> and gives it the date
/// that every other recalculation gives it: the result does not depend on which date is recalculated.
/// </para>
/// </remarks>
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

            var reach = current.Reach(rules);
            if (current.IsNearDuplicate(punch, rules))
            {
                // RN-023: a punch of the same type within duplicate_window_seconds after the last one of the workday stays in it, and RN-022 leaves it
                // out of sequence. After ClockIn + open_workday_max_hours it is a late punch, like the late exit (a late punch is always after it).
                if (punch.At > reach)
                {
                    current.AddLate(punch);
                }
                else
                {
                    current.Add(punch);
                }

                continue;
            }

            if (punch.Type == PunchTypeCode.ClockIn)
            {
                // RN-005: the workday without its exit stays open until its deadline; an entry before it that RN-004 does not give to another shift is a
                // second entry in a row (RN-022). After an exit, (a) or (b) decide. An entry a correction gave another date opens a workday of that date.
                var joins = !IsAssignedElsewhere(current, punch, calendar) && (current.IsOpen
                    ? punch.At < current.Deadline(rules) && !BelongsToAnotherShift(current, punch, calendar, rules, takenShifts)
                    : MayContinue(current, punch, counted, i, calendar, rules, takenShifts));
                if (joins)
                {
                    current.Add(punch);
                    continue;
                }

                current = Open(punch, calendar, rules, takenShifts, builders);
                continue;
            }

            if (punch.At <= reach && (current.IsOpen || !BelongsToAnotherShift(current, punch, calendar, rules, takenShifts)))
            {
                // RN-005: with the workday open, its punches up to ClockIn + open_workday_max_hours join it. Closed, a punch within that reach joins it
                // only if RN-025 (c) does not give it to another shift.
                current.Add(punch);
            }
            else if (current.IsOpen && IsLateExit(current, punch, calendar, rules, takenShifts))
            {
                // RN-005: the late exit enters the open workday with OutOfSequence.
                current.AddLate(punch);
            }
            else
            {
                current = Open(punch, calendar, rules, takenShifts, builders);
            }
        }

        var shiftsHeld = builders.Where(static builder => builder.Shift is not null).Select(static builder => builder.Date).ToHashSet();
        foreach (var builder in builders)
        {
            var all = builder.Punches.Concat(builder.Late).ToList();
            if (all.Select(punch => Assigned(punch, calendar)).FirstOrDefault(static day => day is not null) is not { } assigned)
            {
                continue;
            }

            if (all.TrueForAll(punch => IsNear(assigned.Date, LocalDateOf(punch, calendar))))
            {
                // A punch other than the entry that opened the workday carries the date of a correction: the workday moves there (see the remarks).
                if (assigned.Date != builder.Date)
                {
                    MoveTo(builder, assigned.Date, ShiftThere(assigned, builder.First, rules), shiftsHeld);
                }
            }
            else if (Assigned(builder.First, calendar) is not null)
            {
                // The entry that opened the workday took the date, but the workday leaves its reach: back to RN-004 (see the remarks).
                var (day, shift, _) = Associate(builder.First, calendar, rules);
                MoveTo(builder, day.Date, shift, shiftsHeld);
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
            var shift = day.Scheduled;
            if (shift is null)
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
    /// RN-005 after an exit (any <c>ClockOut</c>, also one without its entry): a new entry continues the workday if (a) both belong to the same
    /// scheduled split shift, or (b) the gap is below <c>segment_merge_gap_hours</c> and RN-004 does not give the entry another shift. In both cases the
    /// punches of the segment it opens stay within <c>ClockIn + open_workday_max_hours</c> of the workday, so its <c>W_d</c> never passes that value
    /// (INV-01): see <see cref="KeepsItsExit"/>.
    /// </summary>
    private static bool MayContinue(
        Builder current,
        WorkdayPunch entry,
        List<WorkdayPunch> counted,
        int index,
        WorkdayCalendar calendar,
        WorkdayGroupingRules rules,
        HashSet<LocalDate> takenShifts)
    {
        if (current.LastClockOut is null || !KeepsItsExit(current, entry, counted, index, calendar, rules, takenShifts))
        {
            return false;
        }

        var (day, shift, _) = Associate(entry, calendar, rules);
        if (shift is not null && current.Shift is not null && day.Date == current.Date && current.Shift.Segments.Count > 1)
        {
            return true;
        }

        return entry.At - current.LastClockOut.Value < rules.MergeGap && !IsAnotherShift(current, entry, day, shift, takenShifts);
    }

    /// <summary>
    /// Whether the segment that the entry would open in the workday keeps its punches within <c>ClockIn + open_workday_max_hours</c>, so that its exit
    /// is not left out as the late one. It reads the next punches as <see cref="Group"/> would with the workday open from the entry: a near duplicate
    /// (RN-023) and a second entry before the deadline that RN-004 does not give to another shift (out of sequence by RN-022) stay in the segment; its
    /// exit within the reach closes it; an entry that would open another workday, or the first punch that RN-025 (c) gives to the shift of another
    /// date, ends it without touching it. Any other punch after the reach would leave the segment without its exit.
    /// </summary>
    private static bool KeepsItsExit(
        Builder current,
        WorkdayPunch entry,
        List<WorkdayPunch> counted,
        int index,
        WorkdayCalendar calendar,
        WorkdayGroupingRules rules,
        HashSet<LocalDate> takenShifts)
    {
        var reach = current.ReachWith(entry, rules);
        if (entry.At > reach)
        {
            return false;
        }

        // Each punch read here either stays in the segment or ends the reading, so the one before it is the last one of the workday.
        var deadline = current.DeadlineWith(entry, rules);
        for (var j = index + 1; j < counted.Count; j++)
        {
            var punch = counted[j];
            if (IsNearDuplicate(counted[j - 1], punch, rules))
            {
                continue;
            }

            if (punch.Type == PunchTypeCode.ClockIn)
            {
                if (punch.At >= deadline || BelongsToAnotherShift(current, punch, calendar, rules, takenShifts))
                {
                    return true;
                }
            }
            else if (punch.At > reach)
            {
                return BelongsToAnotherShift(current, punch, calendar, rules, takenShifts);
            }
            else if (punch.Type == PunchTypeCode.ClockOut)
            {
                return true;
            }
        }

        return true;
    }

    /// <summary>
    /// RN-005: the late exit of the open workday is the first <c>ClockOut</c> after <c>ClockIn + open_workday_max_hours</c>, if RN-025 (c) does not give
    /// it to another shift. Any other punch after that instant opens a workday of its own. No date bounds it: the local date depends on the zone, and
    /// the grouping without schedules does not (INV-04).
    /// </summary>
    private static bool IsLateExit(
        Builder current, WorkdayPunch punch, WorkdayCalendar calendar, WorkdayGroupingRules rules, HashSet<LocalDate> takenShifts) =>
        punch.Type == PunchTypeCode.ClockOut && !current.HasLateExit && !BelongsToAnotherShift(current, punch, calendar, rules, takenShifts);

    /// <summary>RN-004 and RN-025 (c) for a punch after the first of the workday: whether they give it another shift (<see cref="IsAnotherShift"/>).</summary>
    private static bool BelongsToAnotherShift(
        Builder current, WorkdayPunch punch, WorkdayCalendar calendar, WorkdayGroupingRules rules, HashSet<LocalDate> takenShifts)
    {
        var (day, shift, _) = Associate(punch, calendar, rules);
        return IsAnotherShift(current, punch, day, shift, takenShifts);
    }

    /// <summary>
    /// "Otro turno" of RN-005 (b): the shift of another date than the workday's. For an entry (RN-004), also the shift of its own date when no workday
    /// took it yet: that entry opens the workday that takes it. Any other punch only looks for the shift that contains it (RN-025 c), so it leaves the
    /// workday only for a shift of another date; the shift of its own date, taken or not, is not another one.
    /// </summary>
    private static bool IsAnotherShift(Builder current, WorkdayPunch punch, CalendarDay day, ScheduledHours? shift, HashSet<LocalDate> takenShifts) =>
        shift is not null && (day.Date != current.Date || (punch.Type == PunchTypeCode.ClockIn && !takenShifts.Contains(day.Date)));

    /// <summary>RN-023: whether the punch has the type of the one before it and comes within <c>duplicate_window_seconds</c> after it.</summary>
    private static bool IsNearDuplicate(WorkdayPunch before, WorkdayPunch punch, WorkdayGroupingRules rules) =>
        punch.Type == before.Type && punch.At - before.At <= rules.DuplicateWindow;

    /// <summary>
    /// The day of the date a correction gave the punch, when it is at most one day from the local date of the punch (so the calendar covers it); null
    /// otherwise (RN-004 decides; see the remarks).
    /// </summary>
    private static CalendarDay? Assigned(WorkdayPunch punch, WorkdayCalendar calendar) =>
        punch.AssignedDate is { } date && IsNear(date, LocalDateOf(punch, calendar)) ? calendar.Find(date) : null;

    /// <summary>The local date of a punch (the <c>d</c> of RN-004).</summary>
    private static LocalDate LocalDateOf(WorkdayPunch punch, WorkdayCalendar calendar) => calendar.At(calendar.DayOf(punch.At)).Date;

    /// <summary>Whether two dates are at most one day apart: the reach of a workday of a date (RN-024).</summary>
    private static bool IsNear(LocalDate date, LocalDate other) => date >= other.PlusDays(-1) && date <= other.PlusDays(1);

    /// <summary>Moves a workday to another date with a shift there, if no workday of that date holds it first; the shift it held is free again.</summary>
    private static void MoveTo(Builder builder, LocalDate date, ScheduledHours? shift, HashSet<LocalDate> shiftsHeld)
    {
        if (builder.Shift is not null)
        {
            shiftsHeld.Remove(builder.Date);
        }

        builder.MoveTo(date, shift is not null && shiftsHeld.Add(date) ? shift : null);
    }

    /// <summary>
    /// The shift of the date a correction gave a workday when the workday may take it by its first punch: it starts before the shift ends (an entry) or
    /// before its end plus <c>missing_clockout_grace_hours</c> (any other type), as RN-004 reads a shift that contains a punch. Whether another workday took
    /// it first is up to the caller.
    /// </summary>
    private static ScheduledHours? ShiftThere(CalendarDay assigned, WorkdayPunch first, WorkdayGroupingRules rules) =>
        assigned.Scheduled is { } shift
        && first.At < (first.Type == PunchTypeCode.ClockIn ? shift.ExpectedEnd : shift.ExpectedEnd + rules.MissingClockOutGrace)
            ? shift
            : null;

    /// <summary>Whether a correction gave the entry a date other than that of the workday (see the remarks of the class).</summary>
    private static bool IsAssignedElsewhere(Builder current, WorkdayPunch entry, WorkdayCalendar calendar) =>
        Assigned(entry, calendar) is { } day && day.Date != current.Date;

    private static Builder Open(
        WorkdayPunch punch, WorkdayCalendar calendar, WorkdayGroupingRules rules, HashSet<LocalDate> takenShifts, List<Builder> builders)
    {
        var (day, shift, zone) = Associate(punch, calendar, rules);
        if (Assigned(punch, calendar) is { } assigned)
        {
            // The date a correction gave it, and the shift of that date it may take; the zone stays that of its own day (RN-003).
            (day, shift) = (assigned, ShiftThere(assigned, punch, rules));
        }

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
        private WorkdayPunch? last;

        public LocalDate Date { get; private set; } = date;

        public DateTimeZone Zone { get; } = zone;

        public ScheduledHours? Shift { get; private set; } = shift;

        public IReadOnlyList<WorkdayPunch> Punches => punches;

        /// <summary>The punch that opened it.</summary>
        public WorkdayPunch First => punches[0];

        public IReadOnlyList<WorkdayPunch> Late => late;

        /// <summary>Whether its late exit already came (RN-005).</summary>
        public bool HasLateExit => late.Exists(static punch => punch.Type == PunchTypeCode.ClockOut);

        /// <summary>Whether its last segment has no exit: RN-022 seen as open or not (a break does not change it).</summary>
        public bool IsOpen { get; private set; }

        /// <summary>Its last exit (RN-005 "tras un ClockOut"): the one that closed its last segment, or one without its entry.</summary>
        public Instant? LastClockOut { get; private set; }

        public void Add(WorkdayPunch punch)
        {
            punches.Add(punch);
            last = punch;
            switch (punch.Type)
            {
                case PunchTypeCode.ClockIn when !IsOpen:
                    firstClockIn ??= punch.At;
                    openSince = punch.At;
                    IsOpen = true;
                    break;
                case PunchTypeCode.ClockOut:
                    // RN-005 "tras un ClockOut": any exit, also one without its entry (RN-025 c).
                    LastClockOut = punch.At;
                    IsOpen = false;
                    break;
            }
        }

        public void AddLate(WorkdayPunch punch)
        {
            late.Add(punch);
            last = punch;
        }

        /// <summary>Moves the workday to another date (that of a correction, or back to RN-004), with the shift it takes there.</summary>
        public void MoveTo(LocalDate assigned, ScheduledHours? shiftThere)
        {
            Date = assigned;
            Shift = shiftThere;
        }

        /// <summary>RN-023: whether the punch is a near duplicate of the last one of the workday.</summary>
        public bool IsNearDuplicate(WorkdayPunch punch, WorkdayGroupingRules rules) => WorkdayGrouping.IsNearDuplicate(last!, punch, rules);

        /// <summary>How far its punches reach: <c>ClockIn + open_workday_max_hours</c>, from its first punch when it has no entry.</summary>
        public Instant Reach(WorkdayGroupingRules rules) => (firstClockIn ?? punches[0].At) + rules.OpenWorkdayMax;

        /// <summary>How far its punches would reach with this entry: from it, when the workday has no entry yet (it began with an exit without one).</summary>
        public Instant ReachWith(WorkdayPunch entry, WorkdayGroupingRules rules) => (firstClockIn ?? entry.At) + rules.OpenWorkdayMax;

        /// <summary>
        /// RN-005: <c>min(scheduled end + missing_clockout_grace_hours, ClockIn + open_workday_max_hours)</c>. A segment that opened at or after the
        /// scheduled end plus the grace (more time after the schedule, continued by RN-005 b) would be past that minimum before it starts, so only
        /// <c>ClockIn + open_workday_max_hours</c> bounds it.
        /// </summary>
        public Instant Deadline(WorkdayGroupingRules rules) => DeadlineOf(openSince, Reach(rules), rules);

        /// <summary>The deadline it would have with its last segment opened by this entry (<see cref="Deadline"/>).</summary>
        public Instant DeadlineWith(WorkdayPunch entry, WorkdayGroupingRules rules) => DeadlineOf(entry.At, ReachWith(entry, rules), rules);

        private Instant DeadlineOf(Instant opened, Instant reach, WorkdayGroupingRules rules)
        {
            if (Shift is null)
            {
                return reach;
            }

            var graceEnd = Shift.ExpectedEnd + rules.MissingClockOutGrace;
            return opened < graceEnd ? Instant.Min(graceEnd, reach) : reach;
        }
    }
}
