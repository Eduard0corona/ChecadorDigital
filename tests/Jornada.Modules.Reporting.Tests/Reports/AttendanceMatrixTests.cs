using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Reports;
using Jornada.Modules.Reporting.Tests.Metrics;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Reports;

/// <summary>
/// The attendance matrix of REP-004 (RF-REP-003 CA1; BLK-F1-032 part 32d-1b): the status of each cell with the sets of 04 §3.0, the cells of a worker
/// over the range, the days of each status and the totals of each date, which add up with the metrics of 32a. Synthetic workers, no personal data.
/// </summary>
public sealed class AttendanceMatrixTests
{
    private static readonly LocalDate March1 = new(2027, 3, 1);

    private static readonly DateInterval Fortnight = new(March1, new LocalDate(2027, 3, 15));

    private static readonly Instant AfterMarch = LeonMarch2027.AfterTheMonth;

    [Fact]
    public void RF_REP_003_CA1_the_matrix_of_a_fortnight_shows_the_statuses_of_the_legend_and_the_totals_of_each_worker()
    {
        // León, 1–15 of March 2027: working days Monday to Friday, holiday on Monday 15.
        var rows = LeonMarch2027.Rows.Where(row => Fortnight.Contains(row.Date)).ToList();

        // Worker 0 has no punch on the first six working days (1–5 and 8), and worked 9 to 12.
        var first = Cells(rows, 0);
        first.Select(cell => cell.Status).ShouldBe(
        [
            MatrixStatus.WithoutRecord, MatrixStatus.WithoutRecord, MatrixStatus.WithoutRecord, MatrixStatus.WithoutRecord, MatrixStatus.WithoutRecord,
            MatrixStatus.Rest, MatrixStatus.Rest, MatrixStatus.WithoutRecord, MatrixStatus.Attended, MatrixStatus.Attended, MatrixStatus.Attended,
            MatrixStatus.Attended, MatrixStatus.Rest, MatrixStatus.Rest, MatrixStatus.Holiday,
        ]);
        AttendanceMatrix.Counts(first).ShouldBe(
            [(MatrixStatus.Attended, 4), (MatrixStatus.WithoutRecord, 6), (MatrixStatus.Rest, 4), (MatrixStatus.Holiday, 1)],
            "the days of each status, in the order of the legend; Sin registro, never Falta (S3)");
        var attendance = ReportBuilder.Figures(ReportKind.Attendance, [.. rows.Where(row => row.Employee == Worker(0))], Closing, AfterMarch)
            .Attendance.ShouldNotBeNull();
        (attendance.ScheduledDays!.Value, attendance.ExpectedDays!.Value).ShouldBe((10m, 10m), "MET-002 and MET-003: EXP = PROG until BLK-F2-010");
        (attendance.AttendanceRate!.Numerator, attendance.AttendanceRate.Denominator).ShouldBe((4L, 10L));

        // Worker 13: only a ClockOut on the 9th with its missing punch open; worker 19 the same with the case closed unresolved: both incomplete (A-07).
        Cells(rows, 13)[8].Status.ShouldBe(MatrixStatus.Incomplete);
        var orphan = Cells(rows, 19)[8];
        (orphan.Status, orphan.Worked, orphan.Provisional).ShouldBe((MatrixStatus.Incomplete, false, false));

        // Worker 20: an open second segment on the 10th; worker 72 worked on Saturday 6, a rest day; worker 84 declined the agreement.
        Cells(rows, 20)[9].Status.ShouldBe(MatrixStatus.Incomplete);
        var saturday = Cells(rows, 72)[5];
        (saturday.Status, saturday.Worked).ShouldBe((MatrixStatus.Rest, true), "the rest worked is not scheduled (MET-002)");
        Cells(rows, 84)[9].NoAgreement.ShouldBe(true);
        Cells(rows, 0)[9].NoAgreement.ShouldBe(false);
    }

