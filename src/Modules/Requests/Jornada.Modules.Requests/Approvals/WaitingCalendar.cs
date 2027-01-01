using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Scheduling.Contracts.Approvers;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>Whether the business hours of whoever a step waits for are proved (<see cref="WaitingCalendar.ReadAsync"/>).</summary>
internal enum WaitingStatus
{
    /// <summary>Not proved: no hours, no fallback and no due date (<c>SUPUESTO</c> 261). The step stays pending and is read again on the next run.</summary>
    Unknown,

    /// <summary>Proved, with the hours that were read.</summary>
    Known,
}

/// <summary>
/// The business hours of whoever a step waits for, as <see cref="WaitingCalendar.ReadAsync"/> read them: the union of the hours of each day, in order,
/// without overlapping (contiguous days merged), or <see cref="Unknown"/> without any.
/// </summary>
internal sealed class WaitingHours
{
    private readonly Assignment? waitingFor;

    private WaitingHours(Assignment? waitingFor, WaitingStatus status, IReadOnlyList<Interval> hours)
    {
        this.waitingFor = waitingFor;
        Status = status;
        Hours = hours;
    }

    /// <summary>The answer that proves nothing: no hours.</summary>
    public static WaitingHours Unknown { get; } = new(null, WaitingStatus.Unknown, []);

    /// <summary>Whether they are proved.</summary>
    public WaitingStatus Status { get; }

    /// <summary>The hours read, ascending and without overlapping; empty when unknown.</summary>
    public IReadOnlyList<Interval> Hours { get; }

    /// <summary>The proved hours of <paramref name="waitingFor"/>.</summary>
    /// <param name="waitingFor">Who the step waits for.</param>
    /// <param name="hours">Their hours, ascending and without overlapping.</param>
    public static WaitingHours Known(Assignment waitingFor, IReadOnlyList<Interval> hours)
    {
        ArgumentNullException.ThrowIfNull(waitingFor);
        ArgumentNullException.ThrowIfNull(hours);
        return new WaitingHours(waitingFor, WaitingStatus.Known, hours);
    }

    /// <summary>
    /// The function <c>businessHoursOf</c> of <see cref="ApprovalEscalations.Evaluate"/> (and the hours of <see cref="EscalationRule.DueAfter"/>): the hours
    /// of the assignment they were read for from an instant on. <see cref="ApprovalEscalations.Evaluate"/> is pure, so whoever escalates (4j-4) learns the
    /// destination first, reads its hours and evaluates again; asking for someone else is a mistake of the caller, never someone else's hours.
    /// </summary>
    /// <exception cref="InvalidOperationException">Unknown hours: nothing is due on them.</exception>
    public Func<Assignment, Instant, IEnumerable<Interval>> BusinessHoursOf()
    {
        if (waitingFor is not { } expected)
        {
            throw new InvalidOperationException("Unknown business hours fix no due date (SUPUESTO 261).");
        }

        return (assignment, from) => assignment.IsSameAs(expected)
            ? Hours.Where(interval => interval.End > from)
            : throw new InvalidOperationException("These business hours were read for someone else.");
    }
}

/// <summary>Why the hours of whoever a step waits for are unknown: the bounded reason of <c>EventId</c> 1919 (never an id).</summary>
internal enum WaitingGap
{
    /// <summary><see cref="IApproverCalendar"/> said <see cref="ApproverCalendarStatus.Unknown"/>: no worker of the tenant, or placements that do not agree.</summary>
    NotProved,

    /// <summary>
    /// The reading does not agree: days that are not one per date of the range, a day without hours of its own in a zone that is not of tzdb, or a day
    /// <see cref="ApproverDayKind.Unscheduled"/> on which Organization does not place the approver.
    /// </summary>
    NotCoherent,
}

