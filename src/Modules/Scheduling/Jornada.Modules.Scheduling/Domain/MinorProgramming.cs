using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// The rules of minors over the effective days of one worker when a change programs some of them (BLK-F2-003 part 3i; RN-047, last row; RN-051; art. 177
/// and 178; TST-015, the part of programming): <see cref="MinorScheduleRules.Of"/> over the days programmed, and <see cref="ScheduleActions.Decide"/> over
/// the findings of the days the change governs and of their weeks, which always block (level F).
/// <list type="bullet">
/// <item><c>SUPUESTO</c> 76 of the block: a change is refused only for what it programs, the days it governs (the days of an assignment that wins
/// on them, of a version in force on them, or the day of a change of shift) and the weeks of those days; a finding of another day was already there and is
/// not the change's.</item>
/// <item>A day of a flexible schedule is read as the worker entering at the start of the band and working <c>S_d</c> from it (RN-043, the interval it is
/// classified on, RN-045), with its breaks; its dates reach its latest end (<see cref="FlexibleDay.LatestEnd"/>), so an entry at the end of the band that
/// would end on a Sunday or a day of mandatory rest is found too.</item>
/// </list>
/// </summary>
internal static class MinorProgramming
{
    /// <summary>
    /// What the change programs for a worker that the rules of minors forbid: <see cref="ScheduleDecision.Blocking"/> holds the findings of the days in
    /// <paramref name="governed"/> and of the weeks of those days, and is empty when the change programs nothing forbidden.
    /// </summary>
    /// <param name="dates">The dates of the worker.</param>
    /// <param name="days">
    /// The effective days of the worker with the change, every day of each week of a day it governs and the day after the last one (which a shift of the
    /// last day may reach).
    /// </param>
    /// <param name="governed">The days the change governs.</param>
    /// <param name="periods">The legal values in force over those days (<see cref="MinorScheduleRules.Of"/>).</param>
    public static ScheduleDecision Decide(MinorDates dates, IReadOnlyList<EffectiveDay> days, IReadOnlySet<LocalDate> governed, IReadOnlyList<MinorLimits> periods)
    {
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(governed);
        var findings = MinorScheduleRules.Of(dates, Programmed(days), Holidays(days), periods);
        return ScheduleActions.Decide([.. findings.Where(finding => Governs(finding, governed))], []);
    }

    /// <summary>
    /// The days programmed among <paramref name="days"/> as the rules of minors read them: the scheduled day of a fixed, weekly or rotating day or of a change
    /// of shift, and a day of a flexible schedule as <see cref="Flexible"/> gives it. A free day, a holiday not designated to work and a day without schedule
    /// program nothing (RN-041, RN-044).
    /// </summary>
    /// <param name="days">The effective days.</param>
    public static IReadOnlyList<ScheduledDay> Programmed(IEnumerable<EffectiveDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        return [.. days.Select(static day => day.Scheduled ?? (day.Flexible is { } flexible ? Flexible(flexible) : null)).OfType<ScheduledDay>()];
    }

    /// <summary>The dates among <paramref name="days"/> on which a day of mandatory rest applies (RN-048).</summary>
    /// <param name="days">The effective days.</param>
    public static IReadOnlySet<LocalDate> Holidays(IEnumerable<EffectiveDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        return days.Where(static day => day.IsHoliday).Select(static day => day.Date).ToHashSet();
    }

    /// <summary>
    /// A day of a flexible schedule as a scheduled day: one segment from the start of the band until <c>S_d</c> is worked, without the breaks that do not
    /// count (as <see cref="FlexibleSchedule.Resolve"/> classifies it), its breaks, and its latest end.
    /// </summary>
    /// <param name="day">The day of the flexible schedule.</param>
    public static ScheduledDay Flexible(FlexibleDay day)
    {
        ArgumentNullException.ThrowIfNull(day);
        var worked = IntervalSets.TakeFirst(day.Classified, day.Scheduled);
        var segment = new Interval(day.Band.Start, worked.Count == 0 ? day.Band.Start : worked[^1].End);
        return new ScheduledDay(
            day.Date,
            day.Zone,
            [segment],
            day.Breaks,
            [.. day.Deducted.Where(deducted => deducted.Start < segment.End)],
            worked,
            day.Scheduled,
            false)
        {
            LatestEnd = day.LatestEnd,
        };
    }

    /// <summary>Whether a finding is of a day the change governs, or of the week of one (a weekly finding carries the first day of its week).</summary>
    private static bool Governs(ScheduleWarning finding, IReadOnlySet<LocalDate> governed) =>
        finding.Date is { } date
        && (finding.Code == MinorScheduleRules.MinorWeeklyOvertimeScheduled
            ? governed.Any(day => date <= day && day < date.PlusDays(7))
            : governed.Contains(date));
}
