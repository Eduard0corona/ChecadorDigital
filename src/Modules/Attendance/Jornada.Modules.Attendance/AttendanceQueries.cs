using System.Text.Json;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance;

/// <summary>
/// The attendance of a worker by date (<see cref="IAttendanceQueries"/>, BLK-F1-017 part 17f-2): the placement of the date from Organization, its calendar
/// from Scheduling and its calculated workdays and missing punches from <c>att</c>, inside the tenant of the caller (the filter of EF and RLS).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the placement and the calendar of every date come from Organization and Scheduling, also on a date with workdays, and not from the copy
/// that <c>att.WorkdayRecord</c> keeps of them: a date without workdays has nothing to copy from, and one source for every date keeps the dense fact
/// consistent (04 S-01). <c>S_d</c> is the one of the date (RN-040), not the sum of its workdays: only one workday of a date takes its shift (RN-004).
/// </remarks>
internal sealed class AttendanceQueries(AttendanceDbContext context, IOrganizationQueries organization, ISchedulingQueries scheduling) : IAttendanceQueries
{
    public async ValueTask<IReadOnlyList<AttendanceDay>> GetAttendanceDaysAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
        if (placements is null)
        {
            return [];
        }

        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        var records = await context.WorkdayRecords.AsNoTracking()
            .Where(record => record.EmployeeId == employee && record.WorkdayDate >= first && record.WorkdayDate <= last)
            .OrderBy(static record => record.WorkdayDate).ThenBy(static record => record.Ordinal)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var missing = await context.MissingPunches.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.WorkdayDate >= first && row.WorkdayDate <= last && row.Status == AttendanceVocabulary.Open)
            .GroupBy(static row => row.WorkdayDate)
            .Select(static group => new { Date = group.Key, Count = group.Count() })
            .ToDictionaryAsync(static group => group.Date, static group => group.Count, cancellationToken).ConfigureAwait(false);
        var workdays = records.ToLookup(static record => record.WorkdayDate);

        var days = new List<AttendanceDay>();
        foreach (var date in dates)
        {
            if (placements.EmploymentOn(date) is not { } employment || placements.AdscriptionOn(date) is not { } adscription
                || await scheduling.GetDayContextAsync(employee, date, cancellationToken).ConfigureAwait(false) is not { } day)
            {
                continue;
            }

            var key = date.ToDateOnly();
            days.Add(new AttendanceDay(
                employee,
                date,
                employment.EmployerId,
                adscription.WorkSiteId,
                adscription.DepartmentId,
                day.Schedule.Kind.ToString(),
                day.Schedule.IsHoliday,
                day.Schedule.DesignatedToWork,
                day.WorkMode.Mode.ToString(),
                day.ReferenceZone.TimeZone,
                day.Schedule.Scheduled is { } scheduled ? WorkdayMinutes.Of(scheduled.Scheduled) : 0,
                [.. workdays[key].Select(Workday)],
                missing.GetValueOrDefault(key)));
        }

        return days;
    }

    public async ValueTask<IReadOnlyList<WorkdayForExport>> GetWorkdaysForExportAsync(
        EmployeeId employee,
        DateInterval dates,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        var records = await context.WorkdayRecords.AsNoTracking()
            .Where(record => record.EmployeeId == employee && record.WorkdayDate >= first && record.WorkdayDate <= last)
            .OrderBy(static record => record.WorkdayDate).ThenBy(static record => record.Ordinal)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        // What the calculation recorded of each workday, not the placement and calendar of today: the export shows what was calculated (RN-222).
        return [.. records.Select(static record => new WorkdayForExport(
            LocalDate.FromDateOnly(record.WorkdayDate),
            record.Ordinal,
            record.EmployerId,
            record.WorkSiteId,
            record.ReferenceTimeZone,
            record.WorkMode,
            record.DayKind,
            record.IsHoliday,
            record.IsDesignatedToWork,
            record.WorkdayType,
            Utc(record.FirstClockInUtc),
            Utc(record.LastClockOutUtc),
            record.ScheduledMinutes,
            record.GrossMinutes,
            record.EffectiveMinutes,
            record.ComputableBreakMinutes,
            record.NonComputableBreakMinutes,
            record.ProvisionalMinutes,
            record.DisputedMinutes,
            record.OrdinaryMinutes,
            record.ExcessOverAgreedMinutes,
            record.ExcessOverLegalMinutes,
            record.RestDayWorkMinutes,
            record.HolidayWorkMinutes,
            WorkdayRecords.StatusOf(record),
            record.CalculationVersion,
            record.RuleSetVersion,
            PunchIds(record.SegmentsJson)))];
    }

    /// <summary>The ids of <c>punches</c> and then of <c>invalidated</c> in the segments of a workday (<see cref="WorkdayRecords"/>).</summary>
    private static Guid[] PunchIds(string segmentsJson)
    {
        using var segments = JsonDocument.Parse(segmentsJson);
        if (segments.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("The segments of a calculated workday are a JSON object, as the calculation writes them.");
        }

        List<Guid> ids = [];
        foreach (var name in (ReadOnlySpan<string>)["punches", "invalidated"])
        {
            if (segments.RootElement.TryGetProperty(name, out var punches))
            {
                ids.AddRange(punches.EnumerateArray().Select(static punch => punch.GetGuid()));
            }
        }

        return [.. ids];
    }

    private static Instant? Utc(DateTime? utc) => utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null;

    private static CalculatedWorkday Workday(WorkdayRecord record) => new(
        record.Ordinal,
        record.CalculationVersion,
        record.RuleSetVersion,
        record.WorkdayType,
        record.ActualWorkdayType,
        record.GrossMinutes,
        record.ComputableBreakMinutes,
        record.NonComputableBreakMinutes,
        record.EarlyArrivalExcludedMinutes,
        record.EffectiveMinutes,
        record.ProvisionalMinutes,
        record.DisputedMinutes,
        WorkdayRecords.StatusOf(record));
}