/// <summary>
/// The calendar of whoever a step waits for (03 RN-203 "Calendario de quien espera"; BLK-F2-004 part 4j-2, with the technical resolution of
/// <c>PA-F2-004-75</c>, option (a) bounded): the business hours that count the window of an escalation, read in stretches of days.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An approver with an employee record: their calendar (<see cref="IApproverCalendar"/>, RN-203). A day <see cref="ApproverDayKind.Working"/> counts its
/// hours; <see cref="ApproverDayKind.Off"/> and <see cref="ApproverDayKind.Holiday"/> count none and never take the fallback; a day
/// <see cref="ApproverDayKind.Unscheduled"/> takes <c>Approval.fallback_business_hours</c> resolved for the approver (RN-220, never the worker of the
/// subject), in their zone of that day and with their holidays (RN-048, already in their calendar); a day <see cref="ApproverDayKind.NotPlaced"/>, an
/// absence that is proved, takes the fallback of the level <c>Tenant</c> in <c>Tenant.DefaultTimeZone</c> with only the national holidays.</item>
/// <item>HR of the scope as a group, or an approver without a record (a user only): the fallback of the level <c>Tenant</c> in <c>Tenant.DefaultTimeZone</c>
/// with only the national holidays (<c>PA-F2-004-45</c>, <c>PA-F2-004-49</c>): the same for the same group, whatever the requester.</item>
/// <item>An answer <see cref="ApproverCalendarStatus.Unknown"/>, or a reading that does not agree, is <see cref="WaitingHours.Unknown"/>: never the fallback
/// nor a due date (<c>SUPUESTO</c> 260 and 261), with a bounded warning without ids (D26).</item>
/// <item>The fallback is only the clock: it never gives authority, which is checked again when a step is decided (RN-201, D63, A-2).</item>
/// </list>
/// Read only, in the tenant of the scope. Nothing calls it yet (<c>SUPUESTO</c> 259): the due date of 4j-3 and the job of 4j-4 will.
/// </remarks>
internal sealed partial class WaitingCalendar(
    IApproverCalendar approvers,
    IFallbackBusinessHours fallbacks,
    ILegalParameters legal,
    TenantCalendar tenant,
    ILogger<WaitingCalendar> logger)
{
    /// <summary>How many days one reading of the calendar of the approver takes (<c>SUPUESTO</c> 264).</summary>
    public const int DaysPerStretch = 31;

    /// <summary>The most days read for one window: beyond them the hours run out and nothing is due (<c>SUPUESTO</c> 264).</summary>
    public const int MaxDays = ApproverCalendarLimits.MaxDays;

    private static readonly IReadOnlySet<LocalDate> NoHolidays = new HashSet<LocalDate>();

    /// <summary>
    /// The business hours of <paramref name="waitingFor"/> from <paramref name="from"/> on, enough to count <paramref name="amount"/> of business time (or
    /// all of <see cref="MaxDays"/> days when they do not reach it), or <see cref="WaitingHours.Unknown"/>.
    /// </summary>
    /// <remarks>
    /// The days are read from the day before the date of <paramref name="from"/> in UTC, so a day of any zone that reaches it is read. The reading stops
    /// once the instant <paramref name="amount"/> falls on is no later than the start (in UTC) of the last day read: the hours of a later day start no
    /// earlier than that, so no later day can move it.
    /// </remarks>
    /// <param name="waitingFor">Who the step waits for.</param>
    /// <param name="from">When the window starts (the opening of the step, or its previous escalation).</param>
    /// <param name="amount">The window (<see cref="EscalationRule.Window"/>).</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="ArgumentOutOfRangeException">A window that is not positive.</exception>
    /// <exception cref="InvalidOperationException">The zone of the tenant is not valid (<see cref="TenantCalendar.ZoneAsync"/>): it fails closed.</exception>
    public async ValueTask<WaitingHours> ReadAsync(Assignment waitingFor, Instant from, Duration amount, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(waitingFor);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(amount, Duration.Zero);

        var approver = waitingFor.Approver?.Employee;
        var first = from.InUtc().Date.PlusDays(-1);
        var fallbackOfTenant = new TenantFallback(fallbacks, legal, tenant);
        List<Interval> hours = [];
        for (var read = 0; read < MaxDays; read += DaysPerStretch)
        {
            var stretchFirst = first.PlusDays(read);
            var count = Math.Min(DaysPerStretch, MaxDays - read);
            IReadOnlyList<ApproverDay>? days = null;
            if (approver is { } employee)
            {
                var result = await approvers.GetDaysAsync(employee, stretchFirst, stretchFirst.PlusDays(count - 1), cancellationToken).ConfigureAwait(false);
                if (result.Status != ApproverCalendarStatus.Known)
                {
                    return Unknown(WaitingGap.NotProved);
                }

                if (!WaitingDays.OneDayPerDate(result.Days, stretchFirst, count))
                {
                    return Unknown(WaitingGap.NotCoherent);
                }

                days = result.Days;
            }

            for (var index = 0; index < count; index++)
            {
                var date = stretchFirst.PlusDays(index);
                var day = days?[index];
                if (day is null || day.Kind == ApproverDayKind.NotPlaced)
                {
                    // PA-F2-004-75 (a) bounded: a proved absence, a group or no record take the fallback of the tenant.
                    hours.AddRange(await fallbackOfTenant.OnAsync(date, cancellationToken).ConfigureAwait(false));
                }
                else if (day.Kind == ApproverDayKind.Working)
                {
                    hours.AddRange(day.Hours);
                }
                else if (day.Kind == ApproverDayKind.Unscheduled)
                {
                    var zone = day.TimeZone is { } id ? JornadaTzdb.Provider.GetZoneOrNull(id) : null;
                    var value = zone is null ? null : await fallbacks.GetForApproverAsync(approver!.Value, date, cancellationToken).ConfigureAwait(false);
                    if (value is null)
                    {
                        return Unknown(WaitingGap.NotCoherent);
                    }

                    hours.AddRange(WaitingDays.Week(value, zone!, NoHolidays).On(date));
                }
                else if (day.Kind is not (ApproverDayKind.Off or ApproverDayKind.Holiday))
                {
                    return Unknown(WaitingGap.NotCoherent);
                }

                if (BusinessTime.Advance(from, amount, WaitingDays.Merge(hours)) is { } due && WaitingDays.Settled(due, date))
                {
                    return WaitingHours.Known(waitingFor, WaitingDays.Merge(hours));
                }
            }
        }

        return WaitingHours.Known(waitingFor, WaitingDays.Merge(hours));
    }

    private WaitingHours Unknown(WaitingGap gap)
    {
        // Only the reason: never the approver, the step, the subject or the tenant (D26).
        LogUnknown(logger, gap);
        return WaitingHours.Unknown;
    }

    [LoggerMessage(
        EventId = 1919,
        Level = LogLevel.Warning,
        Message = "The calendar of whoever a step waits for is {Gap}: no fallback and no due date, so the step stays pending and is read again on the next run (SUPUESTO 261).")]
    private static partial void LogUnknown(ILogger logger, WaitingGap gap);

    /// <summary>The fallback of the level <c>Tenant</c> (S-18) in <c>Tenant.DefaultTimeZone</c>, with only the national holidays, for one reading.</summary>
    private sealed class TenantFallback(IFallbackBusinessHours fallbacks, ILegalParameters legal, TenantCalendar tenant)
    {
        private readonly Dictionary<int, IReadOnlySet<LocalDate>> nationalByYear = [];
        private DateTimeZone? zone;

        public async ValueTask<IEnumerable<Interval>> OnAsync(LocalDate date, CancellationToken cancellationToken)
        {
            zone ??= await tenant.ZoneAsync(cancellationToken).ConfigureAwait(false);
            if (!nationalByYear.TryGetValue(date.Year, out var national))
            {
                // PA-F2-004-49: only the national holidays (no state), never the local elections nor the calendars of a work site.
                var holidays = await legal.GetHolidaysAsync(date.Year, cancellationToken).ConfigureAwait(false);
                national = holidays.Where(static holiday => holiday.StateCode is null).Select(static holiday => holiday.Date).ToHashSet();
                nationalByYear[date.Year] = national;
            }

            var value = await fallbacks.GetOfTenantAsync(date, cancellationToken).ConfigureAwait(false);
            return WaitingDays.Week(value, zone, national).On(date);
        }
    }
}

