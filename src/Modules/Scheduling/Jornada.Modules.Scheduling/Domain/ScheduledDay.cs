using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// A day of a schedule on a date and in a reference zone (the outputs of RN-040 for a <see cref="DayKind.Workday"/>): its segments and the breaks that do
/// not count as instants (RN-003), what remains between them and <c>S_d</c>, its length in real time.
/// </summary>
/// <param name="Date">The date of the day (the date of its first segment).</param>
/// <param name="Zone">The reference zone.</param>
/// <param name="Segments">The scheduled segments, in order.</param>
/// <param name="Breaks">The breaks of the day in the order of the definition, with their windows as instants (RN-003, RN-026).</param>
/// <param name="DeductedBreaks">The parts of the segments taken by the breaks that do not count, in order.</param>
/// <param name="Effective">The segments minus those breaks: the intervals RN-045 classifies.</param>
/// <param name="Scheduled"><c>S_d</c> = Σ segments − breaks that do not count, in real time (differences of UTC instants).</param>
/// <param name="Continuous">Whether the day is a continuous shift (art. 63, <c>ContinuousShift</c>).</param>
internal sealed record ScheduledDay(
    LocalDate Date,
    DateTimeZone Zone,
    IReadOnlyList<Interval> Segments,
    IReadOnlyList<ScheduledBreakOfDay> Breaks,
    IReadOnlyList<Interval> DeductedBreaks,
    IReadOnlyList<Interval> Effective,
    Duration Scheduled,
    bool Continuous)
{
    /// <summary><c>ExpectedStart</c>: the start of the first segment.</summary>
    public Instant ExpectedStart => Segments[0].Start;

    /// <summary><c>ExpectedEnd</c>: the end of the last segment.</summary>
    public Instant ExpectedEnd => Segments[^1].End;

    /// <summary>
    /// The latest instant the work of the day may end when it is later than <see cref="ExpectedEnd"/>: a day of a flexible schedule whose entry may come
    /// at the end of its band (<see cref="FlexibleDay.LatestEnd"/>, BLK-F2-003 part 3i); null otherwise. The rules of minors look at the dates up to it
    /// (<see cref="MinorScheduleRules.Of"/>).
    /// </summary>
    public Instant? LatestEnd { get; init; }

    /// <summary>The classification of the scheduled day (RN-045) with the parameters of the catalog in force on its date.</summary>
    public WorkdayClassification Classify(NightWindow night, Duration mixedNightThreshold) =>
        WorkdayClassifier.Classify(Effective, Zone, night, mixedNightThreshold);
}
