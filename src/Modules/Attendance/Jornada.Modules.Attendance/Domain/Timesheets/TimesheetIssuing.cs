using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>
/// The three keys of the weekly summary of a worker (03 §12.3, RN-169), as the hierarchy of RN-220 gives them: values of the company from the catalogue of
/// policies, never constants of the code. The catalogue already bounds them by D37 (<c>summary_delay_hours</c> from 0 to 24, <c>summary_response_days</c> 5
/// or more), so this type only refuses what no value of any catalogue could mean.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the values are those in force for the worker on the last date of the week (the date the week closes on); a change of a value after the
/// first version is issued does not reach that week, whose later versions keep being issued (RN-169: "cualquier cambio posterior … emite una versión nueva")
/// even if the summary is turned off since.
/// </remarks>
internal sealed record TimesheetSettings
{
    /// <summary>The values of the three keys.</summary>
    /// <param name="enabled"><c>P.Correction.weekly_summary_enabled</c> (D21; true by default).</param>
    /// <param name="delayHours"><c>P.Correction.summary_delay_hours</c> (RN-169, D37; 24 by default): how long after the close the summary is issued.</param>
    /// <param name="responseDays"><c>P.Correction.summary_response_days</c> (RN-169, D37; 5 by default): the natural days to answer from the delivery.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delayHours"/> is negative or <paramref name="responseDays"/> is not positive.</exception>
    public TimesheetSettings(bool enabled, int delayHours, int responseDays)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delayHours);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(responseDays);
        Enabled = enabled;
        DelayHours = delayHours;
        ResponseDays = responseDays;
    }

    /// <summary><c>P.Correction.weekly_summary_enabled</c>.</summary>
    public bool Enabled { get; }

    /// <summary><c>P.Correction.summary_delay_hours</c>.</summary>
    public int DelayHours { get; }

    /// <summary><c>P.Correction.summary_response_days</c>.</summary>
    public int ResponseDays { get; }
}

/// <summary>What the issuing reads of a date of the week: whether the worker had a labour relation in force and whether a total exemption applied (RN-241).</summary>
/// <param name="Date">The date.</param>
/// <param name="Employed">Whether an <c>Employment</c> of the worker is in force on the date.</param>
/// <param name="Exempt">Whether a total exemption from the register applies to the worker on the date (RN-241: "ni resumen semanal").</param>
internal sealed record TimesheetSubjectDay(LocalDate Date, bool Employed, bool Exempt);

/// <summary>Whether the summary of a week is issued now, and why not.</summary>
internal enum TimesheetIssueVerdict
{
    /// <summary>Issue it: the week closed, the wait passed and the worker receives summaries.</summary>
    Issue,

    /// <summary>The week has not closed, or the wait after the close (<c>summary_delay_hours</c>) has not passed.</summary>
    NotYet,

    /// <summary>The company turned the summary off (<c>weekly_summary_enabled = false</c>, D21): none is issued (04 MET-046: n/a).</summary>
    Disabled,

    /// <summary>No date of the week has a labour relation in force (RN-169: "ni para semanas sin relación laboral vigente").</summary>
    NoEmployment,

    /// <summary>Every date with a labour relation has a total exemption (RN-169, RN-241: "no se genera para exentos").</summary>
    Exempt,
}

/// <summary>
/// When the summary of a week is issued (RN-169, D37; 05 §9.2 <c>IssueTimesheetsJob</c>) and for whom: pure, without I/O or clock. A summary is never
/// issued before the wait for late syncs ends, and a summary that is due is never skipped for being late.
/// </summary>
internal static class TimesheetIssuing
{
    /// <summary>
    /// The instant the summary of <paramref name="week"/> is due: <c>summary_delay_hours</c> after the close (RN-169: "se genera … summary_delay_hours
    /// después del fin de la semana, para recibir sincronizaciones tardías"). With the 24 of the catalogue, the last instant D37 allows.
    /// </summary>
    /// <param name="week">The week.</param>
    /// <param name="zone">The zone of reference of the worker (<see cref="TimesheetWeek.Close"/>).</param>
    /// <param name="delayHours"><c>P.Correction.summary_delay_hours</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delayHours"/> is negative.</exception>
    public static Instant IssueAt(TimesheetWeek week, DateTimeZone zone, int delayHours)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentOutOfRangeException.ThrowIfNegative(delayHours);
        return week.Close(zone) + Duration.FromHours(delayHours);
    }

    /// <summary>
    /// Whether the summary of <paramref name="week"/> is issued at <paramref name="now"/>, in this order: the company turned it off; no labour relation; a
    /// total exemption on every date with one; not yet; issue.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> a week with at least one date of labour relation without a total exemption has its summary, with its seven dates: a week where the
    /// worker started, left, or became exempt halfway is summarized (04 §2.3 <c>IsPartialEmployment</c>), so its record is not left without the
    /// reinforcement of D21. Only a week without any such date has none. A partial exemption (RN-241) does not stop it.
    /// </remarks>
    /// <param name="week">The week.</param>
    /// <param name="zone">The zone of reference of the worker.</param>
    /// <param name="settings">The keys of the summary of the worker.</param>
    /// <param name="days">The seven dates of the week, each once.</param>
    /// <param name="now">The instant of the decision.</param>
    /// <exception cref="ArgumentException"><paramref name="days"/> are not the seven dates of the week, each once.</exception>
    public static TimesheetIssueVerdict Decide(
        TimesheetWeek week, DateTimeZone zone, TimesheetSettings settings, IReadOnlyCollection<TimesheetSubjectDay> days, Instant now)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(days);
        if (days.Count != TimesheetWeek.DayCount || !days.Select(static day => day.Date).Order().SequenceEqual(week.Dates))
        {
            throw new ArgumentException("The seven dates of the week, each once: a date not given would be read as one without a labour relation.", nameof(days));
        }

        if (!settings.Enabled)
        {
            return TimesheetIssueVerdict.Disabled;
        }

        var employed = days.Where(static day => day.Employed).ToList();
        if (employed.Count == 0)
        {
            return TimesheetIssueVerdict.NoEmployment;
        }

        if (employed.All(static day => day.Exempt))
        {
            return TimesheetIssueVerdict.Exempt;
        }

        return now < IssueAt(week, zone, settings.DelayHours) ? TimesheetIssueVerdict.NotYet : TimesheetIssueVerdict.Issue;
    }

    /// <summary>
    /// Whether a summary generated at <paramref name="generatedAt"/> was generated within <paramref name="windowHours"/> after the close of its week (D37:
    /// "dentro de las 24 h posteriores al cierre"; TST-084), the close included. A late one is still issued (<see cref="Decide"/>): the worker keeps the
    /// whole term, counted from the delivery; this only tells the job that it ran late.
    /// </summary>
    /// <param name="week">The week.</param>
    /// <param name="zone">The zone of reference of the worker.</param>
    /// <param name="generatedAt">When the summary was generated (<c>GeneratedAtUtc</c>).</param>
    /// <param name="windowHours">
    /// The hours of D37 (24). <c>PREGUNTA ABIERTA:</c> the catalogue has no key for them; today they live only as the upper bound of
    /// <c>summary_delay_hours</c> in the catalogue of policies, so the caller passes them.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="windowHours"/> is negative.</exception>
    public static bool GeneratedInTime(TimesheetWeek week, DateTimeZone zone, Instant generatedAt, int windowHours)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentOutOfRangeException.ThrowIfNegative(windowHours);
        var close = week.Close(zone);
        return generatedAt >= close && generatedAt <= close + Duration.FromHours(windowHours);
    }
}