/// <summary>The pure parts of <see cref="WaitingCalendar"/>.</summary>
internal static class WaitingDays
{
    /// <summary>
    /// The union of <paramref name="hours"/>, ascending: intervals that overlap or touch become one, so an hour is never counted twice (a shift over
    /// midnight and the next day, or two days in different zones) and the hours of contiguous days are one stretch.
    /// </summary>
    public static IReadOnlyList<Interval> Merge(IEnumerable<Interval> hours)
    {
        ArgumentNullException.ThrowIfNull(hours);
        List<Interval> merged = [];
        foreach (var interval in hours.Where(static interval => interval.End > interval.Start).OrderBy(static interval => interval.Start))
        {
            if (merged.Count > 0 && interval.Start <= merged[^1].End)
            {
                if (interval.End > merged[^1].End)
                {
                    merged[^1] = new Interval(merged[^1].Start, interval.End);
                }

                continue;
            }

            merged.Add(interval);
        }

        return merged;
    }

    /// <summary>
    /// The week of <paramref name="value"/> in <paramref name="zone"/>, but on <paramref name="holidays"/>: each day it covers from its start to its end,
    /// without the breaks it declares (RN-203: only a break that exists is taken away, and only once).
    /// </summary>
    public static WeeklyBusinessHours Week(FallbackBusinessHours value, DateTimeZone zone, IReadOnlySet<LocalDate> holidays)
    {
        ArgumentNullException.ThrowIfNull(value);
        List<BusinessHoursRange> ranges = [];
        var start = value.Start;
        foreach (var pause in value.Breaks)
        {
            if (pause.Start > start)
            {
                ranges.Add(new BusinessHoursRange(start, pause.Start));
            }

            start = pause.End;
        }

        if (value.End > start)
        {
            ranges.Add(new BusinessHoursRange(start, value.End));
        }

        return new WeeklyBusinessHours(zone, value.Days.Distinct().ToDictionary(static day => day, _ => (IReadOnlyList<BusinessHoursRange>)ranges), holidays);
    }

    /// <summary>Whether <paramref name="days"/> are one per date from <paramref name="first"/>, in order, <paramref name="count"/> of them.</summary>
    public static bool OneDayPerDate(IReadOnlyList<ApproverDay> days, LocalDate first, int count) =>
        days.Count == count && days.Select((day, index) => day.Date == first.PlusDays(index)).All(static ok => ok);

    /// <summary>
    /// Whether an instant found after reading up to <paramref name="lastRead"/> is final: the hours of a later date start no earlier than the start of the
    /// day before it in UTC (a day of any zone starts within a day of UTC), so none of them falls before <paramref name="due"/>.
    /// </summary>
    public static bool Settled(Instant due, LocalDate lastRead) => due <= lastRead.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant();
}