    [Fact]
    public void The_totals_of_each_date_add_up_with_the_attendance_of_the_same_rows()
    {
        var rows = LeonMarch2027.Rows.Where(row => Fortnight.Contains(row.Date)).ToList();

        var columns = AttendanceMatrix.Columns(rows, Fortnight, Closing, AfterMarch);
        columns.Count.ShouldBe(15);
        columns[0].ShouldBe(new MatrixColumn(March1, Scheduled: 85, Present: 72, WithoutRecord: 13));
        columns[5].ShouldBe(new MatrixColumn(new LocalDate(2027, 3, 6), 0, 0, 0), "a Saturday worked by seven is not scheduled nor present");
        columns[8].ShouldBe(new MatrixColumn(new LocalDate(2027, 3, 9), 85, 85, 0), "the orphans count as presence reported (A-07)");
        columns[14].ShouldBe(new MatrixColumn(new LocalDate(2027, 3, 15), 0, 0, 0));

        var attendance = AttendanceMetrics.Calculate(rows, Closing, AfterMarch);
        columns.Sum(column => column.Scheduled).ShouldBe((int)attendance.ScheduledDays.Value!.Value);
        columns.Sum(column => column.Present).ShouldBe((int)attendance.AttendanceRate.Numerator!.Value, "the numerator of MET-004");
        columns.Sum(column => column.WithoutRecord).ShouldBe((int)attendance.DaysWithoutRecord.Value!.Value, "78 days Sin registro");
    }

    [Fact]
    public void A_cell_takes_the_first_status_that_applies()
    {
        var day = Worked(0, March1);
        Status(null).ShouldBe(MatrixStatus.NotInForce);
        Status(day with { EmploymentActive = false }).ShouldBe(MatrixStatus.NotInForce);
        Status(day with { SubjectToRegistration = false }).ShouldBe(MatrixStatus.Exempt);
        Status(day with { IsExempt = true }).ShouldBe(MatrixStatus.Exempt);

        Status(day with { DayKind = DayKind.Holiday }).ShouldBe(MatrixStatus.Holiday);
        Status(day with { DayKind = DayKind.Holiday, DesignatedToWork = true }).ShouldBe(MatrixStatus.Attended, "designated to work the holiday (art. 75)");
        Status(day with { DayKind = DayKind.RestDay }).ShouldBe(MatrixStatus.Rest);
        Status(day with { DayKind = DayKind.NonWorkingDay }).ShouldBe(MatrixStatus.Rest);
        Status(day with { ScheduleKind = ScheduleKind.None, ScheduledMinutes = 0 }).ShouldBe(MatrixStatus.NoSchedule, "never late, never absent (G1)");

        var remote = day with { WorkMode = WorkMode.Remote };
        Status(remote).ShouldBe(MatrixStatus.Remote);
        Status(remote with { PunchValidCount = 3, PunchUnderReviewCount = 1 }).ShouldBe(MatrixStatus.UnderReview);
        Status(remote with { IsProvisional = true, PunchUnderReviewCount = 1, IsIncomplete = true, MissingPunchOpenCount = 1 })
            .ShouldBe(MatrixStatus.Incomplete);
        Status(day).ShouldBe(MatrixStatus.Attended);

        // Without a punch in force: "Pendiente" until the evaluation of the date closes (CERR), then "Sin registro"; never "Falta" (S3).
        var idle = WithoutPunches(0, March1);
        AttendanceMatrix.StatusOf(idle, Closing, At(2027, 3, 1, 20)).ShouldBe(MatrixStatus.Pending);
        AttendanceMatrix.StatusOf(idle, Closing, At(2027, 3, 3, 12)).ShouldBe(MatrixStatus.WithoutRecord);

        // A row before part 32b-3 without worked minutes does not tell whether a punch stands: no status (S2); with them, it does.
        Status(BeforeTheNewColumns(idle)).ShouldBeNull();
        Status(BeforeTheNewColumns(day)).ShouldBe(MatrixStatus.Attended);
    }

