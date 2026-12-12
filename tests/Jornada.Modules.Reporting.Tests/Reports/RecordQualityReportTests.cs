using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Reports;
using Jornada.Modules.Reporting.Tests.Metrics;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Reports;

/// <summary>
/// The quality of the register on screen (07 <c>GET /reports/record-quality</c>, REP-019; RF-REP-010; BLK-F1-032 part 32d-2): its figures with the
/// metrics of 32a, the cut of MET-045 and the work sites under the threshold highlighted with their list. Synthetic workers and ids, no personal data
/// (11 §3.4).
/// </summary>
public sealed class RecordQualityReportTests
{
    private static readonly LocalDate March1 = new(2027, 3, 1);

    private static readonly LocalDate March31 = new(2027, 3, 31);

    private static readonly Guid Alfa = new("a1000000-0000-0000-0000-000000000001");

    private static readonly Guid Beta = new("b2000000-0000-0000-0000-000000000002");

    [Fact]
    [Trait("TST", "TST-091")]
    public void The_record_quality_of_Leon_March_2027_has_the_values_of_the_metrics_of_32a()
    {
        var figures = ReportBuilder.Figures(ReportKind.RecordQuality, LeonMarch2027.Rows, Closing, LeonMarch2027.AfterTheMonth, LeonMarch2027.Cut);

        var quality = figures.RecordQuality.ShouldNotBeNull();
        figures.Attendance.ShouldBeNull();
        figures.WorkedTime.ShouldBeNull();
        quality.ShouldSatisfyAllConditions(
            () => Parts(quality.IncompleteRate).ShouldBe((14L, 1_799L), "MET-020"),
            () => quality.DaysWithPunches.ShouldNotBeNull().Value.ShouldBe(1_799m),
            () => Parts(quality.UnderReviewRate).ShouldBe((35L, 7_165L), "MET-041 %EnRevisión"),
            () => Parts(quality.EnteredUnderReviewRate).ShouldBe((420L, 7_165L), "MET-041 %IngresoRevisión"),
            () => (Parts(quality.ValidRate), Parts(quality.InvalidatedRate), Parts(quality.ByCorrectionRate))
                .ShouldBe(((7_118L, 7_165L), (12L, 7_165L), (58L, 7_165L))),
            () => Parts(quality.CorrectedWorkdayRate).ShouldBe((58L, 1_799L), "MET-043"),
            () => Parts(quality.DisputedRate).ShouldBe((1L, 1_799L), "MET-044"),
            () => quality.DisputedMinutes.ShouldNotBeNull().Value.ShouldBe(90m),
            () => quality.AgreementCut.ShouldBe("2027-03-31"),
            () => Parts(quality.AgreementRate).ShouldBe((80L, 85L), "MET-045 at the cut"),
            () => (quality.PendingReacceptance!.Value, quality.WithoutAgreement!.Value).ShouldBe((2m, 3m)),
            () => Parts(quality.NoAgreementWorkdayRate).ShouldBe((66L, 1_792L)),
            () => Parts(quality.WorkedDayRate).ShouldBe((1_785L, 1_870L), "MET-058"),
            () => Parts(quality.OrphanRate).ShouldBe((7L, 1_792L), "MET-059"),
            () => (quality.OrphansOpen!.Value, quality.OrphansClosedUnresolved!.Value).ShouldBe((6m, 1m)),
            () => quality.OrphanDays.ShouldNotBeNull().Provisional.ShouldBe(6));

        // What has no source yet is null ("no disponible"), never 0 (S2).
        new[] { quality.OverdueIncomplete, quality.RejectedAttempts, quality.WithoutConsent, quality.OrphansResolved }.ShouldAllBe(metric => metric == null);
    }

    [Fact]
    public void RF_REP_010_CA1_a_work_site_with_12_percent_of_its_workers_without_the_agreement_accepted_is_highlighted_with_their_list()
    {
        // Site 1: 25 workers, 22 accepted, and 3 that have not (12 %): one without an agreement, one that declined, one pending a new version. Site 2: 20,
        // all accepted. Worker 3 accepted on the last day, so at the cut they are not on the list.
        List<FactRow> rows =
        [
            .. Enumerable.Range(0, 25).Select(worker => Standing(worker, March31, Site(1), worker switch
            {
                0 => AgreementStatus.WithoutAgreement,
                1 => AgreementStatus.PendingReacceptance,
                2 => AgreementStatus.Declined,
                _ => AgreementStatus.Accepted,
            })),
            .. Enumerable.Range(25, 20).Select(worker => Standing(worker, March31, Site(2), AgreementStatus.Accepted)),
            Standing(3, March31.PlusDays(-1), Site(1), AgreementStatus.WithoutAgreement),
        ];

        var highlight = RecordQualityHighlights.Of(rows, March31).ShouldHaveSingleItem();
        highlight.WorkSiteId.ShouldBe(Site(1));
        (highlight.AgreementRate.Numerator, highlight.AgreementRate.Denominator).ShouldBe((22L, 25L), "88 %: red under 95 %");
        highlight.WithoutAcceptedAgreement.ShouldBe(3);
        highlight.Workers.Select(static worker => (worker.Employee, worker.Status)).ShouldBe(
        [
            (Worker(0), AgreementStatus.WithoutAgreement),
            (Worker(2), AgreementStatus.Declined),
            (Worker(1), AgreementStatus.PendingReacceptance),
        ]);
    }

