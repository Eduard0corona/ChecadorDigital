using System.Diagnostics.CodeAnalysis;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts.Approvers;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Approvers;

/// <summary>
/// The calendar of an approver for Requests (<see cref="IApproverCalendar"/>; BLK-F2-004 part 4j-1): the effective schedule of the approver
/// (<see cref="EffectiveSchedules"/>, RN-040 to RN-048) in the zone of the work site of their adscription in force each day, reduced to what the business
/// clock of RN-203 counts (<see cref="ApproverDays"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 255 of the note of BLK-F2-004: the zone of the approver is that of the work site of their adscription in force on each day (RN-002 on
/// site), as <see cref="EffectiveSchedules"/> gives it without a zone; no telework location or trip moves it (they are of the worker of a day, not of
/// whoever decides a step).
/// </remarks>
/// <param name="organization">Where Organization places the approver each day.</param>
/// <param name="schedules">The effective schedule.</param>
internal sealed class ApproverCalendar(IOrganizationQueries organization, EffectiveSchedules schedules) : IApproverCalendar
{
    /// <inheritdoc />
    /// <remarks>
    /// The placements are read once; an approver that is no worker of the tenant, or whose placements do not agree, is unknown before the schedule is
    /// read, and the effective days are checked against the same placements (<see cref="ApproverDays.Project"/>). A failure of either reading is thrown.
    /// </remarks>
    public async ValueTask<ApproverCalendarResult> GetDaysAsync(EmployeeId approver, LocalDate first, LocalDate last, CancellationToken cancellationToken)
    {
        ApproverDays.CheckRange(first, last);
        var placements = await organization.GetEmployeePlacementsAsync(approver, cancellationToken).ConfigureAwait(false);
        if (!ApproverDays.Coherent(approver, first, last, placements))
        {
            return ApproverCalendarResult.Unknown;
        }

        var days = await schedules.GetDaysAsync(approver, placements, first, last, zone: null, cancellationToken).ConfigureAwait(false);
        return ApproverDays.Project(approver, first, last, placements, days);
    }
}

