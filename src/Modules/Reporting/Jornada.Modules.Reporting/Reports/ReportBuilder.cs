using System.Globalization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>A row of a report before its view: a group in a period, with the worker-days it counts.</summary>
/// <param name="GroupId">The unit of the group; null for the whole scope or for the rows without that unit.</param>
/// <param name="Period">The period, clipped to the range.</param>
/// <param name="Rows">The worker-days.</param>
internal sealed record ReportLine(Guid? GroupId, DateInterval Period, IReadOnlyList<FactRow> Rows)
{
    /// <summary>The key of its order and of its cursor: the group, then the period.</summary>
    public string GroupKey => (GroupId ?? Guid.Empty).ToString("N", CultureInfo.InvariantCulture);

    /// <summary>The first date of the period, <c>yyyy-MM-dd</c>.</summary>
    public string PeriodKey => LocalDatePattern.Iso.Format(Period.Start);
}

/// <summary>
/// The pure part of a report (BLK-F1-032 parts 32d-1 and 32d-2): the rows the caller already sees and that pass the filters, split in groups and periods, the figures
/// of each with the metrics of 32a (the formulas live there, not here), and the pages.
/// </summary>
/// <remarks>
/// A worker-day counts once in its period and in its group of the date of the row; by team, in each team the worker is in on that date (S15), or in the
/// group without a team. The totals count each worker-day once, also by team.
/// </remarks>
internal static class ReportBuilder
{
    /// <summary>The rows of the report, by group and then by period.</summary>
    /// <param name="rows">The worker-days of the report.</param>
    /// <param name="periods">Its periods.</param>
    /// <param name="groupBy">Its groups.</param>
    /// <param name="memberships">The memberships of the teams, for <see cref="ReportGroupBy.Team"/>.</param>
    /// <param name="team">The team of the filter: by team, only that group.</param>
    public static IReadOnlyList<ReportLine> Lines(
        IEnumerable<FactRow> rows, ReportPeriods periods, ReportGroupBy groupBy, TeamMemberships memberships, Guid? team)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(periods);
        ArgumentNullException.ThrowIfNull(memberships);
        return
        [
            .. rows
                .SelectMany(row => GroupsOf(row, groupBy, memberships, team).Select(group => (Group: group, Period: periods.Of(row.Date), Row: row)))
                .GroupBy(static entry => (entry.Group, entry.Period.Start))
                .Select(static line => new ReportLine(line.Key.Group, line.First().Period, [.. line.Select(static entry => entry.Row)]))
                .OrderBy(static line => line.GroupKey, StringComparer.Ordinal)
                .ThenBy(static line => line.Period.Start),
        ];
    }

    /// <summary>The groups of <paramref name="row"/>.</summary>
    public static IReadOnlyList<Guid?> GroupsOf(FactRow row, ReportGroupBy groupBy, TeamMemberships memberships, Guid? team)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(memberships);
        return groupBy switch
        {
            ReportGroupBy.Employer => [row.EmployerId],
            ReportGroupBy.WorkSite => [row.WorkSiteId],
            ReportGroupBy.Department => [row.DepartmentId],
            ReportGroupBy.Manager => [row.ManagerEmployeeId?.Value],
            ReportGroupBy.Employee => [row.Employee.Value],
            ReportGroupBy.Team => TeamsOf(row, memberships, team),
            _ => [null],
        };
    }

    /// <summary>The figures of <paramref name="rows"/> for the report <paramref name="kind"/>.</summary>
    /// <param name="kind">The report.</param>
    /// <param name="rows">The worker-days.</param>
    /// <param name="closing">When the evaluation of a date closes (<c>CERR</c>); attendance and record quality only, null for another report.</param>
    /// <param name="now">The instant of the report.</param>
    /// <param name="cut">The cut of MET-045 (<see cref="CutOf"/>); record quality only, null for a period that has not started (MET-045 unavailable).</param>
    /// <exception cref="ArgumentException">An attendance or a record quality without <paramref name="closing"/>.</exception>
    public static ReportFiguresView Figures(ReportKind kind, IReadOnlyList<FactRow> rows, EvaluationClosing? closing, Instant now, LocalDate? cut = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (kind is ReportKind.Attendance or ReportKind.RecordQuality && closing is null)
        {
            throw new ArgumentException("An attendance or a record quality needs the closing of the evaluation.", nameof(closing));
        }

        var flags = new ReportFlagsView(
            rows.Count(MetricSets.IsProvisional),
            rows.Count(static row => row.IsCorrected),
            rows.Count(static row => row.IsDisputed),
            rows.Any(static row => row.NoAgreement is null) ? null : rows.Count(static row => row.NoAgreement == true));
        return new ReportFiguresView(
            rows.Select(static row => row.Employee).Distinct().Count(),
            rows.Count,
            closing is not null && kind == ReportKind.Attendance ? Attendance(AttendanceMetrics.Calculate(rows, closing, now), rows) : null,
            kind == ReportKind.WorkedVsScheduled ? WorkedTime(rows) : null,
            kind == ReportKind.RecordQuality ? RecordQuality(rows, closing!, now, cut) : null,
            flags);
    }

    /// <summary>
    /// The cut <c>t</c> of MET-045 for <paramref name="period"/>: its last date, or <paramref name="today"/> while it is in progress (04 MET-045 "al corte";
    /// the daily fact already has the rows of tomorrow, S8, which are not a cut). A period that has not started has no cut (null): <paramref name="today"/>
    /// would fall outside it and MET-045 would read 0 people, which is not "nobody without an agreement" (04 §1).
    /// </summary>
    public static LocalDate? CutOf(DateInterval period, LocalDate today)
    {
        ArgumentNullException.ThrowIfNull(period);
        return period.Start > today ? null : period.End < today ? period.End : today;
    }

    /// <summary>The page after <paramref name="after"/> of at most <paramref name="limit"/> rows, and the cursor of the next one.</summary>
    public static (IReadOnlyList<ReportLine> Page, NameCursor? Next) Page(IReadOnlyList<ReportLine> lines, NameCursor? after, int limit)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, NameCursor.MinLimit);
        var rest = after is null ? lines : [.. lines.Where(line => Compare(line, after) > 0)];
        if (rest.Count <= limit)
        {
            return (rest, null);
        }

        var page = rest.Take(limit).ToList();
        return (page, new NameCursor(page[^1].PeriodKey, page[^1].GroupId ?? Guid.Empty));
    }

    private static List<Guid?> TeamsOf(FactRow row, TeamMemberships memberships, Guid? team)
    {
        List<Guid?> teams = [.. memberships.TeamsOf(row.Employee, row.Date).Where(id => team is not { } only || id == only).Select(static id => (Guid?)id)];
        return teams.Count == 0 ? [null] : teams;
    }

    private static ReportAttendanceView Attendance(AttendanceSummary summary, IReadOnlyList<FactRow> rows) =>
        new(
            ReportMetricView.Of(summary.ScheduledDays),
            ReportMetricView.Of(MetricSets.CountOf([.. rows.Where(MetricSets.InExp)])),
            ReportMetricView.Of(summary.AttendanceRate),
            ReportMetricView.Of(summary.DaysWithoutRecord),
            ReportMetricView.Of(summary.WorkedDayRate),
            ReportMetricView.Of(summary.Orphans.Count),
            ReportMetricView.Of(summary.Orphans.Rate));

    private static ReportRecordQualityView RecordQuality(IReadOnlyList<FactRow> rows, EvaluationClosing closing, Instant now, LocalDate? cut)
    {
        var quality = RecordQualityMetrics.Calculate(rows, cut);
        var attendance = AttendanceMetrics.Calculate(rows, closing, now);
        var (incomplete, punches, disputes, agreement, orphans) =
            (quality.Incomplete, quality.PunchStatuses, quality.Disputes, quality.Agreement, attendance.Orphans);
        return new ReportRecordQualityView(
            ReportMetricView.Of(incomplete.Incomplete),
            ReportMetricView.Of(incomplete.DaysWithPunches),
            ReportMetricView.Of(incomplete.Rate),
            ReportMetricView.Of(incomplete.Overdue),
            ReportMetricView.Of(punches.Punches),
            ReportMetricView.Of(punches.Valid),
            ReportMetricView.Of(punches.UnderReview),
            ReportMetricView.Of(punches.EnteredUnderReview),
            ReportMetricView.Of(punches.Invalidated),
            ReportMetricView.Of(punches.ByCorrection),
            ReportMetricView.Of(punches.RejectedAttempts),
            ReportMetricView.Of(quality.CorrectedWorkdayRate),
            ReportMetricView.Of(disputes.Disputed),
            ReportMetricView.Of(disputes.Rate),
            ReportMetricView.Of(disputes.Minutes),
            ReportMetricView.Of(disputes.WithoutConsent),
            cut is { } date ? LocalDatePattern.Iso.Format(date) : null,
            ReportMetricView.Of(agreement.AcceptedRate),
            ReportMetricView.Of(agreement.PendingReacceptance),
            ReportMetricView.Of(agreement.WithoutAgreement),
            ReportMetricView.Of(agreement.NoAgreementWorkdayRate),
            ReportMetricView.Of(attendance.WorkedDayRate),
            ReportMetricView.Of(orphans.Count),
            ReportMetricView.Of(orphans.Rate),
            ReportMetricView.Of(orphans.Open),
            ReportMetricView.Of(orphans.ClosedUnresolved),
            ReportMetricView.Of(orphans.Resolved));
    }

    private static ReportWorkedTimeView WorkedTime(IReadOnlyList<FactRow> rows)
    {
        var summary = WorkedTimeMetrics.Calculate(rows);

        // MET-020 does not read the cut (only MET-045 does): the last date is as good as any.
        var cut = rows.Count == 0 ? default : rows.Max(static row => row.Date);
        var incomplete = RecordQualityMetrics.Calculate(rows, cut).Incomplete.Incomplete;
        return new ReportWorkedTimeView(
            ReportMetricView.Of(summary.ScheduledHours),
            ReportMetricView.Of(summary.ExpectedHours),
            ReportMetricView.Of(summary.WorkedHours),
            ReportMetricView.Of(summary.ProvisionalHours),
            ReportMetricView.Of(summary.DisputedHours),
            ReportMetricView.Of(summary.HoursPerWorkedDay),
            (summary.WorkedHours.Value ?? 0m) - (summary.ScheduledHours.Value ?? 0m),
            ReportMetricView.Of(incomplete));
    }

    private static int Compare(ReportLine line, NameCursor cursor)
    {
        var byGroup = string.CompareOrdinal(line.GroupKey, cursor.Id.ToString("N", CultureInfo.InvariantCulture));
        return byGroup != 0 ? byGroup : string.CompareOrdinal(line.PeriodKey, cursor.Name);
    }
}