    [Fact]
    public void A_work_site_at_95_percent_or_without_the_column_of_the_agreement_at_the_cut_is_not_highlighted()
    {
        // 19 of 20 accepted is 95 %: amber, not red (04 MET-045). A work site whose rows predate the column cannot say (S2, S18).
        List<FactRow> rows =
        [
            .. Enumerable.Range(0, 20).Select(worker => Standing(worker, March31, Site(1), worker == 0 ? AgreementStatus.Declined : AgreementStatus.Accepted)),
            .. Enumerable.Range(20, 3).Select(worker => BeforeTheNewColumns(Worked(worker, March31, Site(2)))),
        ];

        RecordQualityHighlights.Of(rows, March31).ShouldBeEmpty();
        RecordQualityHighlights.IsUnder(MetricValue.Rate(18, 19)).ShouldBeTrue("94.7 %");
        RecordQualityHighlights.IsUnder(MetricValue.Rate(0, 0)).ShouldBeFalse("nobody at the cut");
        RecordQualityHighlights.IsUnder(MetricValue.Unavailable).ShouldBeFalse();
    }

    [Fact]
    public void The_highlights_go_from_the_worst_work_site_and_list_at_most_200_workers_among_all()
    {
        // Site 1: 150 workers, none accepted (0 %). Site 2: 100 workers, 10 accepted (10 %). Site 3: 10 workers, 9 accepted (90 %).
        List<FactRow> rows =
        [
            .. Enumerable.Range(0, 150).Select(worker => Standing(worker, March31, Site(1), AgreementStatus.WithoutAgreement)),
            .. Enumerable.Range(150, 100).Select(worker => Standing(worker, March31, Site(2), worker < 160 ? AgreementStatus.Accepted : AgreementStatus.Declined)),
            .. Enumerable.Range(250, 10).Select(worker => Standing(worker, March31, Site(3), worker < 259 ? AgreementStatus.Accepted : AgreementStatus.Declined)),
        ];

        var highlights = RecordQualityHighlights.Of(rows, March31);
        highlights.Select(static site => (site.WorkSiteId, site.WithoutAcceptedAgreement, site.Workers.Count)).ShouldBe(
        [
            (Site(1), 150, 150),
            (Site(2), 90, 50),
            (Site(3), 1, 0),
        ]);
        highlights.Sum(static site => site.Workers.Count).ShouldBe(IOrganizationQueries.MaxEmployeeDisplayNames);
    }

    [Fact]
    public void The_highlights_are_at_most_200_work_sites_the_ones_with_the_best_rate_and_then_the_largest_id_left_out()
    {
        // Site 0: 2 workers, 1 accepted (50 %), the best rate and the smallest id. Sites 1 to 200: 1 worker each, none accepted (0 %).
        List<FactRow> rows =
        [
            Standing(0, March31, Site(0), AgreementStatus.Accepted),
            Standing(1, March31, Site(0), AgreementStatus.WithoutAgreement),
            .. Enumerable.Range(1, RecordQualityHighlights.MaxWorkSites).Select(site => Standing(site + 1, March31, Site(site), AgreementStatus.WithoutAgreement)),
        ];

        var highlights = RecordQualityHighlights.Of(rows, March31);
        highlights.Count.ShouldBe(IOrganizationQueries.MaxWorkSiteNames);
        highlights.Select(static site => site.WorkSiteId).ShouldNotContain(Site(0), "the best rate is left out, not the largest id");

        // All of them at 0 %: the largest id is left out.
        List<FactRow> tied =
            [.. Enumerable.Range(0, RecordQualityHighlights.MaxWorkSites + 1).Select(site => Standing(site, March31, Site(site), AgreementStatus.Declined))];
        var sites = RecordQualityHighlights.Of(tied, March31).Select(static site => site.WorkSiteId).ToList();
        sites.Count.ShouldBe(IOrganizationQueries.MaxWorkSiteNames);
        sites.ShouldBe([.. Enumerable.Range(0, RecordQualityHighlights.MaxWorkSites).Select(Site)]);
    }

