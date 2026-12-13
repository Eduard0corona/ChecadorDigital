using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The pure part of the summary of the worker (07 <c>GET /me/summary</c>; RF-MAR-013, UX-020; BLK-F1-027 part 27b-2): the shape of its parameters, its
/// weeks or months, and the figures of each with the metrics of 32a (the formulas live there, not here).
/// </summary>
/// <remarks>
/// <para>
/// A day counts in the period of its date (<c>WorkdayDate</c>, RN-004): the business date the daily fact already resolved in the reference zone of the
/// worker (RN-002), never a date of UTC.
/// </para>
/// <para>
/// SUPUESTO: by week the range is at most <see cref="MaxWeekDays"/> days (the screen of REP-001 and the cache of RF-MAR-013 CA2); by month it touches at
/// most <see cref="MaxMonths"/> months (the file of REP-001 and the certificate of RF-MAR-014). One worker reads at most 366 rows.
/// </para>
/// </remarks>
internal static class MySummary
{
    /// <summary>The longest range by week, in days.</summary>
    public const int MaxWeekDays = 31;

    /// <summary>The most months a range by month touches.</summary>
    public const int MaxMonths = 12;

    private const string OutOfCalendar = "El resumen abarca fechas del 1 de enero de 2000 al 31 de diciembre de 2099.";

    /// <summary>
    /// The legend of D54 (codes the clients translate, as in the reports of 32d): the authorized absences are not recorded yet, so a scheduled day without a
    /// punch is "Sin registro", never "Falta" (D63); and the authorized overtime is not either, so the difference is worked minus scheduled.
    /// </summary>
    public static IReadOnlyList<string> Notices { get; } = ["AuthorizedAbsencesNotRecorded", "AuthorizedOvertimeNotRecorded"];

    /// <summary><c>granularity</c>: <c>week</c> or <c>month</c>, nothing else (not even nothing: the summary of UX-020 is by week or by month).</summary>
    public static bool TryParseGranularity(string? text, out ReportGranularity granularity)
    {
        (var valid, granularity) = text switch
        {
            "week" => (true, ReportGranularity.Week),
            "month" => (true, ReportGranularity.Month),
            _ => (false, ReportGranularity.Whole),
        };
        return valid;
    }

    /// <summary>
    /// The shape of a request: <c>granularity</c>, and <c>from</c> and <c>to</c> as dates of 2000–2099 (<see cref="ReportCatalog.MinDate"/>), in order and
    /// no longer than the granularity allows. Each message says what is wrong without repeating what was sent.
    /// </summary>
    public static IReadOnlyList<Error> Check(string? granularity, string? from, string? to)
    {
        List<Error> errors = [];
        var hasGranularity = TryParseGranularity(granularity, out var split);
        if (!hasGranularity)
        {
            errors.Add(Invalid("granularity", "La granularidad es obligatoria y es week o month."));
        }

        var hasFrom = ReportCatalog.TryParseDate(from, out var first);
        if (!hasFrom)
        {
            errors.Add(Invalid("from", "La fecha inicial es obligatoria y va en formato aaaa-mm-dd."));
        }
        else if (!InCalendar(first))
        {
            errors.Add(Invalid("from", OutOfCalendar));
            hasFrom = false;
        }

        if (!ReportCatalog.TryParseDate(to, out var last))
        {
            errors.Add(Invalid("to", "La fecha final es obligatoria y va en formato aaaa-mm-dd."));
        }
        else if (!InCalendar(last))
        {
            errors.Add(Invalid("to", OutOfCalendar));
        }
        else if (hasFrom && last < first)
        {
            errors.Add(Invalid("to", "La fecha final no puede ser anterior a la inicial."));
        }
        else if (hasFrom && hasGranularity && split == ReportGranularity.Week && Period.DaysBetween(first, last) >= MaxWeekDays)
        {
            errors.Add(Invalid("to", "El resumen por semana abarca 31 días a lo más; acorta el periodo."));
        }
        else if (hasFrom && hasGranularity && split == ReportGranularity.Month && MonthsTouched(first, last) > MaxMonths)
        {
            errors.Add(Invalid("to", "El resumen por mes abarca 12 meses a lo más; acorta el periodo."));
        }

        return errors;
    }

    /// <summary>
    /// Every week or month of <c>[from, to]</c> in order, each clipped to the range: the first and the last may be shorter. The dates are within
    /// <see cref="ReportCatalog.MinDate"/> and <see cref="ReportCatalog.MaxDate"/>, as <see cref="Check"/> leaves them.
    /// </summary>
    /// <param name="from">The first date.</param>
    /// <param name="to">The last date, not before <paramref name="from"/>.</param>
    /// <param name="granularity"><see cref="ReportGranularity.Week"/> or <see cref="ReportGranularity.Month"/>.</param>
    /// <param name="weekStart">The first day of the week; only weeks use it.</param>
    /// <exception cref="ArgumentException">The range is reversed, or the granularity is not a week or a month.</exception>
    public static IReadOnlyList<DateInterval> Periods(LocalDate from, LocalDate to, ReportGranularity granularity, IsoDayOfWeek weekStart)
    {
        if (to < from)
        {
            throw new ArgumentException("The last date of the summary is before the first.", nameof(to));
        }

        if (granularity is not (ReportGranularity.Week or ReportGranularity.Month))
        {
            throw new ArgumentException("The summary of the worker is by week or by month.", nameof(granularity));
        }

        var split = new ReportPeriods(from, to, granularity, weekStart);
        List<DateInterval> periods = [];
        var date = from;
        while (true)
        {
            var period = split.Of(date);
            periods.Add(period);
            if (period.End >= to)
            {
                return periods;
            }

            date = period.End.PlusDays(1);
        }
    }

