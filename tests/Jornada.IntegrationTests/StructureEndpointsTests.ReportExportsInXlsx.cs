using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The XLSX of a report exported in the background (07 <c>POST /exports/reports</c> with <c>format=xlsx</c>; BLK-F1-032 part 32j-1) over SQL Server and
/// Azurite: the job of the queue <c>exports</c> writes one sheet with the headers, lines and line <c>Total</c> of the CSV of the same report, its numbers
/// and dates as such, and the file is downloaded as any other export, named in lower case with its type of XLSX. Synthetic names (11 §3.4).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

public sealed partial class StructureEndpointsReportExportsInXlsxTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task A_report_exported_in_the_background_as_xlsx_has_the_cells_of_its_csv_each_of_its_type_and_the_totals_of_the_screen()
    {
        var (azurite, container) = await ContainerAsync();
        await using var _ = azurite;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await BackgroundApiAsync(identity, container);
        var (admin, adminId) = await RequesterAsync(identity, api, Roles.TenantAdmin);
        using var __ = admin;
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (formulaStatus, formulaSite, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("CDMX-02", "09", [alfa], name: "=1+1"));
        formulaStatus.ShouldBe(HttpStatusCode.Created, formulaSite.ToJsonString());
        var formula = (string)formulaSite["id"]!;
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, formula, kioskOnly: true), "Bruno", "Arias"));

        // Ana works 450 of her 480 minutes each day (hours with decimals, a negative difference); Bruno, on the work site "=1+1", never punches.
        await TodayFactsAsync(api, [.. Week(ana, alfa, centro).Select(static fact => Worked(fact, 450)), .. Week(bruno, alfa, formula)]);
        var hours = await QueuedReportExportAsync(admin, November("worked-vs-scheduled", ("groupBy", "workSite"), ("format", "xlsx")));
        var matrix = await QueuedReportExportAsync(admin, November("REP-004", ("format", "xlsx")));
        await GenerateAsync(api, hours);
        await GenerateAsync(api, matrix);

        // REP-010 by work site: its file in lower case, of the type of an XLSX, with the SHA-256 of its row, and the workers of its rows (D54).
        var completed = await ExportRowAsync(identity.Database, Guid.Parse(hours));
        ((string)completed["Status"]!, (int)completed["RowCount"]!).ShouldBe(("Completed", 2), "a line for each work site, Total not counted");
        var file = (await ExportFileRowsAsync(identity.Database, hours)).ShouldHaveSingleItem();
        file.FileName.ShouldBe("rep-010_2026-11-02_2026-11-06.xlsx");
        (await ExportEmployeesAsync(identity.Database, hours)).ShouldBe([Guid.Parse(ana), Guid.Parse(bruno)], ignoreOrder: true);
        var downloaded = await DownloadFileAsync(admin, await ReportLinkAsync(admin, hours, file.FileName));
        downloaded.Status.ShouldBe(HttpStatusCode.OK);
        (downloaded.FileName, downloaded.ContentType).ShouldBe((file.FileName, XlsxContentType));
        SHA256.HashData(downloaded.Bytes).ShouldBe(file.Sha256);

        // One sheet REP-010 with the cells of the CSV of the same report, line by line (TST-091), and no formula: the name "=1+1" is the guarded text.
        var sheet = Xlsx.Read(downloaded.Bytes);
        sheet.Name.ShouldBe("REP-010");
        var csv = await ExportAsync(admin, "worked-vs-scheduled", Range + "&groupBy=workSite&separator=semicolon");
        csv.Status.ShouldBe(HttpStatusCode.OK, csv.Text);
        sheet.Rows.Select(static row => string.Join(';', row.Select(static cell => cell.AsCsvText()))).ShouldBe(csv.Text.Split("\r\n")[..^1]);
        sheet.Rows.SelectMany(static row => row).ShouldAllBe(static cell => !cell.Formula);
        sheet.Rows.Single(row => row[0].Value == formula)[1].ShouldSatisfyAllConditions(
            static cell => cell.IsText.ShouldBeTrue(), static cell => cell.Value.ShouldBe("'=1+1"));

        // Its line Total: the range as dates and the totals of the screen as numbers.
        var screen = await ReportAsync(admin, "worked-vs-scheduled", Range + "&groupBy=workSite");
        screen.Status.ShouldBe(HttpStatusCode.OK, screen.Body.ToJsonString());
        var headers = sheet.Rows[0].Select(static cell => cell.Value).ToList();
        var total = sheet.Rows[^1];
        total[1].Value.ShouldBe("Total");
        (total[2].NumberFormat, total[2].AsCsvText(), total[3].AsCsvText()).ShouldBe(("yyyy-mm-dd", "2026-11-02", "2026-11-06"));
        var worked = screen.Body["totals"]!["workedTime"]!;
        Number(total[headers.IndexOf("Horas trabajadas")]).ShouldBe(worked["workedHours"]!["value"]!.GetValue<decimal>());
        Number(total[headers.IndexOf("Diferencia de horas (trabajadas menos programadas)")]).ShouldBe(worked["differenceHours"]!.GetValue<decimal>());
        Number(total[headers.IndexOf("Trabajadores")]).ShouldBe(Figure(screen.Body, "workers"));

        // The matrix REP-004: a line for each worker and date, its date a date, its status, abbreviation and flags the text of its CSV.
        var matrixFile = (await ExportFileRowsAsync(identity.Database, matrix)).ShouldHaveSingleItem();
        matrixFile.FileName.ShouldBe("rep-004_2026-11-02_2026-11-06.xlsx");
        var cells = Xlsx.Read((await DownloadFileAsync(admin, await ReportLinkAsync(admin, matrix, matrixFile.FileName))).Bytes);
        cells.Name.ShouldBe("REP-004");
        var matrixCsv = await ExportAsync(admin, "REP-004", Range + "&separator=semicolon");
        cells.Rows.Select(static row => string.Join(';', row.Select(static cell => cell.AsCsvText()))).ShouldBe(matrixCsv.Text.Split("\r\n")[..^1]);
        cells.Rows.Count.ShouldBe(11, "the header and two workers of five dates");
        cells.Rows.Skip(1).ShouldAllBe(static row => row[2].NumberFormat == "yyyy-mm-dd" && row[3].IsText && row[5].IsText);

        // The request is in the audit log with its format, as any other export of a report.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Single(entry => entry.EntityType == "ExportJob" && entry.EntityId == hours && entry.Action == "ExportRequested");
        entry.ActorUserId.ShouldBe(adminId);
        var scope = JsonNode.Parse(entry.ScopeJson.ShouldNotBeNull())!.AsObject();
        ((string?)scope["reportCode"], (string?)scope["format"]).ShouldBe(("worked-vs-scheduled", "xlsx"));
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static decimal Number(XlsxCell cell)
    {
        cell.IsNumber.ShouldBeTrue(cell.Reference);
        cell.NumberFormat.ShouldBeNull(cell.Reference);
        return decimal.Parse(cell.Value!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }
}
