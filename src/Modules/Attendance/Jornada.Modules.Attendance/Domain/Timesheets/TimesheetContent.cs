using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>A punch of the summary with its value in force (RN-162: the original with the accepted and resolved corrections applied).</summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Type">Its type in force: <c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c> or <c>BreakEnd</c>.</param>
/// <param name="OccurredAt">Its time in force.</param>
/// <param name="Status">Its status in force (RN-180): <c>Valid</c> or <c>UnderReview</c>, which UX-024 announces ("Incluye 1 registro en revisión").</param>
/// <param name="IsEstimated">Whether the time is an estimate (RN-007, D50, 07 §4.7): the summary never shows it as certified.</param>
internal sealed record TimesheetPunch(Guid PunchId, string Type, Instant OccurredAt, string Status, bool IsEstimated);

/// <summary>A calculated workday of a date of the summary (06 ENT-WorkdayRecord), with what RN-169 lists of it.</summary>
/// <param name="Ordinal">Its place among the workdays of its date, from 1 (RN-005).</param>
/// <param name="DayKind">The kind of the date (RN-041), such as <c>Workday</c> or <c>RestDay</c>.</param>
/// <param name="IsHoliday">Whether the date is a holiday of the worker (RN-048).</param>
/// <param name="Punches">Its punches in force.</param>
/// <param name="ScheduledMinutes"><c>S_d</c>.</param>
/// <param name="EffectiveMinutes"><c>W_d</c>.</param>
/// <param name="ProvisionalMinutes">The minutes that rest on a punch under review or an estimate.</param>
/// <param name="DisputedMinutes">The minutes that rest on a correction applied without the agreement of the worker (D14).</param>
/// <param name="Flags">Its flags (RN-031), such as <c>Incomplete</c> or <c>Disputed</c>; each once.</param>
/// <param name="Incidents">The codes of its incidents (RN-022, RN-025, RN-026), as many as it has.</param>
internal sealed record TimesheetWorkday(
    int Ordinal,
    string DayKind,
    bool IsHoliday,
    IReadOnlyList<TimesheetPunch> Punches,
    int ScheduledMinutes,
    int EffectiveMinutes,
    int ProvisionalMinutes,
    int DisputedMinutes,
    IReadOnlyList<string> Flags,
    IReadOnlyList<string> Incidents);

/// <summary>A correction of a workday of the date and where it stands (RN-169: "correcciones y su estado"; RN-187).</summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="Status">Its status.</param>
internal sealed record TimesheetCorrection(Guid CorrectionId, CorrectionStatusCode Status);

/// <summary>A date of the week: its workdays (none on a date without a record, "Sin registro", D63) and the corrections of its workdays.</summary>
/// <param name="Date">The date (a <c>WorkdayDate</c>).</param>
/// <param name="Workdays">Its calculated workdays.</param>
/// <param name="Corrections">The corrections of its workdays, of any status.</param>
internal sealed record TimesheetDay(LocalDate Date, IReadOnlyList<TimesheetWorkday> Workdays, IReadOnlyList<TimesheetCorrection> Corrections);

/// <summary>
/// What a weekly summary shows (RN-169: "por día: marcajes con valor vigente, correcciones y estado, <c>W_d</c>, extra clasificada (provisional), ausencias
/// e incidencias"): the seven dates of the week of a worker. Ids, codes, instants and minutes only, never a name or a free text.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the content holds what F1 calculates. The classified overtime (BLK-F2-011), the absences (BLK-F2-010) and the late arrivals and early
/// departures (BLK-F2-005) are not calculated yet, so they are absent, never written as zero (a zero would say "no overtime" when nobody measured it); the
/// block that calculates them adds them with a new form (<see cref="TimesheetCanonical.FormVersion"/>), and every version already issued keeps the form it
/// was hashed with.
/// </remarks>
internal sealed record TimesheetContent
{
    /// <summary>The content of the week of <paramref name="employee"/>.</summary>
    /// <param name="employee">The worker.</param>
    /// <param name="week">The week.</param>
    /// <param name="days">The seven dates of the week, each once, in any order.</param>
    /// <exception cref="ArgumentException">
    /// The worker is empty; the days are not the seven dates of the week; a date repeats the ordinal of a workday or an ordinal is below 1; a minute count is
    /// negative; a code is empty; a punch or a correction is in the week twice or has an empty id; a status of a correction is not one of RN-187.
    /// </exception>
    public TimesheetContent(EmployeeId employee, TimesheetWeek week, IEnumerable<TimesheetDay> days)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(days);
        if (employee.Value == Guid.Empty)
        {
            throw new ArgumentException("The summary is of a worker.", nameof(employee));
        }

