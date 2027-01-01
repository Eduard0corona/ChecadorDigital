using NodaTime;
using NodaTime.TimeZones;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>How the window of an escalation is counted (RN-203 "Reloj").</summary>
internal enum EscalationClock
{
    /// <summary>Every hour counts ("reloj natural").</summary>
    Natural,

    /// <summary>Only the business hours of the approver count ("laborable").</summary>
    Business,
}

/// <summary>
/// The two forms of <c>EscalationJson</c> (06 ENT-ApprovalRoute <c>mode</c>; resolution of the owner of 22-dec-2026 on <c>PA-F2-004-50</c>): an escalation
/// with a positive window, or the notice without escalation of <c>MedicalLeave</c>.
/// </summary>
internal enum EscalationMode
{
    /// <summary>A positive window, and destinations to notify when it runs out (RN-203).</summary>
    Escalation,

    /// <summary>
    /// A notice to HR of the scope when the step opens (02 §5.3), with no window: nothing is due and nothing escalates. Only for <c>MedicalLeave</c>, the
    /// one kind without a row in RN-203; where it is allowed is decided by the validation of the route (<c>RouteRules</c>), not here.
    /// </summary>
    NoticeOnly,
}

/// <summary>
/// How the steps of a route escalate when nobody decides them (RN-203, RF-NOT-006; 06 ENT-ApprovalRoute <c>EscalationJson</c>): the window, its clock, the
/// lead before the requested start of a permission, and the destination of each escalation in order. Every number comes from the route; none lives here.
/// </summary>
internal sealed record EscalationRule
{
    /// <summary>A rule of escalation.</summary>
    /// <param name="window">The time without a decision before each escalation ("Plazo").</param>
    /// <param name="clock">How it counts.</param>
    /// <param name="destinations">Who each escalation adds, in order ("Destino 1 → 2"); none for a route that never escalates.</param>
    /// <param name="leadBeforeStart">
    /// For a permission, how long before its requested start it escalates at the latest (RN-203: <c>min(creación + 2 h, inicio solicitado − 60 min)</c>);
    /// null otherwise.
    /// </param>
    /// <exception cref="ArgumentException">A window that is not positive, or a negative lead.</exception>
    public EscalationRule(Duration window, EscalationClock clock, IReadOnlyList<ApproverSpec> destinations, Duration? leadBeforeStart = null)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        if (window <= Duration.Zero || leadBeforeStart < Duration.Zero || !Enum.IsDefined(clock) || destinations.Any(static destination => destination is null))
        {
            throw new ArgumentException("An escalation waits a positive time with a known clock, and its lead is not negative.", nameof(window));
        }

        Mode = EscalationMode.Escalation;
        Window = window;
        Clock = clock;
        Destinations = destinations;
        LeadBeforeStart = leadBeforeStart;
    }

    private EscalationRule(ApproverSpec notify)
    {
        Mode = EscalationMode.NoticeOnly;
        Notify = notify;
        Destinations = [];
    }

    /// <summary>The notice without escalation (06 <c>{"mode":"NoticeOnly","notify":"HrOfScope"}</c>): no window, no clock, no destination and no lead.</summary>
    /// <param name="notify">Who the notice goes to when the step opens.</param>
    public static EscalationRule NoticeOnly(ApproverSpec notify)
    {
        ArgumentNullException.ThrowIfNull(notify);
        return new EscalationRule(notify);
    }

    /// <summary>Which of the two forms it is.</summary>
    public EscalationMode Mode { get; }

    /// <summary>Who the notice of a <see cref="EscalationMode.NoticeOnly"/> rule goes to; null for an escalation.</summary>
    public ApproverSpec? Notify { get; }

    /// <summary>The time without a decision before each escalation; zero for a notice, which has none.</summary>
    public Duration Window { get; }

    /// <summary>How it counts.</summary>
    public EscalationClock Clock { get; }

    /// <summary>Who each escalation adds, in order.</summary>
    public IReadOnlyList<ApproverSpec> Destinations { get; }

    /// <summary>How long before the requested start it escalates at the latest; null when the subject has no start.</summary>
    public Duration? LeadBeforeStart { get; }

    /// <summary>
    /// When a step escalates if nobody decides it since <paramref name="since"/>; null when the business hours run out first, or for a notice, which is
    /// never due.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> the next escalation counts the window again from the previous one, in the hours of whoever the step now waits for. With a lead,
    /// the step escalates at the latest that long before the start, and never before <paramref name="since"/>: a permission asked for less than the lead
    /// before its start escalates when it is asked, and its second escalation, if any, at once after the first.
    /// </remarks>
    /// <param name="since">When the step opened, or escalated the last time.</param>
    /// <param name="businessHours">The business hours of the approver, ascending, from <paramref name="since"/> on; only read by the business clock.</param>
    /// <param name="requestedStart">The requested start of a permission; required when the rule has a lead.</param>
    /// <exception cref="ArgumentException">A rule with a lead and no start.</exception>
    public Instant? DueAfter(Instant since, IEnumerable<Interval> businessHours, Instant? requestedStart = null)
    {
        ArgumentNullException.ThrowIfNull(businessHours);
        if (Mode == EscalationMode.NoticeOnly)
        {
            // A notice is never due (06: ApprovalStep.DueAtUtc null).
            return null;
        }

        var due = Clock == EscalationClock.Natural ? since + Window : BusinessTime.Advance(since, Window, businessHours);
        if (LeadBeforeStart is not { } lead || due is not { } at)
        {
            return due;
        }

        if (requestedStart is not { } start)
        {
            throw new ArgumentException("A rule with a lead needs the requested start.", nameof(requestedStart));
        }

        return Instant.Max(since, Instant.Min(at, start - lead));
    }
}

