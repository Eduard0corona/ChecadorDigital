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
    public async ValueTask<IReadOnlyList<ApproverDay>> GetDaysAsync(EmployeeId approver, LocalDate first, LocalDate last, CancellationToken cancellationToken)
    {
        ApproverDays.CheckRange(first, last);
        var placements = await organization.GetEmployeePlacementsAsync(approver, cancellationToken).ConfigureAwait(false);
        var days = placements is null
            ? []
            : await schedules.GetDaysAsync(approver, placements, first, last, zone: null, cancellationToken).ConfigureAwait(false);
        return ApproverDays.Project(first, last, days);
    }
}

/// <summary>What the business clock of RN-203 counts of an effective day (pure).</summary>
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

    /// <summary>One day per date from <paramref name="first"/> to <paramref name="last"/>: the effective day of the date, or not placed without one.</summary>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    /// <param name="days">The effective days on which the approver is placed, as <see cref="EffectiveSchedules.GetDaysAsync(EmployeeId, EmployeePlacements, LocalDate, LocalDate, DateTimeZone?, CancellationToken)"/> gives them.</param>
    public static IReadOnlyList<ApproverDay> Project(LocalDate first, LocalDate last, IReadOnlyList<EffectiveDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        CheckRange(first, last);
        var byDate = days.ToDictionary(static day => day.Date);
        List<ApproverDay> result = [];
        for (var date = first; date <= last; date = date.PlusDays(1))
        {
            result.Add(byDate.TryGetValue(date, out var day) ? Of(day) : new ApproverDay(date, ApproverDayKind.NotPlaced, null, []));
        }

        return result;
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