        var ordered = days.Select(static day => day ?? throw new ArgumentException("A date of the week is missing.", nameof(days)))
            .OrderBy(static day => day.Date)
            .ToList();
        if (!ordered.Select(static day => day.Date).SequenceEqual(week.Dates))
        {
            throw new ArgumentException("The seven dates of the week, each once.", nameof(days));
        }

        var punches = new HashSet<Guid>();
        var corrections = new HashSet<Guid>();
        if (ordered.Select(day => Problem(day, punches, corrections)).FirstOrDefault(static problem => problem is not null) is { } problem)
        {
            throw new ArgumentException(problem, nameof(days));
        }

        Employee = employee;
        Week = week;
        Days = ordered;
    }

    /// <summary>The worker.</summary>
    public EmployeeId Employee { get; }

    /// <summary>The week.</summary>
    public TimesheetWeek Week { get; }

    /// <summary>The seven dates, in order.</summary>
    public IReadOnlyList<TimesheetDay> Days { get; }

    private static string? Problem(TimesheetDay day, HashSet<Guid> punches, HashSet<Guid> corrections)
    {
        if (day.Workdays is null || day.Corrections is null)
        {
            return $"The date {day.Date} has its workdays and its corrections.";
        }

        var ordinals = new HashSet<int>();
        foreach (var workday in day.Workdays)
        {
            if (workday?.Punches is null || workday.Flags is null || workday.Incidents is null)
            {
                return $"A workday of {day.Date} has its punches, flags and incidents.";
            }

            if (workday.Ordinal < 1 || !ordinals.Add(workday.Ordinal))
            {
                return $"The workdays of {day.Date} have distinct ordinals from 1.";
            }

            if (workday.ScheduledMinutes < 0 || workday.EffectiveMinutes < 0 || workday.ProvisionalMinutes < 0 || workday.DisputedMinutes < 0)
            {
                return $"The minutes of the workdays of {day.Date} are not negative.";
            }

            if (string.IsNullOrWhiteSpace(workday.DayKind) || workday.Flags.Concat(workday.Incidents).Any(string.IsNullOrWhiteSpace))
            {
                return $"The kind of date and the codes of the workdays of {day.Date} are not empty.";
            }

            if (workday.Flags.Distinct(StringComparer.Ordinal).Count() != workday.Flags.Count)
            {
                return $"A flag of a workday of {day.Date} is there once.";
            }

            if (workday.Punches.Any(punch => punch is null || punch.PunchId == Guid.Empty || !punches.Add(punch.PunchId)))
            {
                return "Each punch of the week is in it once, with its id.";
            }

            if (workday.Punches.Any(static punch => string.IsNullOrWhiteSpace(punch.Type) || string.IsNullOrWhiteSpace(punch.Status)))
            {
                return "A punch has its type and its status.";
            }
        }

        if (day.Corrections.Any(correction => correction is null || correction.CorrectionId == Guid.Empty || !corrections.Add(correction.CorrectionId)))
        {
            return "Each correction of the week is in it once, with its id.";
        }

        return day.Corrections.All(static correction => Enum.IsDefined(correction.Status)) ? null : "The status of a correction is one of RN-187.";
    }
}