    /// <summary>The figures of <paramref name="rows"/>, the days of one worker.</summary>
    /// <param name="rows">The days.</param>
    /// <param name="closing">When the evaluation of a date closes (<c>CERR</c>); it may be null only without days.</param>
    /// <param name="now">The instant of the summary.</param>
    /// <exception cref="ArgumentException">Days without <paramref name="closing"/>.</exception>
    public static MySummaryFiguresView Figures(IReadOnlyList<FactRow> rows, EvaluationClosing? closing, Instant now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count > 0 && closing is null)
        {
            throw new ArgumentException("The days of a summary need the closing of the evaluation.", nameof(closing));
        }

        var worked = WorkedTimeMetrics.Calculate(rows);
        var withoutRecord = closing is null ? MetricValue.Count(0) : AttendanceMetrics.Calculate(rows, closing, now).DaysWithoutRecord;

        // The days of quality are over R, the days subject to the register (04 MET-020, MET-043, MET-044); a day under review is the badge "En revisión" of
        // UX-020 and the status UnderReview of the matrix: a workday that rests on a punch under review, or a punch under review on the date. A row older
        // than the count of punches cannot say the second, unless the first already holds (S2, S18).
        var subject = rows.Where(MetricSets.InR).ToList();
        var underReview = subject.Exists(static row => !row.IsProvisional && row.PunchUnderReviewCount is null)
            ? MetricValue.Unavailable
            : MetricSets.CountOf(subject.FindAll(static row => row.IsProvisional || row.PunchUnderReviewCount > 0));

        return new MySummaryFiguresView(
            rows.Count,
            ReportMetricView.Of(MetricSets.CountOf([.. rows.Where(MetricSets.InProg)])),
            ReportMetricView.Of(MetricSets.CountOf([.. rows.Where(MetricSets.InTrab)])),
            ReportMetricView.Of(worked.ScheduledHours),
            ReportMetricView.Of(worked.WorkedHours),
            ReportMetricView.Of(worked.ProvisionalHours),
            ReportMetricView.Of(worked.DisputedHours),
            (worked.WorkedHours.Numerator ?? 0) - (worked.ScheduledHours.Numerator ?? 0),
            ReportMetricView.Of(withoutRecord),
            ReportMetricView.Of(underReview),
            ReportMetricView.Of(MetricSets.CountOf(subject.FindAll(static row => row.IsCorrected))),
            ReportMetricView.Of(MetricSets.CountOf(subject.FindAll(static row => row.IsDisputed))),
            ReportMetricView.Of(MetricSets.CountOf(subject.FindAll(static row => row.IsIncomplete))),
            Lates: null,
            NotifiedLates: null,
            OvertimeHours: null,
            AuthorizedAbsenceDays: null);
    }

    /// <summary>The summary of the days of one worker from <paramref name="from"/> to <paramref name="to"/>.</summary>
    /// <param name="rows">The days of the worker the caller is; a day outside the range is not counted.</param>
    /// <param name="from">The first date.</param>
    /// <param name="to">The last date.</param>
    /// <param name="granularity"><see cref="ReportGranularity.Week"/> or <see cref="ReportGranularity.Month"/>.</param>
    /// <param name="weekStart">The first day of the week of the catalogue, for weeks.</param>
    /// <param name="closing">When the evaluation of a date closes; it may be null only without days.</param>
    /// <param name="now">The instant of the summary.</param>
    /// <param name="dataAsOf">The latest update of the days.</param>
    /// <exception cref="ArgumentException">The days are of more than one worker, or weeks without their first day.</exception>
    public static MySummaryView Build(
        IReadOnlyList<FactRow> rows,
        LocalDate from,
        LocalDate to,
        ReportGranularity granularity,
        IsoDayOfWeek? weekStart,
        EvaluationClosing? closing,
        Instant now,
        Instant? dataAsOf)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Select(static row => row.Employee).Distinct().Skip(1).Any())
        {
            throw new ArgumentException("The summary of the worker is of one worker.", nameof(rows));
        }

        if (granularity == ReportGranularity.Week && weekStart is null)
        {
            throw new ArgumentException("A summary by week needs the first day of the week.", nameof(weekStart));
        }

        var periods = Periods(from, to, granularity, weekStart ?? IsoDayOfWeek.Monday);
        List<FactRow> days = [.. rows.Where(row => row.Date >= from && row.Date <= to)];
        return new MySummaryView(
            MetricVersion.Current,
            Dashboards.TodayBoard.InstantText.Format(now),
            dataAsOf is { } updated ? Dashboards.TodayBoard.InstantText.Format(updated) : null,
            LocalDatePattern.Iso.Format(from),
            LocalDatePattern.Iso.Format(to),
            granularity == ReportGranularity.Week ? "week" : "month",
            granularity == ReportGranularity.Week ? weekStart.ToString() : null,
            Notices,
            Figures(days, closing, now),
            [
                .. periods.Select(period => new MySummaryPeriodView(
                    LocalDatePattern.Iso.Format(period.Start),
                    LocalDatePattern.Iso.Format(period.End),
                    Figures([.. days.Where(row => period.Contains(row.Date))], closing, now))),
            ]);
    }

    private static int MonthsTouched(LocalDate from, LocalDate to) => ((to.Year - from.Year) * 12) + to.Month - from.Month + 1;

    private static bool InCalendar(LocalDate date) => date >= ReportCatalog.MinDate && date <= ReportCatalog.MaxDate;

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}
