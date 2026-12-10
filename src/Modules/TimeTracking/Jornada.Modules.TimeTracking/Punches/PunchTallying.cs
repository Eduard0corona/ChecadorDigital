using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The counts of the punches of a date and the presence of a worker on a date (<see cref="ITimeTrackingQueries.CountPunchesByDateAsync"/> and
/// <see cref="ITimeTrackingQueries.GetPresenceAsync"/>; 04 §2.2, MET-005, MET-041; BLK-F1-032 part 32b-2), from the rows the queries read: no database
/// and no clock here.
/// </summary>
internal static class PunchTallying
{
    /// <summary>
    /// How far a local date can reach from its instants in UTC: the offsets of the zones of IANA go from −12 h to +14 h, so every instant of a local date
    /// falls in [its start in UTC − 14 h, the start of the next one in UTC + 12 h).
    /// </summary>
    private static readonly Duration EarliestOffset = Duration.FromHours(14);

    private static readonly Duration LatestOffset = Duration.FromHours(12);

    /// <summary>The counts of every date of <paramref name="punchesByDate"/>, from the punches of the worker found among their ids.</summary>
    /// <param name="punchesByDate">For each date, the ids of its punches as the calculation put them on it.</param>
    /// <param name="found">The punches of the worker in the tenant among those ids, by id; an id missing here counts nowhere.</param>
    public static IReadOnlyDictionary<LocalDate, PunchCounts> ByDate(
        IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate,
        IReadOnlyDictionary<Guid, CountedPunch> found)
    {
        ArgumentNullException.ThrowIfNull(punchesByDate);
        ArgumentNullException.ThrowIfNull(found);
        return punchesByDate.ToDictionary(
            static date => date.Key,
            date => Count(date.Value.Distinct().Select(id => found.GetValueOrDefault(id)).OfType<CountedPunch>()));
    }

    /// <summary>The counts of <paramref name="punches"/> by their status in force, their initial status and whether a correction added them.</summary>
    /// <param name="punches">The punches of a date.</param>
    public static PunchCounts Count(IEnumerable<CountedPunch> punches)
    {
        ArgumentNullException.ThrowIfNull(punches);
        int total = 0, valid = 0, underReview = 0, initialUnderReview = 0, invalidated = 0, byCorrection = 0;
        foreach (var punch in punches)
        {
            total++;
            switch (punch.Status)
            {
                case PunchStatus.Valid:
                    valid++;
                    break;
                case PunchStatus.UnderReview:
                    underReview++;
                    break;
                case PunchStatus.Invalidated:
                    invalidated++;
                    break;
                default:
                    throw new InvalidOperationException($"A status of a punch that 06 does not have: {punch.Status}.");
            }

            initialUnderReview += punch.InitialStatus == PunchStatus.UnderReview ? 1 : 0;
            byCorrection += punch.ByCorrection ? 1 : 0;
        }

        return new PunchCounts(total, valid, underReview, initialUnderReview, invalidated, byCorrection);
    }

    /// <summary>The instants whose time in force can fall on <paramref name="date"/> in some zone: what the presence reads before it looks at the zones.</summary>
    /// <param name="date">The date.</param>
    public static Interval Window(LocalDate date)
    {
        var start = date.AtMidnight().InUtc().ToInstant();
        var end = date.PlusDays(1).AtMidnight().InUtc().ToInstant();
        return new Interval(start - EarliestOffset, end + LatestOffset);
    }

    /// <summary>
    /// The presence of each of <paramref name="employees"/> on <paramref name="date"/>: the stored state of work, <c>Off</c> once the open workday closed
    /// without its exit by <paramref name="asOf"/> (RN-005, the same rule as the next punch, <see cref="OpenWorkday.Arrival"/>); the first <c>ClockIn</c>
    /// that is not invalidated (RN-020) and the punches "en revisión" whose time in force falls on the date in the reference zone of each punch.
    /// </summary>
    /// <param name="employees">The workers; an id repeated counts once.</param>
    /// <param name="states">The stored states of work of those of them that have one.</param>
    /// <param name="punches">Their punches near the date (<see cref="Window"/>), in any order.</param>
    /// <param name="date">The date.</param>
    /// <param name="asOf">The moment of the state of work.</param>
    /// <returns>One presence for each distinct worker, in the order of their ids.</returns>
    public static IReadOnlyList<EmployeePresence> Presence(
        IEnumerable<EmployeeId> employees,
        IEnumerable<StoredWorkState> states,
        IEnumerable<DayPunch> punches,
        LocalDate date,
        Instant asOf)
    {
        ArgumentNullException.ThrowIfNull(employees);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(punches);
        var stored = states.ToDictionary(static state => state.Employee);
        var ofDate = punches.Where(punch => punch.At.InZone(JornadaTzdb.Provider[punch.ReferenceTimeZone]).Date == date).ToLookup(static punch => punch.Employee);
        return
        [
            .. employees.Distinct().OrderBy(static employee => employee.Value).Select(employee =>
            {
                var state = stored.TryGetValue(employee, out var row) ? OpenWorkday.Arrival(row.State, row.ExpiresAt, asOf) : WorkState.Off;
                var mine = ofDate[employee].ToList();
                var firstClockIn = mine
                    .Where(static punch => punch.Type == PunchType.ClockIn && punch.Status != PunchStatus.Invalidated)
                    .Select(static punch => (Instant?)punch.At)
                    .Min();
                return new EmployeePresence(employee, CodeOf(state), firstClockIn, mine.Count(static punch => punch.Status == PunchStatus.UnderReview));
            }),
        ];
    }

    private static LiveWorkStateCode CodeOf(WorkState state) => state switch
    {
        WorkState.Off => LiveWorkStateCode.Off,
        WorkState.Working => LiveWorkStateCode.Working,
        WorkState.OnBreak => LiveWorkStateCode.OnBreak,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "A state of work that RN-022 does not have."),
    };
}

/// <summary>A punch as the counts read it.</summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Status">Its status in force (06 ENT-PunchView <c>CurrentStatus</c>).</param>
/// <param name="InitialStatus">The status it entered with (06 ENT-Punch <c>InitialStatus</c>, RN-144).</param>
/// <param name="ByCorrection">Whether an accepted <c>AddPunch</c> created it (06 ENT-Punch <c>CorrectionId</c>).</param>
internal sealed record CountedPunch(Guid PunchId, PunchStatus Status, PunchStatus InitialStatus, bool ByCorrection);

/// <summary>The state of work of a worker as the punch path stored it (06 ENT-EmployeePunchState).</summary>
/// <param name="Employee">The worker.</param>
/// <param name="State">Where the sequence stands after their last punch (RN-022).</param>
/// <param name="ExpiresAt">When their open workday closes without its exit (RN-005); null when they are <c>Off</c>.</param>
internal sealed record StoredWorkState(EmployeeId Employee, WorkState State, Instant? ExpiresAt);

/// <summary>A punch near a date as the presence reads it.</summary>
/// <param name="Employee">Its worker.</param>
/// <param name="Type">Its type in force.</param>
/// <param name="At">Its time in force.</param>
/// <param name="Status">Its status in force.</param>
/// <param name="ReferenceTimeZone">The IANA reference zone of its workday (Z7): the zone of its date.</param>
internal sealed record DayPunch(EmployeeId Employee, PunchType Type, Instant At, PunchStatus Status, string ReferenceTimeZone);
