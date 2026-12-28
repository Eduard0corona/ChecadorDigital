using System.Text.Json;
using Jornada.Application;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance;

/// <summary>
/// The attendance of a worker by date (<see cref="IAttendanceQueries"/>, BLK-F1-017 part 17f-2): the placement and the manager of the date from
/// Organization, its calendar and its schedule from Scheduling, the standing of the worker before the agreement of register at its end from Compliance
/// (BLK-F1-032 part 32b-1) and its calculated workdays, with the ids of their punches (part 32b-3), and missing punches from <c>att</c>, inside the
/// tenant of the caller (the filter of EF and RLS). The open and escalated occurrences of missing punches (part 17d-3c) are read by
/// <see cref="EscalatedOccurrenceQueries"/>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the placement and the calendar of every date come from Organization and Scheduling, also on a date with workdays, and not from the copy
/// that <c>att.WorkdayRecord</c> keeps of them: a date without workdays has nothing to copy from, and one source for every date keeps the dense fact
/// consistent (04 S-01). <c>S_d</c> is the one of the date (RN-040), not the sum of its workdays: only one workday of a date takes its shift (RN-004).
/// </remarks>
internal sealed class AttendanceQueries(
    AttendanceDbContext context,
    IOrganizationQueries organization,
    ISchedulingQueries scheduling,
    IComplianceQueries compliance,
    ITenantContext tenantContext)
    : IAttendanceQueries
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

        var placed = new List<(LocalDate Date, EmploymentPeriod Employment, AdscriptionPeriod Adscription, DayContext Day, int? Grace, Instant End)>();
        foreach (var date in dates)
        {
            if (placements.EmploymentOn(date) is not { } employment || placements.AdscriptionOn(date) is not { } adscription
                || await scheduling.GetDayContextAsync(employee, date, cancellationToken).ConfigureAwait(false) is not { } day)
            {
                continue;
            }

            // The tolerance of the entry matters only on a date that schedules hours; the policies are read on those dates only.
            var grace = day.Schedule.Scheduled is null
                ? null
                : AttendanceDays.RegistrationGrace(await organization.GetWorkdayPoliciesAsync(employee, date, cancellationToken).ConfigureAwait(false));
            placed.Add((date, employment, adscription, day, grace, AttendanceDays.EndOf(date, day.ReferenceZone.TimeZone)));
        }

        // The standing before the agreement at the end of each date: one read for each employer of the range, not one per date.
        var standings = new Dictionary<(Guid Employer, Instant End), AgreementStandingAt>();
        foreach (var byEmployer in placed.GroupBy(static item => item.Employment.EmployerId))
        {
            var read = await compliance.GetAgreementStandingsAsync(employee, byEmployer.Key, [.. byEmployer.Select(static item => item.End)], cancellationToken)
                .ConfigureAwait(false);
            foreach (var (end, standing) in read)
            {
                standings[(byEmployer.Key, end)] = standing;
            }
        }

        var days = new List<AttendanceDay>(placed.Count);
        foreach (var (date, employment, adscription, day, grace, end) in placed)
        {
            var key = date.ToDateOnly();
            var scheduled = day.Schedule.Scheduled;
            var zone = JornadaTzdb.Provider[day.ReferenceZone.TimeZone];
            var standing = standings.GetValueOrDefault((employment.EmployerId, end)) ?? AgreementStandingAt.Without;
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
                scheduled is null ? 0 : WorkdayMinutes.Of(scheduled.Scheduled),
                [.. workdays[key].Select(Workday)],
                missing.GetValueOrDefault(key),
                placements.ManagerOn(date),
                AttendanceDays.ScheduleKind(day.Schedule),
                day.Schedule.WorkScheduleId,
                scheduled is null ? null : AttendanceDays.LocalMinute(scheduled.ExpectedStart, zone),
                scheduled?.ExpectedStart,
                grace,
                standing.Status.ToString(),
                standing.AcceptedVersionNumber));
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
            WorkdayRecords.UnclassifiedBreakMinutesOf(record),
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

    public ValueTask<EscalatedOccurrencePage> ListEscalatedOccurrencesAsync(
        Interval escalated,
        EscalatedOccurrenceCursor? after,
        int limit,
        CancellationToken cancellationToken) =>
        EscalatedOccurrenceQueries.ListAsync(context, tenantContext.TenantId, escalated, after, limit, cancellationToken);

    public ValueTask<EscalatedOccurrenceState> GetEscalatedOccurrenceAsync(Guid occurrence, CancellationToken cancellationToken) =>
        EscalatedOccurrenceQueries.GetAsync(context, tenantContext.TenantId, occurrence, cancellationToken);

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
        WorkdayRecords.UnclassifiedBreakMinutesOf(record),
        WorkdayRecords.StatusOf(record),
        PunchIds(record.SegmentsJson));
}
