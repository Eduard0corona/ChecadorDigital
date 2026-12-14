using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.Modules.Scheduling.WorkModes;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling;

/// <summary>
/// The queries of Scheduling for other modules (<see cref="ISchedulingQueries"/>), over the tables of the module in the tenant of the request (row-level
/// security and the tenant filter of EF) and the placements Organization gives.
/// </summary>
internal sealed class SchedulingQueries(IOrganizationQueries organization, EffectiveWorkModes workModes, EffectiveSchedules schedules) : ISchedulingQueries
{
    /// <summary>
    /// The mode of the day first, because RN-002 takes the zone from it, and then the schedule in that zone (RN-003 converts its hours there). The
    /// placements of the worker are read once for both.
    /// <list type="bullet">
    /// <item>RN-002 without trips: a remote day takes the zone of the telework location in force; any other day, that of the work site of the
    /// adscription in force on the day. <c>SUPUESTO:</c> until part 4e-3 stores the telework locations (06 ENT-TeleworkLocation), no worker has one, so a
    /// remote day takes the zone of the work site with <see cref="ReferenceZoneOfDay.MissingTeleworkLocation"/>, as RN-002 says for a worker without one.</item>
    /// <item><c>SUPUESTO:</c> RN-002 is evaluated "en el instante del primer <c>ClockIn</c> efectivo; si no hay, en el inicio programado", but without trips
    /// nothing in it changes within a day: the mode and the adscription are of the date. The instant matters with the legs of a trip (BLK-F2-006).</item>
    /// </list>
    /// </summary>
    public async ValueTask<DayContext?> GetDayContextAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken)
    {
        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
        if (placements is null || placements.EmploymentOn(workdayDate) is null || placements.AdscriptionOn(workdayDate) is not { } adscription)
        {
            return null;
        }

        var mode = (await workModes.GetDaysAsync(employee, placements, workdayDate, workdayDate, cancellationToken).ConfigureAwait(false)).Single();
        var zone = JornadaTzdb.Provider[adscription.TimeZone];
        var day = (await schedules.GetDaysAsync(employee, placements, workdayDate, workdayDate, zone, cancellationToken).ConfigureAwait(false)).Single();
        return new DayContext(
            employee,
            workdayDate,
            new ReferenceZoneOfDay(zone.Id, MissingTeleworkLocation: mode.Mode == DayMode.Remote),
            new WorkModeOfDay(mode.Mode, mode.Source, mode.WorkModeAssignmentId, mode.BaseMode, mode.HybridPatternId, mode.AmbiguousTeams),
            Schedule(day));
    }

    private static ScheduleOfDay Schedule(EffectiveDay day) =>
        new(
            day.Kind,
            day.IsHoliday,
            day.DesignatedToWork,
            day.Schedule is { } schedule
                ? new ScheduleAssignmentOfDay(
                    schedule.AssignmentId,
                    schedule.Level,
                    schedule.TargetId,
                    schedule.Ambiguous,
                    schedule.WorkScheduleId,
                    schedule.VersionId,
                    schedule.VersionNumber,
                    schedule.Unscheduled,
                    schedule.TemplateKind)
                {
                    ShiftRotationId = schedule.ShiftRotationId,
                    CrewCode = schedule.CrewCode,
                    RotationPosition = schedule.RotationPosition,
                }
                : null,
            [.. day.Holidays.Select(static holiday => new HolidayOfDay(holiday.Source, holiday.Kind, holiday.Key, holiday.HolidayCalendarId))],
            Hours(day),
            day.Classification)
        {
            Override = day.Override is { } change
                ? new ShiftOverrideOfDay(
                    change.OverrideId, change.WorkScheduleId, change.VersionId, change.VersionNumber, change.TemplateKind, change.IsHolidayWorkDesignation)
                : null,
        };

    /// <summary>
    /// The scheduled hours of a day for the other modules: those of a fixed or weekly day as they are, and those of a flexible day (BLK-F2-003 part 3g;
    /// <c>SUPUESTO</c> 43) with one segment from the start of its band to its latest end, what RN-045 classifies, <c>S_d</c>, never continuous, and its
    /// band and <c>LateRef</c>.
    /// </summary>
    internal static ScheduledHours? Hours(EffectiveDay day)
    {
        ArgumentNullException.ThrowIfNull(day);
        if (day.Scheduled is { } scheduled)
        {
            return new ScheduledHours(scheduled.Segments, scheduled.DeductedBreaks, scheduled.Effective, scheduled.Scheduled, scheduled.Continuous)
            {
                Breaks = scheduled.Breaks,
            };
        }

        return day.Flexible is { } flexible
            ? new ScheduledHours([new Interval(flexible.Band.Start, flexible.LatestEnd)], flexible.Deducted, flexible.Classified, flexible.Scheduled, Continuous: false)
            {
                Breaks = flexible.Breaks,
                Flexible = new FlexibleHours(flexible.Band, flexible.ExpectedStart),
            }
            : null;
    }
}