/// <summary>What the business clock of RN-203 counts of an effective day, and whether the calendar of an approver is proved (pure).</summary>
internal static class ApproverDays
{
    /// <summary>Fails when the range is reversed or longer than <see cref="ApproverCalendarLimits.MaxDays"/>.</summary>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    /// <exception cref="ArgumentOutOfRangeException">The range is reversed or too long.</exception>
    public static void CheckRange(LocalDate first, LocalDate last)
    {
        if (last < first || Period.DaysBetween(first, last) >= ApproverCalendarLimits.MaxDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(last), $"The calendar of an approver is read from a day to a later one, at most {ApproverCalendarLimits.MaxDays} days at once.");
        }
    }

    /// <summary>
    /// Whether the placements prove a worker of the tenant whose days of the range can be read (<c>SUPUESTO</c> 260 of the note): there are placements
    /// (Organization answers null for an id that is no worker of the tenant, of nobody or of another tenant alike), they are of <paramref name="approver"/>,
    /// no day of the range has two labour relations or two adscriptions in force, and every adscription in force in the range has a zone of tzdb.
    /// </summary>
    /// <param name="approver">The approver asked for.</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    /// <param name="placements">What Organization answered.</param>
    public static bool Coherent(EmployeeId approver, LocalDate first, LocalDate last, [NotNullWhen(true)] EmployeePlacements? placements)
    {
        if (placements is null || placements.Employee != approver)
        {
            return false;
        }

        for (var date = first; date <= last; date = date.PlusDays(1))
        {
            var day = date;
            var adscriptions = placements.Adscriptions.Where(period => period.Covers(day)).ToList();
            if (placements.Employments.Count(period => period.Covers(day)) > 1 || adscriptions.Count > 1
                || adscriptions.Any(static period => JornadaTzdb.Provider.GetZoneOrNull(period.TimeZone) is null))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The calendar of the range from the effective days: one day per date, the effective day of a date on which the placements place the approver, and
    /// <see cref="ApproverDayKind.NotPlaced"/> on a date on which they prove a labour relation or an adscription missing. Unknown when the placements are
    /// not <see cref="Coherent"/>, or when the effective days do not agree with them: a date twice, out of the range or on which the approver is not
    /// placed, a date on which they are placed without its effective day, or a day in another zone than that of the adscription in force.
    /// </summary>
    /// <param name="approver">The approver asked for.</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    /// <param name="placements">Their placements.</param>
    /// <param name="days">Their effective days, as <see cref="EffectiveSchedules.GetDaysAsync(EmployeeId, EmployeePlacements, LocalDate, LocalDate, DateTimeZone?, CancellationToken)"/> gives them.</param>
    public static ApproverCalendarResult Project(EmployeeId approver, LocalDate first, LocalDate last, EmployeePlacements? placements, IReadOnlyList<EffectiveDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        CheckRange(first, last);
        if (!Coherent(approver, first, last, placements)
            || days.Select(static day => day.Date).Distinct().Count() != days.Count
            || days.Any(day => day.Date < first || day.Date > last))
        {
            return ApproverCalendarResult.Unknown;
        }

        var byDate = days.ToDictionary(static day => day.Date);
        List<ApproverDay> result = [];
        for (var date = first; date <= last; date = date.PlusDays(1))
        {
            var adscription = placements.EmploymentOn(date) is null ? null : placements.AdscriptionOn(date);
            byDate.TryGetValue(date, out var day);
            if (adscription is null)
            {
                if (day is not null)
                {
                    return ApproverCalendarResult.Unknown;
                }

                result.Add(new ApproverDay(date, ApproverDayKind.NotPlaced, null, []));
                continue;
            }

            if (day is null || day.Zone.Id != JornadaTzdb.Provider[adscription.TimeZone].Id)
            {
                return ApproverCalendarResult.Unknown;
            }

            result.Add(Of(day));
        }

        return ApproverCalendarResult.Known(result);
    }
    /// <summary>
    /// The day for the business clock: a holiday first (RN-048, whatever the schedule says), then a day without schedule (RN-044), then the hours that
    /// count, or a day off without them.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><c>SUPUESTO</c> 256 of the note: a holiday counts no hours even when a change of shift designates the approver to work it (art. 75): RN-203
    /// counts "sin los festivos que le aplican", with no exception for a designation.</item>
    /// <item><c>SUPUESTO</c> 257 of the note: the hours that count are <see cref="ScheduledDay.Effective"/>, the segments minus the breaks that do not
    /// count (RN-026), so no break is deducted twice nor one that does not exist (resolution of <c>PA-F2-004-45</c>). On a day of a flexible schedule,
    /// the span RN-045 classifies (<see cref="FlexibleDay.Classified"/>: the target from the start of the band, RN-043), because the hours an approver
    /// with a flexible schedule really works are not known in advance.</item>
    /// </list>
    /// </remarks>
    /// <param name="day">The effective day.</param>
    public static ApproverDay Of(EffectiveDay day)
    {
        ArgumentNullException.ThrowIfNull(day);
        var zone = day.Zone.Id;
        if (day.IsHoliday)
        {
            return new ApproverDay(day.Date, ApproverDayKind.Holiday, zone, []);
        }

        if (day.Unscheduled)
        {
            return new ApproverDay(day.Date, ApproverDayKind.Unscheduled, zone, []);
        }

        IReadOnlyList<Interval> hours = day.Scheduled?.Effective ?? day.Flexible?.Classified ?? [];
        return hours.Count > 0 ? new ApproverDay(day.Date, ApproverDayKind.Working, zone, [.. hours]) : new ApproverDay(day.Date, ApproverDayKind.Off, zone, []);
    }
}