    [Fact]
    public void A_date_without_a_row_of_the_worker_is_not_in_force_and_the_cells_are_of_one_worker()
    {
        // Hired on Wednesday 3: Monday and Tuesday have no row.
        var week = new DateInterval(March1, new LocalDate(2027, 3, 5));
        var rows = Enumerable.Range(2, 3).Select(day => Worked(0, March1.PlusDays(day))).ToList();

        var cells = AttendanceMatrix.Cells(rows, week, Closing, AfterMarch);
        cells.Select(cell => cell.Date.Day).ShouldBe([1, 2, 3, 4, 5]);
        cells[0].ShouldBe(new MatrixCell(March1, MatrixStatus.NotInForce, false, false, false, false, null));
        cells.Skip(2).ShouldAllBe(cell => cell.Status == MatrixStatus.Attended && cell.Worked && cell.NoAgreement == false);
        AttendanceMatrix.Counts(cells).ShouldBe([(MatrixStatus.Attended, 3), (MatrixStatus.NotInForce, 2)]);
        AttendanceMatrix.Cells([], week, Closing, AfterMarch).ShouldAllBe(cell => cell.Status == MatrixStatus.NotInForce);

        Should.Throw<ArgumentException>(() => AttendanceMatrix.Cells([Worked(0, March1), Worked(1, March1)], week, Closing, AfterMarch));
    }

    [Fact]
    public void The_legend_has_the_statuses_the_daily_fact_tells_in_the_order_of_04()
    {
        AttendanceMatrix.Legend.Select(status => status.ToString()).ShouldBe(
        [
            "Attended", "Incomplete", "UnderReview", "WithoutRecord", "Pending", "Rest", "Holiday", "Remote", "NoSchedule", "Exempt", "NotInForce",
        ]);
    }

    [Theory]
    [InlineData("attendance", null, false, null)]
    [InlineData("attendance", "summary", false, null)]
    [InlineData("attendance", "matrix", true, null)]
    [InlineData("REP-004", null, true, null)]
    [InlineData("REP-004", "matrix", true, null)]
    [InlineData("REP-004", "summary", false, "REP-004 es la matriz de asistencia; para el resumen usa REP-005 o attendance.")]
    [InlineData("REP-005", "matrix", false, "La vista de matriz es de la asistencia: usa REP-004, o attendance con view=matrix.")]
    [InlineData("record-quality", "matrix", false, "La vista de matriz es de la asistencia: usa REP-004, o attendance con view=matrix.")]
    [InlineData("REP-010", "", false, null)]
    public void The_view_goes_with_the_report(string code, string? view, bool matrix, string? error)
    {
        ReportCatalog.TryParseView(view, code, out var isMatrix, out var wrong).ShouldBeTrue();
        (isMatrix, wrong).ShouldBe((matrix, error));
    }

    [Fact]
    public void A_view_outside_the_vocabulary_is_not_valid() => ReportCatalog.TryParseView("grid", "attendance", out _, out _).ShouldBeFalse();

    [Theory]
    [InlineData("attendance", "matrix", null, null, new string[0])]
    [InlineData("attendance", "matrix", "day", "employee", new string[0])]
    [InlineData("REP-004", null, "day", "employee", new string[0])]
    [InlineData("REP-004", null, "", "", new string[0])]
    [InlineData("REP-004", null, "week", null, new[] { "granularity" })]
    [InlineData("attendance", "matrix", null, "team", new[] { "groupBy" })]
    [InlineData("REP-004", "matrix", "month", "workSite", new[] { "granularity", "groupBy" })]
    [InlineData("REP-005", null, "week", "team", new string[0])]
    public void The_matrix_is_by_day_and_by_worker_and_saying_so_is_no_error(string code, string? view, string? granularity, string? groupBy, string[] fields)
    {
        // MINOR of #325: day and employee are accepted with the matrix, not only rejected otherwise.
        var query = new GetReportQuery(
            EmployeeScope.WholeTenant, code, "2026-11-02", "2026-11-06", granularity, groupBy, Mode: null, view, EmployerId: null, WorkSiteId: null,
            DepartmentId: null, TeamId: null, ManagerId: null, ManagerReach: null, EmployeeId: null, WorkMode: null, Limit: null, Cursor: null);

        new GetReportValidator().Validate(query).Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(fields);
    }

    private static MatrixStatus? Status(FactRow? row) => AttendanceMatrix.StatusOf(row, Closing, AfterMarch);

    private static IReadOnlyList<MatrixCell> Cells(IReadOnlyList<FactRow> rows, int worker) =>
        AttendanceMatrix.Cells([.. rows.Where(row => row.Employee == Worker(worker))], Fortnight, Closing, AfterMarch);
}
