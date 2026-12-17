using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Dashboards;

/// <summary>The live state of work of a person (RN-022), as TimeTracking keeps it.</summary>
internal enum LiveWorkState
{
    /// <summary>Outside a segment: not in yet, or already out.</summary>
    Off,

    /// <summary>In a segment.</summary>
    Working,

    /// <summary>In a break of a segment.</summary>
    OnBreak,
}

/// <summary>
/// The state of a person on the board of today (MET-005, UX-050). "Sin registrar", never "Falta": whether a day without punches is an absence is
/// decided by BLK-F2-010 (RN-124), not by a board (S3).
/// </summary>
internal enum PresenceState
{
    /// <summary>"Sin registrar": scheduled, past the start plus the tolerance, without a <c>ClockIn</c>.</summary>
    NotRegistered,

    /// <summary>"Por llegar": scheduled, without a <c>ClockIn</c>, still within the start plus the tolerance or without a fixed start.</summary>
    Pending,

    /// <summary>"Trabajando".</summary>
    Working,

    /// <summary>"En pausa".</summary>
    OnBreak,

    /// <summary>"Salió": in today and out now.</summary>
    Finished,

    /// <summary>"No programado hoy": not scheduled today and not in.</summary>
    NotScheduled,
}

/// <summary>What the board knows of a person today (MET-005): the fact of today and the live state of TimeTracking. No name: the list adds it.</summary>
/// <param name="Employee">The person.</param>
/// <param name="Scheduled">Whether the day is in <c>PROG</c> (<see cref="MetricSets.InProg"/> of the row of today).</param>
/// <param name="ExpectedStart">The expected start of today (for a flexible day, <c>LateRef</c>: RN-060); null without a schedule.</param>
/// <param name="RegistrationGrace">
/// <c>grace_in_minutes ?? reminder_in_minutes</c> (MET-005) of the policies of the person: never a constant (S21).
/// </param>
/// <param name="State">The live state of work.</param>
/// <param name="FirstClockIn">The first <c>ClockIn</c> in force of today; null without one.</param>
/// <param name="WorkMode">The work mode of today; null without the source.</param>
/// <param name="PunchesUnderReview">The punches of today "en revisión"; null without the source.</param>
internal sealed record PresenceInput(
    EmployeeId Employee,
    bool Scheduled,
    Instant? ExpectedStart,
    Duration RegistrationGrace,
    LiveWorkState State,
    Instant? FirstClockIn,
    WorkMode? WorkMode,
    int? PunchesUnderReview);

/// <summary>A person of the list of today with their state.</summary>
internal sealed record PresenceEntry(PresenceInput Person, PresenceState State);

/// <summary>
/// The counters of the board of today (MET-005). A counter whose source block does not exist yet is null, never 0 (S2): the UI hides its tile.
/// </summary>
/// <param name="Scheduled">"Programados": <c>|PROG_hoy|</c>.</param>
/// <param name="Present">"Presentes": working or on a break, scheduled or not (without a schedule they stay out of the rate).</param>
/// <param name="Working">Of them, working.</param>
/// <param name="OnBreak">Of them, on a break.</param>
/// <param name="NotRegistered">"Sin registrar".</param>
/// <param name="Remote">"Remotos": scheduled today or present, in telework; null when one of them lacks the mode.</param>
/// <param name="UnderReview">"En revisión": people with a punch of today "en revisión"; null when one of them lacks the count.</param>
/// <param name="Late">"Con retardo": null until the lateness of BLK-F2-005.</param>
/// <param name="LateNoticePending">"Avisaron que llegan tarde": null until the notices of BLK-F2-005.</param>
/// <param name="JustifiedAbsent">"Ausentes justificados": null until the absences of BLK-F2-010.</param>
/// <param name="OnTrip">"De viaje": null until the trips of BLK-F2-006.</param>
/// <param name="Alerts">"Alertas": null until the alerts of overtime of BLK-F2-011.</param>
/// <param name="PresenceRate">
/// <c>TasaPresencia = Presentes / |PROG_hoy \ AusentesJustificados|</c>, with the present of <c>PROG_hoy</c> only; without absences yet the justified
/// absent are none (S3).
/// </param>
internal sealed record PresenceCounters(
    int Scheduled,
    int Present,
    int Working,
    int OnBreak,
    int NotRegistered,
    int? Remote,
    int? UnderReview,
    int? Late,
    int? LateNoticePending,
    int? JustifiedAbsent,
    int? OnTrip,
    int? Alerts,
    MetricValue PresenceRate);