/// <summary>One stretch of business hours on a day, in local time (<c>09:00</c>–<c>18:00</c>).</summary>
/// <param name="Start">When it starts.</param>
/// <param name="End">When it ends, later the same day.</param>
internal readonly record struct BusinessHoursRange(LocalTime Start, LocalTime End);

/// <summary>
/// A week of business hours in an IANA zone, without the holidays of the work site (RN-203: the schedule of the approver in their zone or, without one,
/// Monday to Friday 09:00–18:00 without the holidays of their work site, <c>SUPUESTO</c> S-18). The days, the hours and the holidays come from the caller.
/// </summary>
/// <remarks>
/// Each stretch becomes an interval of instants in the zone: a local time skipped by a change of offset moves forward by the gap, and one repeated takes
/// the earlier offset (<see cref="Resolvers.LenientResolver"/>), so a stretch over a change counts the real hours it has.
/// </remarks>
internal sealed class WeeklyBusinessHours
{
    private readonly DateTimeZone zone;
    private readonly IReadOnlyDictionary<IsoDayOfWeek, IReadOnlyList<BusinessHoursRange>> week;
    private readonly IReadOnlySet<LocalDate> holidays;

    /// <summary>The business hours of each day of the week, in <paramref name="zone"/>, but on <paramref name="holidays"/>.</summary>
    /// <exception cref="ArgumentException">A week without hours, or a day whose stretches are empty, overlap or are out of order.</exception>
    public WeeklyBusinessHours(DateTimeZone zone, IReadOnlyDictionary<IsoDayOfWeek, IReadOnlyList<BusinessHoursRange>> week, IReadOnlySet<LocalDate> holidays)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(holidays);
        if (!week.Values.Any(static ranges => ranges.Count > 0) || week.Values.Any(static ranges => !Ordered(ranges)))
        {
            throw new ArgumentException("A week of business hours has some hours, and each day has its stretches in order without overlapping.", nameof(week));
        }

        this.zone = zone;
        this.week = week;
        this.holidays = holidays;
    }

    /// <summary>The business hours from <paramref name="from"/> on, ascending, without end.</summary>
    public IEnumerable<Interval> From(Instant from)
    {
        for (var date = from.InZone(zone).Date; ; date = date.PlusDays(1))
        {
            foreach (var interval in On(date))
            {
                if (interval.End > from)
                {
                    yield return interval;
                }
            }
        }
    }

    /// <summary>The business hours of <paramref name="date"/> in the zone, in order; none on a holiday or a day of the week without hours.</summary>
    public IEnumerable<Interval> On(LocalDate date)
    {
        if (holidays.Contains(date) || !week.TryGetValue(date.DayOfWeek, out var ranges))
        {
            yield break;
        }

        foreach (var range in ranges)
        {
            yield return new Interval(At(date + range.Start), At(date + range.End));
        }
    }

    private Instant At(LocalDateTime local) => zone.ResolveLocal(local, Resolvers.LenientResolver).ToInstant();

    private static bool Ordered(IReadOnlyList<BusinessHoursRange> ranges) =>
        ranges.Select((range, index) => range.Start < range.End && (index == 0 || ranges[index - 1].End <= range.Start)).All(static ok => ok);
}

/// <summary>Business time (RN-203 "horas laborables"): time that counts only inside business hours.</summary>
internal static class BusinessTime
{
    /// <summary>
    /// The instant when <paramref name="amount"/> of business time has passed since <paramref name="from"/>: it counts only inside
    /// <paramref name="hours"/>, so a step opened out of hours starts to count when the next stretch starts, and the instant always falls inside a
    /// stretch or at its end. Null when the hours end before.
    /// </summary>
    /// <param name="from">When it starts to count.</param>
    /// <param name="amount">How much business time.</param>
    /// <param name="hours">The business hours, ascending and without overlapping.</param>
    /// <exception cref="ArgumentException">Hours out of order.</exception>
    public static Instant? Advance(Instant from, Duration amount, IEnumerable<Interval> hours)
    {
        ArgumentNullException.ThrowIfNull(hours);
        var left = amount;
        Instant? previousEnd = null;
        foreach (var interval in hours)
        {
            if (interval.Start < previousEnd || interval.End < interval.Start)
            {
                throw new ArgumentException("Business hours come in order, without overlapping.", nameof(hours));
            }

            previousEnd = interval.End;
            if (interval.End <= from)
            {
                continue;
            }

            var start = Instant.Max(interval.Start, from);
            if (interval.End - start >= left)
            {
                return start + left;
            }

            left -= interval.End - start;
        }

        return null;
    }
}