    [Fact]
    public void The_cut_of_MET_045_is_the_last_date_of_the_period_or_today_while_it_is_in_progress()
    {
        var march = new DateInterval(March1, March31);
        ReportBuilder.CutOf(march, new LocalDate(2027, 4, 2)).ShouldBe(March31);
        ReportBuilder.CutOf(march, new LocalDate(2027, 3, 10)).ShouldBe(new LocalDate(2027, 3, 10));

        // On the 10th the worker had not accepted; the fact already has their row of the 11th (S8), accepted, which is not the cut yet.
        var rows = new[]
        {
            Standing(0, new LocalDate(2027, 3, 10), Leon, AgreementStatus.WithoutAgreement),
            Standing(0, new LocalDate(2027, 3, 11), Leon, AgreementStatus.Accepted),
        };
        var quality = ReportBuilder.Figures(ReportKind.RecordQuality, rows, Closing, At(2027, 3, 10, 12), new LocalDate(2027, 3, 10)).RecordQuality.ShouldNotBeNull();
        quality.AgreementCut.ShouldBe("2027-03-10");
        Parts(quality.AgreementRate).ShouldBe((0L, 1L));
        Should.Throw<ArgumentException>(() => ReportBuilder.Figures(ReportKind.RecordQuality, rows, closing: null, At(2027, 3, 10, 12), March31));
    }

    [Fact]
    public void A_period_that_has_not_started_has_no_cut_and_its_MET_045_is_unavailable_never_0()
    {
        // On 10 March the week of the 15th has not started: its cut is not the 10th, a date outside it (MINOR of #324).
        var today = new LocalDate(2027, 3, 10);
        ReportBuilder.CutOf(new DateInterval(new LocalDate(2027, 3, 15), new LocalDate(2027, 3, 21)), today).ShouldBeNull();
        ReportBuilder.CutOf(new DateInterval(new LocalDate(2027, 3, 11), new LocalDate(2027, 3, 11)), today).ShouldBeNull("tomorrow, whose rows the fact has (S8)");
        ReportBuilder.CutOf(new DateInterval(today, new LocalDate(2027, 3, 14)), today).ShouldBe(today, "a period that starts today is in progress");

        var rows = new[] { Standing(0, new LocalDate(2027, 3, 11), Leon, AgreementStatus.WithoutAgreement) };
        var quality = ReportBuilder.Figures(ReportKind.RecordQuality, rows, Closing, At(2027, 3, 10, 12), cut: null).RecordQuality.ShouldNotBeNull();
        quality.AgreementCut.ShouldBeNull();
        new[] { quality.AgreementRate, quality.PendingReacceptance, quality.WithoutAgreement }.ShouldAllBe(metric => metric == null);

        var agreement = RecordQualityMetrics.Calculate(rows, cut: null).Agreement;
        new[] { agreement.AcceptedRate, agreement.PendingReacceptance, agreement.WithoutAgreement }.ShouldAllBe(metric => !metric.IsAvailable);
    }

