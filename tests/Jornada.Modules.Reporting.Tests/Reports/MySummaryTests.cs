using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Reports;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Reports;

/// <summary>
/// The pure part of the summary of the worker (07 <c>GET /me/summary</c>, RF-MAR-013, UX-020; BLK-F1-027 part 27b-2): the shape of its parameters, its
/// weeks and months clipped to the range, and the figures of each from the daily fact with the metrics of 32a. Synthetic workers and ids, no personal data
/// (11 §3.4).
/// </summary>
public sealed class MySummaryTests
{
    private static readonly LocalDate Wednesday4 = new(2026, 11, 4);

    private static readonly LocalDate Tuesday24 = new(2026, 11, 24);

    // Every date of November 2026 has closed its evaluation (16 h + 6 h after its end, FactRows.Closing).
    private static readonly Instant December3 = At(2026, 12, 3, 12);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("day")]
    [InlineData("year")]
    [InlineData("payPeriod")]
    [InlineData("Week")]
    [InlineData("MONTH")]
    public void The_granularity_is_week_or_month_and_nothing_else(string? granularity)
    {
        var errors = MySummary.Check(granularity, "2026-11-02", "2026-11-08");

        errors.Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(["granularity"]);
        errors.Single().FieldErrors!["granularity"].ShouldBe(["La granularidad es obligatoria y es week o month."]);
    }

    [Theory]
    [InlineData(null, "2026-11-08", new[] { "from" })]
    [InlineData("2026-11-02", null, new[] { "to" })]
    [InlineData(null, null, new[] { "from", "to" })]
    [InlineData("02/11/2026", "2026-11-08", new[] { "from" })]
    [InlineData("2026-11-02", "2026-11-31", new[] { "to" })]
    [InlineData("2026-11-02T00:00:00Z", "2026-11-08", new[] { "from" })]
    [InlineData("1999-12-27", "2000-01-02", new[] { "from" })]
    [InlineData("2099-12-28", "2100-01-03", new[] { "to" })]
    [InlineData("0001-01-01", "0001-01-07", new[] { "from", "to" })]
    [InlineData("9999-12-27", "9999-12-31", new[] { "from", "to" })]
    [InlineData("2026-11-08", "2026-11-02", new[] { "to" })]
    public void The_dates_are_both_iso_dates_of_2000_to_2099_in_order(string? from, string? to, string[] fields)
    {
        var errors = MySummary.Check("week", from, to);

        errors.Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(fields);
        errors.ShouldAllBe(static error => error.Code == "ValidationFailed");
    }

    [Fact]
    public void A_message_says_what_is_wrong_without_repeating_what_was_sent()
    {
        var errors = MySummary.Check("<script>", "2026-13-40", "texto-libre");

        errors.Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(["granularity", "from", "to"]);
        errors.SelectMany(static error => error.FieldErrors!.Values.SelectMany(static messages => messages))
            .ShouldAllBe(static message => !message.Contains("<script>") && !message.Contains("2026-13-40") && !message.Contains("texto-libre"));
        MySummary.Check("week", "2026-11-08", "2026-11-02").Single().FieldErrors!["to"].ShouldBe(["La fecha final no puede ser anterior a la inicial."]);
        MySummary.Check("week", "1999-12-31", "2000-01-02").Single().FieldErrors!["from"]
            .ShouldBe(["El resumen abarca fechas del 1 de enero de 2000 al 31 de diciembre de 2099."]);
    }

    [Theory]
    [InlineData("week", "2026-11-01", "2026-12-01", true)]
    [InlineData("week", "2026-11-01", "2026-12-02", false)]
    [InlineData("week", "2026-11-02", "2026-11-02", true)]
    [InlineData("month", "2026-01-15", "2026-12-31", true)]
    [InlineData("month", "2026-01-01", "2027-01-01", false)]
    [InlineData("month", "2026-12-31", "2027-11-01", true)]
    [InlineData("month", "2026-12-31", "2027-12-01", false)]
    [InlineData("month", "2000-01-01", "2099-12-31", false)]
    public void A_range_by_week_is_31_days_at_most_and_one_by_month_touches_12_months_at_most(string granularity, string from, string to, bool valid)
    {
        var errors = MySummary.Check(granularity, from, to);

        if (valid)
        {
            errors.ShouldBeEmpty();
        }
        else
        {
            errors.Single().FieldErrors!["to"].ShouldBe(
                [granularity == "week"
                    ? "El resumen por semana abarca 31 días a lo más; acorta el periodo."
                    : "El resumen por mes abarca 12 meses a lo más; acorta el periodo."]);
        }
    }

    [Fact]
    public void The_length_is_checked_only_once_the_granularity_and_the_order_are_right()
    {
        MySummary.Check("day", "2026-01-01", "2026-12-31").Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(["granularity"]);
        MySummary.Check("week", "2026-12-31", "2026-01-01").Single().FieldErrors!["to"].ShouldBe(["La fecha final no puede ser anterior a la inicial."]);
    }

    [Fact]
    public void A_range_by_week_has_every_week_and_the_first_and_the_last_are_clipped_to_it()
    {
        // Wednesday 4 to Tuesday 24 of November 2026, weeks from Monday (the ISO week).
        MySummary.Periods(Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Monday).Select(Text).ShouldBe(
            ["2026-11-04/2026-11-08", "2026-11-09/2026-11-15", "2026-11-16/2026-11-22", "2026-11-23/2026-11-24"]);

        // The week of the catalogue decides where they split: from Sunday, the same range has other edges.
        MySummary.Periods(Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Sunday).Select(Text).ShouldBe(
            ["2026-11-04/2026-11-07", "2026-11-08/2026-11-14", "2026-11-15/2026-11-21", "2026-11-22/2026-11-24"]);
    }

    [Fact]
    public void A_range_by_month_has_every_month_clipped_to_it_also_across_a_year()
    {
        MySummary.Periods(new LocalDate(2026, 1, 15), new LocalDate(2026, 4, 10), ReportGranularity.Month, IsoDayOfWeek.Monday).Select(Text).ShouldBe(
            ["2026-01-15/2026-01-31", "2026-02-01/2026-02-28", "2026-03-01/2026-03-31", "2026-04-01/2026-04-10"]);
        MySummary.Periods(new LocalDate(2026, 12, 20), new LocalDate(2027, 1, 5), ReportGranularity.Month, IsoDayOfWeek.Monday).Select(Text).ShouldBe(
            ["2026-12-20/2026-12-31", "2027-01-01/2027-01-05"]);
    }

    [Fact]
    public void One_day_is_one_period_and_the_last_date_of_the_calendar_of_a_report_does_not_throw()
    {
        MySummary.Periods(Wednesday4, Wednesday4, ReportGranularity.Week, IsoDayOfWeek.Monday).Select(Text).ShouldBe(["2026-11-04/2026-11-04"]);
        MySummary.Periods(new LocalDate(2099, 12, 1), new LocalDate(2099, 12, 31), ReportGranularity.Week, IsoDayOfWeek.Monday).Select(Text)
            .ShouldBe(["2099-12-01/2099-12-06", "2099-12-07/2099-12-13", "2099-12-14/2099-12-20", "2099-12-21/2099-12-27", "2099-12-28/2099-12-31"]);
        MySummary.Periods(new LocalDate(2099, 1, 1), new LocalDate(2099, 12, 31), ReportGranularity.Month, IsoDayOfWeek.Monday).Count.ShouldBe(12);
    }

    [Fact]
    public void Each_day_counts_in_the_week_of_its_date_and_the_totals_are_the_whole_range()
    {
        List<FactRow> rows =
        [
            Worked(0, Wednesday4),
            Worked(0, new LocalDate(2026, 11, 8)) with { DayKind = DayKind.RestDay, ScheduledMinutes = 0, EffectiveMinutes = 120 },
            Worked(0, new LocalDate(2026, 11, 9)) with { EffectiveMinutes = 500 },
            WithoutPunches(0, new LocalDate(2026, 11, 10)),
            Worked(0, Tuesday24),
        ];

        var summary = MySummary.Build(rows, Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, December3);

        summary.Granularity.ShouldBe("week");
        summary.WeekStart.ShouldBe("Monday");
        summary.MetricVersion.ShouldBe("met/v1");
        summary.Periods.Select(static period => (period.Start, period.End, period.Figures.Days)).ShouldBe(
            [("2026-11-04", "2026-11-08", 2), ("2026-11-09", "2026-11-15", 2), ("2026-11-16", "2026-11-22", 0), ("2026-11-23", "2026-11-24", 1)]);

        var first = summary.Periods[0].Figures;
        first.ScheduledDays!.Value.ShouldBe(1m);
        first.WorkedDays!.Value.ShouldBe(2m);
        first.ScheduledHours!.Numerator.ShouldBe(480);
        first.WorkedHours!.Numerator.ShouldBe(600);
        first.DifferenceMinutes.ShouldBe(120, "the Sunday worked counts as worked, not as overtime");

        var second = summary.Periods[1].Figures;
        second.ScheduledHours!.Numerator.ShouldBe(960);
        second.WorkedHours!.Numerator.ShouldBe(500);
        second.DifferenceMinutes.ShouldBe(-460);
        second.DaysWithoutRecord!.Value.ShouldBe(1m, "Sin registro, never Falta");

        var totals = summary.Totals;
        totals.Days.ShouldBe(5);
        totals.ScheduledDays!.Value.ShouldBe(4m);
        totals.WorkedDays!.Value.ShouldBe(4m);
        totals.ScheduledHours!.Numerator.ShouldBe(1920);
        totals.ScheduledHours.Value.ShouldBe(32m);
        totals.WorkedHours!.Numerator.ShouldBe(1580);
        totals.DifferenceMinutes.ShouldBe(-340);
        totals.DaysWithoutRecord!.Value.ShouldBe(1m);
    }

    [Fact]
    public void A_day_outside_the_range_is_not_counted()
    {
        List<FactRow> rows = [Worked(0, new LocalDate(2026, 11, 3)), Worked(0, Wednesday4), Worked(0, new LocalDate(2026, 11, 25))];

        var summary = MySummary.Build(rows, Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, dataAsOf: null);

        summary.Totals.Days.ShouldBe(1);
        summary.Periods.Sum(static period => period.Figures.Days).ShouldBe(1);
    }

    [Fact]
    public void A_month_counts_the_days_of_its_dates()
    {
        List<FactRow> rows = [Worked(0, new LocalDate(2026, 10, 30)), Worked(0, new LocalDate(2026, 11, 2)), Worked(0, new LocalDate(2026, 11, 30))];

        var summary = MySummary.Build(
            rows, new LocalDate(2026, 10, 15), new LocalDate(2026, 11, 30), ReportGranularity.Month, weekStart: null, Closing, December3, dataAsOf: null);

        summary.Granularity.ShouldBe("month");
        summary.WeekStart.ShouldBeNull();
        summary.Periods.Select(static period => (period.Start, period.End, period.Figures.Days)).ShouldBe(
            [("2026-10-15", "2026-10-31", 1), ("2026-11-01", "2026-11-30", 2)]);
    }

    [Fact]
    public void The_days_under_review_corrected_disputed_and_incomplete_are_counted_with_their_hours()
    {
        List<FactRow> rows =
        [
            Worked(0, new LocalDate(2026, 11, 2)) with { IsProvisional = true, ProvisionalMinutes = 480, PunchValidCount = 2, PunchUnderReviewCount = 2 },
            Worked(0, new LocalDate(2026, 11, 3)) with { PunchValidCount = 3, PunchUnderReviewCount = 1 },
            Worked(0, new LocalDate(2026, 11, 4)) with { IsCorrected = true },
            Worked(0, new LocalDate(2026, 11, 5)) with { IsCorrected = true, IsDisputed = true, DisputedMinutes = 60 },
            OnlyClockOut(0, new LocalDate(2026, 11, 6)),
        ];

        var figures = MySummary.Build(
            rows, new LocalDate(2026, 11, 2), new LocalDate(2026, 11, 8), ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, December3).Totals;

        figures.UnderReviewDays!.Value.ShouldBe(2m);
        figures.UnderReviewDays.Provisional.ShouldBe(1, "n_prov: the day whose workday rests on a punch under review");
        figures.CorrectedDays!.Value.ShouldBe(2m);
        figures.DisputedDays!.Value.ShouldBe(1m);
        figures.DisputedDays.Disputed.ShouldBe(1);
        figures.IncompleteDays!.Value.ShouldBe(1m);
        figures.ProvisionalHours!.Numerator.ShouldBe(480);
        figures.DisputedHours!.Numerator.ShouldBe(60);
        figures.WorkedHours!.Provisional.ShouldBe(1);
        figures.WorkedHours.Disputed.ShouldBe(1);
        figures.DaysWithoutRecord!.Value.ShouldBe(0m, "a punch in force, even an orphan clock-out, is not a day without a record");
    }

    [Fact]
    public void A_day_not_subject_to_the_register_is_not_counted_as_a_day_of_quality()
    {
        List<FactRow> rows = [Worked(0, Wednesday4) with { SubjectToRegistration = false, IsCorrected = true, IsIncomplete = true, PunchUnderReviewCount = 1 }];

        var figures = MySummary.Build(rows, Wednesday4, Wednesday4, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, December3).Totals;

        figures.Days.ShouldBe(1);
        figures.UnderReviewDays!.Value.ShouldBe(0m);
        figures.CorrectedDays!.Value.ShouldBe(0m);
        figures.IncompleteDays!.Value.ShouldBe(0m);
    }

    [Fact]
    public void A_day_older_than_the_count_of_punches_makes_the_days_under_review_unavailable_never_0()
    {
        var old = BeforeTheNewColumns(WithoutPunches(0, Wednesday4));
        var range = (From: Wednesday4, To: new LocalDate(2026, 11, 5));

        var unknown = MySummary.Build([old], range.From, range.To, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, December3).Totals;
        unknown.UnderReviewDays.ShouldBeNull();
        unknown.DaysWithoutRecord.ShouldBeNull("it cannot say whether the day has punches");

        // A workday that rests on a punch under review says it by itself.
        var provisional = BeforeTheNewColumns(Worked(0, Wednesday4) with { IsProvisional = true, ProvisionalMinutes = 480 });
        MySummary.Build([provisional], range.From, range.To, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, December3)
            .Totals.UnderReviewDays!.Value.ShouldBe(1m);
    }

    [Fact]
    public void A_day_whose_evaluation_has_not_closed_is_not_without_a_record_yet()
    {
        List<FactRow> rows = [WithoutPunches(0, Wednesday4)];

        MySummary.Build(rows, Wednesday4, Wednesday4, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, At(2026, 11, 5, 21), December3)
            .Totals.DaysWithoutRecord!.Value.ShouldBe(0m);
        MySummary.Build(rows, Wednesday4, Wednesday4, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, At(2026, 11, 5, 22), December3)
            .Totals.DaysWithoutRecord!.Value.ShouldBe(1m);
    }

    [Fact]
    public void Lates_overtime_and_authorized_absences_are_unavailable_until_their_blocks_never_0_and_the_legend_says_so()
    {
        List<FactRow> rows = [Worked(0, Wednesday4) with { EffectiveMinutes = 600 }, WithoutPunches(0, new LocalDate(2026, 11, 5))];

        var summary = MySummary.Build(rows, Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, December3);

        summary.Notices.ShouldBe(["AuthorizedAbsencesNotRecorded", "AuthorizedOvertimeNotRecorded"]);
        foreach (var figures in summary.Periods.Select(static period => period.Figures).Append(summary.Totals))
        {
            figures.Lates.ShouldBeNull();
            figures.NotifiedLates.ShouldBeNull();
            figures.OvertimeHours.ShouldBeNull();
            figures.AuthorizedAbsenceDays.ShouldBeNull();
        }

        summary.Totals.DifferenceMinutes.ShouldBe(-360, "600 worked against 960 scheduled: a difference, never overtime nor an absence");
    }

    [Fact]
    public void A_range_without_days_has_every_period_with_its_figures_in_zero_and_no_data_as_of()
    {
        var summary = MySummary.Build([], Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Monday, closing: null, December3, dataAsOf: null);

        summary.DataAsOf.ShouldBeNull();
        summary.AsOf.ShouldBe("2026-12-03T18:00:00.000Z");
        summary.From.ShouldBe("2026-11-04");
        summary.To.ShouldBe("2026-11-24");
        summary.Periods.Count.ShouldBe(4);
        foreach (var figures in summary.Periods.Select(static period => period.Figures).Append(summary.Totals))
        {
            figures.Days.ShouldBe(0);
            figures.ScheduledDays!.Value.ShouldBe(0m);
            figures.WorkedHours!.Value.ShouldBe(0m);
            figures.ScheduledHours!.Value.ShouldBe(0m);
            figures.DifferenceMinutes.ShouldBe(0);
            figures.DaysWithoutRecord!.Value.ShouldBe(0m);
            figures.UnderReviewDays!.Value.ShouldBe(0m);
            figures.CorrectedDays!.Value.ShouldBe(0m);
            figures.DisputedDays!.Value.ShouldBe(0m);
            figures.IncompleteDays!.Value.ShouldBe(0m);
        }
    }

    [Fact]
    public void The_summary_is_of_one_worker_and_its_weeks_and_days_need_what_splits_and_closes_them()
    {
        Should.Throw<ArgumentException>(() => MySummary.Build(
            [Worked(0, Wednesday4), Worked(1, Wednesday4)], Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Monday, Closing, December3, null));
        Should.Throw<ArgumentException>(() => MySummary.Build(
            [Worked(0, Wednesday4)], Wednesday4, Tuesday24, ReportGranularity.Week, weekStart: null, Closing, December3, null));
        Should.Throw<ArgumentException>(() => MySummary.Build(
            [Worked(0, Wednesday4)], Wednesday4, Tuesday24, ReportGranularity.Week, IsoDayOfWeek.Monday, closing: null, December3, null));
        Should.Throw<ArgumentException>(() => MySummary.Periods(Tuesday24, Wednesday4, ReportGranularity.Week, IsoDayOfWeek.Monday));
        Should.Throw<ArgumentException>(() => MySummary.Periods(Wednesday4, Tuesday24, ReportGranularity.Day, IsoDayOfWeek.Monday));
    }

    private static string Text(DateInterval period) => LocalDatePattern.Iso.Format(period.Start) + "/" + LocalDatePattern.Iso.Format(period.End);
}