/// <summary>A pending step as its escalation sees it (06 ENT-ApprovalStep <c>Status</c>, <c>DueAtUtc</c>, <c>EscalationLevel</c>; ENT-ApprovalEscalation).</summary>
/// <param name="Status">Its status.</param>
/// <param name="DueAt">When it escalates next.</param>
/// <param name="Assignment">Who it waits for.</param>
/// <param name="EscalationLevel">How many destinations of the rule it went through (06 <c>EscalationLevel</c>).</param>
/// <param name="EscalatedTo">Who its escalations added, in order.</param>
internal sealed record EscalationState(StepStatus Status, Instant DueAt, Assignment Assignment, byte EscalationLevel, IReadOnlyList<Assignment> EscalatedTo);

/// <summary>What the escalation of a step decides.</summary>
internal enum EscalationVerdict
{
    /// <summary>The step was decided, cancelled or superseded: nothing escalates (RN-203: the first decision wins).</summary>
    NotPending,

    /// <summary>Its time has not run out.</summary>
    NotDue,

    /// <summary>It escalates to <see cref="EscalationOutcome.To"/>.</summary>
    Escalate,

    /// <summary>No destination is left that adds someone: it keeps waiting for the approvers it has.</summary>
    NoDestinationLeft,
}

/// <summary>What the escalation of a step decides, and to whom it goes.</summary>
/// <param name="Verdict">What it decides.</param>
/// <param name="To">Who the escalation adds; null unless it escalates.</param>
/// <param name="Level">The escalation level of the step after it (06 <c>EscalationLevel</c>).</param>
/// <param name="NextDueAt">When it escalates again; null when no destination is left.</param>
internal sealed record EscalationOutcome(EscalationVerdict Verdict, Assignment? To, byte Level, Instant? NextDueAt);

/// <summary>
/// The escalation of a pending step (RN-203, RF-NOT-006; what <c>EscalateRequestJob</c> computes). It never decides: the step stays pending, the approver it
/// had may still decide it and the escalation only adds who else may (D14: "sin aceptación tácita"). Pure: the caller gives the instant and the hours.
/// </summary>
internal static class ApprovalEscalations
{
    /// <summary>Whether the step escalates at <paramref name="now"/>, to whom, and when it escalates again.</summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> a destination that adds nobody (the approver the step already has, or one it already escalated to, such as HR for a worker without a
    /// manager) is skipped for the next one. The destination is resolved as a level is, so it never goes to the worker or the requester (RN-201) nor,
    /// with <c>require_distinct_approvers</c>, to whoever decided an earlier level: it goes up the chain past them.
    /// </remarks>
    /// <param name="step">The step.</param>
    /// <param name="rule">The escalation of its frozen route.</param>
    /// <param name="now">The instant the job runs.</param>
    /// <param name="context">The worker, the requester, the chart and the policy of its subject.</param>
    /// <param name="earlierDeciders">Who decided the earlier levels of its route.</param>
    /// <param name="businessHoursOf">The business hours of a destination from an instant on, ascending.</param>
    /// <param name="requestedStart">The requested start of a permission; null for other subjects.</param>
    public static EscalationOutcome Evaluate(
        EscalationState step,
        EscalationRule rule,
        Instant now,
        RouteContext context,
        IEnumerable<Party> earlierDeciders,
        Func<Assignment, Instant, IEnumerable<Interval>> businessHoursOf,
        Instant? requestedStart = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(earlierDeciders);
        ArgumentNullException.ThrowIfNull(businessHoursOf);
        if (step.Status != StepStatus.Pending)
        {
            return new EscalationOutcome(EscalationVerdict.NotPending, null, step.EscalationLevel, null);
        }

        if (now < step.DueAt)
        {
            return new EscalationOutcome(EscalationVerdict.NotDue, null, step.EscalationLevel, step.DueAt);
        }

        List<Party> taken = [.. earlierDeciders];
        for (var index = step.EscalationLevel; index < rule.Destinations.Count; index++)
        {
            var to = ApprovalRoutes.Resolve(rule.Destinations[index], context, taken);
            if (to.IsSameAs(step.Assignment) || step.EscalatedTo.Any(earlier => earlier.IsSameAs(to)))
            {
                continue;
            }

            var level = (byte)(index + 1);
            var next = level < rule.Destinations.Count ? rule.DueAfter(step.DueAt, businessHoursOf(to, step.DueAt), requestedStart) : null;
            return new EscalationOutcome(EscalationVerdict.Escalate, to, level, next);
        }

        return new EscalationOutcome(EscalationVerdict.NoDestinationLeft, null, step.EscalationLevel, null);
    }
}