    [Fact]
    public void Human_resources_of_an_employer_see_the_figures_and_the_highlights_of_the_rows_of_their_scope_only()
    {
        // Workers 0, 1 and 2 are of employer A; worker 3 is of B. None of 0, 2 and 3 accepted.
        List<FactRow> rows =
        [
            Standing(0, March31, Site(1), AgreementStatus.WithoutAgreement) with { EmployerId = Alfa },
            Standing(1, March31, Site(1), AgreementStatus.Accepted) with { EmployerId = Alfa },
            Standing(2, March31, Site(1), AgreementStatus.Declined) with { EmployerId = Alfa },
            Standing(3, March31, Site(2), AgreementStatus.WithoutAgreement) with { EmployerId = Beta },
        ];
        var hr = new ReportReach(
            EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, Alfa)), new HashSet<EmployeeId> { Worker(0), Worker(1), Worker(2) },
            new HashSet<EmployeeId>(), new HashSet<Guid>(), TeamMemberships.None);

        List<FactRow> ofAlfa = [.. rows.Where(hr.Reaches)];
        Parts(Quality(ofAlfa).AgreementRate).ShouldBe((1L, 3L));
        RecordQualityHighlights.Of(ofAlfa, March31).ShouldHaveSingleItem().Workers.Select(static worker => worker.Employee).ShouldBe([Worker(0), Worker(2)]);

        // The whole tenant: site 2 (0 %) before site 1 (33 %).
        RecordQualityHighlights.Of(rows, March31).Select(static site => site.WorkSiteId).ShouldBe([Site(2), Site(1)]);
    }

    [Fact]
    public void REP_019_is_for_human_resources_the_tenant_admin_the_auditor_and_the_executive_only_and_the_other_reports_for_every_role_of_Report_View()
    {
        // 04 §4 REP-019: "RH · Dir (agregado) · Aud"; its highlights name workers, so the manager, payroll, the worker and support are out of it.
        var audience = ReportCatalog.AudienceOf(ReportKind.RecordQuality).ShouldNotBeNull();
        audience.ShouldBe([Roles.HrGeneralist, Roles.TenantAdmin, Roles.Auditor, Roles.ExecutiveViewer], ignoreOrder: true);
        Roles.All.Except(audience).ShouldBe(
            [Roles.Employee, Roles.Manager, Roles.Delegate, Roles.Payroll, Roles.DeviceAdmin, Roles.KioskDevice, Roles.PlatformAdmin, Roles.PlatformSupport],
            ignoreOrder: true);
        ReportCatalog.AudienceOf(ReportKind.Attendance).ShouldBeNull();
        ReportCatalog.AudienceOf(ReportKind.WorkedVsScheduled).ShouldBeNull();

        var unknown = ReportCatalog.Unknown();
        (unknown.Type, unknown.Code).ShouldBe((ErrorType.NotFound, ErrorCodes.NotFound), "the same answer as a report that does not exist (SEC-003)");
    }

    [Fact]
    [Trait("TST", "TST-099")]
    public void TST_099_on_the_report_an_orphan_exit_leaves_ORPH_for_TRAB_with_its_entry_added_and_leaves_ATT_with_its_exit_invalidated()
    {
        // The same scheduled date in its three states: only the exit; the entry added by an accepted correction; the exit invalidated by one.
        var orphan = OnlyClockOut(0, March1);
        var withEntry = orphan with
        {
            EffectiveMinutes = 480, PunchCount = 2, PunchValidCount = 2, PunchByCorrectionCount = 1, MissingPunchOpenCount = 0, IsIncomplete = false,
            IsCorrected = true,
        };
        var invalidated = orphan with { PunchValidCount = 0, PunchInvalidatedCount = 1, MissingPunchOpenCount = 0, IsIncomplete = false, IsCorrected = true };

        var states = new[] { orphan, withEntry, invalidated }.Select(row => (Quality([row]), Attendance([row]))).ToList();
        states.Select(static state => (state.Item1.OrphanDays!.Value, state.Item1.WorkedDayRate!.Numerator, state.Item2.AttendanceRate!.Numerator))
            .ShouldBe([(1m, 0L, 1L), (0m, 1L, 1L), (0m, 0L, 0L)]);

        // The identity of control of MET-004 in the three: |EXP ∩ CERR| = |ATT ∩ EXP ∩ CERR| + Sin registro; and the breakdown of MET-059 adds up.
        states.ShouldAllBe(state => state.Item2.AttendanceRate!.Denominator == state.Item2.AttendanceRate.Numerator + (long)state.Item2.DaysWithoutRecord!.Value!);
        states.ShouldAllBe(state => state.Item1.OrphanDays!.Value == state.Item1.OrphansOpen!.Value + state.Item1.OrphansClosedUnresolved!.Value);
        states.ShouldAllBe(state => state.Item1.OrphansResolved == null);

        // The date left without a punch in force is out of DM: its flag of corrected does not count over a base that does not hold it ("—", not 100 %).
        var corrected = states[2].Item1.CorrectedWorkdayRate.ShouldNotBeNull();
        (corrected.Value, corrected.Numerator, corrected.Denominator).ShouldBe((null, 0L, 0L));
    }

    private static (long? Numerator, long? Denominator) Parts(ReportMetricView? metric) => (metric.ShouldNotBeNull().Numerator, metric.Denominator);

    private static ReportRecordQualityView Quality(IReadOnlyList<FactRow> rows) =>
        ReportBuilder.Figures(ReportKind.RecordQuality, rows, Closing, LeonMarch2027.AfterTheMonth, March31).RecordQuality.ShouldNotBeNull();

    private static ReportAttendanceView Attendance(IReadOnlyList<FactRow> rows) =>
        ReportBuilder.Figures(ReportKind.Attendance, rows, Closing, LeonMarch2027.AfterTheMonth).Attendance.ShouldNotBeNull();

    /// <summary>A worked day of a worker in a work site where they stand with the agreement (RN-168).</summary>
    private static FactRow Standing(int worker, LocalDate date, Guid site, AgreementStatus status) =>
        Worked(worker, date, site) with { AgreementStatus = status, NoAgreement = status is AgreementStatus.WithoutAgreement or AgreementStatus.Declined };
}