/// <summary>
/// The board of today (MET-005, UX-050, REP-003): the state of each person, the order of the list by urgency and the counters. Pure: the caller gives the
/// instant and the people of its scope, already filtered by the shift if one was chosen (the turn of 22:00 is evaluated on its <c>WorkdayDate</c>).
/// </summary>
internal static class PresenceClassifier
{
    /// <summary>The state of <paramref name="person"/> at <paramref name="now"/>.</summary>
    public static PresenceState Classify(PresenceInput person, Instant now)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentOutOfRangeException.ThrowIfLessThan(person.RegistrationGrace, Duration.Zero);

        return person.State switch
        {
            LiveWorkState.Working => PresenceState.Working,
            LiveWorkState.OnBreak => PresenceState.OnBreak,
            _ when person.FirstClockIn is not null => PresenceState.Finished,
            _ when !person.Scheduled => PresenceState.NotScheduled,
            _ when person.ExpectedStart is { } start && now > start + person.RegistrationGrace => PresenceState.NotRegistered,
            _ => PresenceState.Pending,
        };
    }

    /// <summary>
    /// The list by urgency (UX-050: "sin registrar → aviso pendiente → retardo → resto"; notices and lateness arrive with BLK-F2-005). SUPUESTO: the rest
    /// goes pending, working, on a break, out and not scheduled; within a state, by expected start (without one, last) and then by person, so the order
    /// never depends on the order of the input.
    /// </summary>
    public static IReadOnlyList<PresenceEntry> Order(IEnumerable<PresenceInput> people, Instant now)
    {
        ArgumentNullException.ThrowIfNull(people);
        return
        [
            .. people
                .Select(person => new PresenceEntry(person, Classify(person, now)))
                .OrderBy(static entry => (int)entry.State)
                .ThenBy(static entry => entry.Person.ExpectedStart is null)
                .ThenBy(static entry => entry.Person.ExpectedStart)
                .ThenBy(static entry => entry.Person.Employee.Value),
        ];
    }

    /// <summary>The counters of <paramref name="people"/> at <paramref name="now"/>.</summary>
    /// <param name="people">The people of the scope.</param>
    /// <param name="now">The instant of the board.</param>
    /// <param name="shiftChosen">
    /// Whether the caller chose a shift: then <c>PROG_hoy</c> is every scheduled person of it; if not, the scheduled whose start already came (or without a
    /// fixed start), as MET-005 says.
    /// </param>
    public static PresenceCounters Count(IEnumerable<PresenceInput> people, Instant now, bool shiftChosen)
    {
        ArgumentNullException.ThrowIfNull(people);

        var entries = people.Select(person => new PresenceEntry(person, Classify(person, now))).ToList();
        var scheduled = entries.FindAll(entry =>
            entry.Person.Scheduled && (shiftChosen || entry.Person.ExpectedStart is not { } start || start <= now));
        var present = entries.FindAll(static entry => entry.State is PresenceState.Working or PresenceState.OnBreak);
        var relevant = scheduled.Union(present).ToList();
        var scheduledSet = scheduled.ToHashSet();

        int? remote = relevant.Exists(static entry => entry.Person.WorkMode is null)
            ? null
            : relevant.Count(static entry => entry.Person.WorkMode == WorkMode.Remote);
        int? underReview = entries.Exists(static entry => entry.Person.PunchesUnderReview is null)
            ? null
            : entries.Count(static entry => entry.Person.PunchesUnderReview > 0);

        return new PresenceCounters(
            Scheduled: scheduled.Count,
            Present: present.Count,
            Working: present.Count(static entry => entry.State == PresenceState.Working),
            OnBreak: present.Count(static entry => entry.State == PresenceState.OnBreak),
            NotRegistered: entries.Count(static entry => entry.State == PresenceState.NotRegistered),
            Remote: remote,
            UnderReview: underReview,
            Late: null,
            LateNoticePending: null,
            JustifiedAbsent: null,
            OnTrip: null,
            Alerts: null,
            PresenceRate: MetricValue.Rate(present.Count(scheduledSet.Contains), scheduled.Count));
    }
}
