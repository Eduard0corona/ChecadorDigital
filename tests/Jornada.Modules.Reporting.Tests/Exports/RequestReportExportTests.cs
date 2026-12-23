using System.Text.Json.Nodes;
using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Reports;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The request of the export of a report in the background (07 <c>POST /exports/reports</c>; BLK-F1-032 part 32i-1): what <c>FiltersJson</c> keeps and
/// its generation reads back, what its audit entry shows (the filters, never the second factor of the session), the name of its file in lower case, the
/// shape the validator admits and the cut of the file; its XLSX (part 32j-1) and its PDF, still 422. Synthetic ids, no personal data (11 §3.4).
/// </summary>
public sealed class RequestReportExportTests
{
    private static readonly Guid Leon = new("5a000000-0000-0000-0000-000000000001");

    private static readonly Guid Uno = new("e1000000-0000-0000-0000-000000000001");

    [Fact]
    public void The_request_reads_back_from_its_filters_as_it_was_written_with_the_second_factor_of_its_session()
    {
        foreach (var secondFactor in new[] { true, false })
        {
            var request = new ReportExportRequest(Draft(), secondFactor);

            var read = ReportExportRequest.Read(request.Json());

            read.ShouldNotBeNull();
            read.ShouldBe(request);
            read.Draft.Report(EmployeeScope.WholeTenant).ShouldBe(
                new GetReportQuery(
                    EmployeeScope.WholeTenant, "attendance", "2027-03-01", "2027-03-31", "day", "employee", null, null, null, Leon, null, null, null, null, Uno,
                    null, null, null, EveryRow: true),
                "the asynchronous export has no page: every row");
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("""{"reportCode":"attendance","from":"2027-03-01","to":"2027-03-31"}""")]
    [InlineData("""{"reportCode":"","from":"2027-03-01","to":"2027-03-31","secondFactor":true}""")]
    [InlineData("""{"reportCode":"attendance","secondFactor":"yes"}""")]
    public void Filters_that_do_not_read_as_the_request_wrote_them_are_null(string filtersJson) =>
        ReportExportRequest.Read(filtersJson).ShouldBeNull();

    [Fact]
    public void The_audit_entry_shows_the_report_its_filters_its_format_and_its_separator_and_never_the_second_factor()
    {
        var scope = new ReportExportRequest(Draft() with { Separator = null, Format = null }, SecondFactor: true).Scope();

        ((string?)scope["reportCode"], (string?)scope["from"], (string?)scope["to"], (string?)scope["groupBy"])
            .ShouldBe(("attendance", "2027-03-01", "2027-03-31", "employee"));
        ((string?)scope["workSiteId"], (string?)scope["employeeId"]).ShouldBe((Leon.ToString("D"), Uno.ToString("D")));
        ((string?)scope["format"], (string?)scope["separator"]).ShouldBe(("csv", "comma"), "the defaults, written out");
        scope.ContainsKey("secondFactor").ShouldBeFalse();
        ((string?)new ReportExportRequest(Draft() with { Format = "xlsx" }, SecondFactor: true).Scope()["format"]).ShouldBe("xlsx");
        JsonNode.Parse(new ReportExportRequest(Draft(), SecondFactor: false).Json())!["secondFactor"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public void The_file_is_named_by_the_code_and_the_range_of_its_report_in_lower_case_with_the_extension_and_the_type_of_its_format()
    {
        ReportExportRequest.FileName(View("REP-005")).ShouldBe("rep-005_2027-03-01_2027-03-31.csv");
        ReportExportRequest.FileName(View("REP-004")).ShouldBe("rep-004_2027-03-01_2027-03-31.csv");
        ReportExportRequest.FileName(View("REP-005"), ReportFileFormat.Xlsx).ShouldBe("rep-005_2027-03-01_2027-03-31.xlsx");
        new ReportExportRequest(Draft() with { Format = "xlsx" }, SecondFactor: true).Format.ShouldBe(ReportFileFormat.Xlsx);
        (ReportExports.ContentType(ReportFileFormat.Csv), ReportExports.ContentType(ReportFileFormat.Xlsx))
            .ShouldBe(("text/csv; charset=utf-8", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"));
        Should.Throw<ArgumentOutOfRangeException>(() => ReportExports.ContentType(ReportFileFormat.Pdf));
    }

    [Fact]
    public async Task A_report_in_PDF_is_422_before_anything_is_read_or_queued()
    {
        // Nothing else is needed: the format is the first thing the handler answers (29h-2 waits for the license of QuestPDF, D62).
        var handler = new RequestReportExportHandler(null!, null!, null!, null!, null!, null!, null!);

        var result = await handler.Handle(Command(Draft() with { Format = "pdf" }), TestContext.Current.CancellationToken);

        (result.Error!.Type, result.Error.Code).ShouldBe((Jornada.SharedKernel.ErrorType.BusinessRule, ReportErrors.OptionNotAvailable));
    }

    [Fact]
    public void The_shape_of_the_request_is_that_of_the_report_with_its_code_its_format_and_its_separator()
    {
        var validator = new RequestReportExportValidator();

        validator.Validate(Command(Draft())).ShouldBeEmpty();
        validator.Validate(Command(Draft() with { Format = "xlsx" })).ShouldBeEmpty("xlsx is of 07 and of this export");
        validator.Validate(Command(Draft() with { Format = "pdf" })).ShouldBeEmpty("pdf is of 07: 422 in the handler, not 400");
        validator.Validate(Command(Draft() with { ReportCode = "REP-999" })).ShouldBeEmpty("a report that does not exist is the 404 of the handler");
        var errors = validator.Validate(Command(Draft() with { ReportCode = null, From = null, Format = "docx", Separator = "pipe" }));
        errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(["reportCode", "from", "format", "separator"], ignoreOrder: true);
        validator.Validate(Command(Draft() with { To = "2027-07-01" })).SelectMany(static error => error.FieldErrors!.Keys)
            .ShouldBe(["to"], "92 days at most, as the report on screen");
    }

    [Fact]
    public void The_cut_of_the_file_is_when_its_report_read_and_reads_as_the_cut_of_an_export()
    {
        var cutoff = ReportExportGenerator.Cutoff(View("REP-005"));

        var read = ExportReads.Cutoff(cutoff);

        read.ShouldNotBeNull();
        (read.Basis, read.TakenAt).ShouldBe(("ReportAsOf", "2027-04-01T12:00:00.000Z"));
        ((string?)JsonNode.Parse(cutoff)!["dataAsOf"]).ShouldBe("2027-04-01T11:00:00.000Z");
    }

    [Fact]
    public void A_file_holds_at_most_the_lines_a_spreadsheet_opens() => ReportExportRequest.MaxLines.ShouldBe(1_048_575);

    private static RequestReportExportCommand Command(ReportExportDraft draft) =>
        new(Jornada.SharedKernel.UserId.From(Guid.CreateVersion7()), EmployeeScope.WholeTenant, draft, SecondFactor: true);

    private static ReportExportDraft Draft() => new(
        "attendance", "2027-03-01", "2027-03-31", "day", "employee", null, null, null, Leon, null, null, null, null, Uno, null, "csv", "semicolon");

    // Only what the name and the cut of the file read: its code, its range and when it read.
    private static ReportView View(string reportCode) => new(
        reportCode,
        "attendance",
        "met/v1",
        "2027-04-01T12:00:00.000Z",
        "2027-04-01T11:00:00.000Z",
        "2027-03-01",
        "2027-03-31",
        "day",
        "employee",
        "current",
        reportCode == ReportCatalog.MatrixCode ? "matrix" : "summary",
        null,
        new ReportFiltersView(null, null, null, null, null, null, null, null),
        [],
        0,
        0,
        null!,
        null,
        null,
        null,
        0,
        [],
        null);
}
