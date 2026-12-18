using System.Security.Cryptography;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The files of an authority export from the contracts of the modules (04 REP-028, RF-AUT-001, RF-AUT-002; BLK-F1-029 part 29g-1): the population of the
/// period, those who left or moved included and only their days under the employer and on the work sites asked; each workday with its start and end in
/// the zone of reference and in the zone of the capture; the exact coordinates only when asked; the hash of what was written and the cut by seq.
/// </summary>
public sealed class AuthorityExportGeneratorTests
{
    private const string Mty = "America/Monterrey";

    private const string Tij = "America/Tijuana";

    private static readonly Guid Employer = Guid.Parse("0199d000-0000-7000-8000-0000000000e1");

    private static readonly Guid OtherEmployer = Guid.Parse("0199d000-0000-7000-8000-0000000000e2");

    private static readonly Guid Monterrey = Guid.Parse("0199d000-0000-7000-8000-0000000005a1");

    private static readonly Guid Tijuana = Guid.Parse("0199d000-0000-7000-8000-0000000005a2");

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-00000000a001"));

    private static readonly EmployeeId Beto = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-00000000a002"));

    private static readonly EmployeeId Carla = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-00000000a003"));

    private static readonly EmployeeId Diego = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-00000000a004"));

    private static readonly DateInterval March = new(new LocalDate(2027, 3, 1), new LocalDate(2027, 3, 31));

    private static readonly EmployerProfile Profile = new(
        Employer,
        "Comercial del Norte, S.A. de C.V.",
        "CNO010101AB1",
        [new(Guid.CreateVersion7(), "Y1234567890", null, true), new(Guid.CreateVersion7(), "Y9876543210", Monterrey, true)]);

    private readonly ExportSources sources;

    private readonly WorldPunches punch;

    public AuthorityExportGeneratorTests()
    {
        sources = World(out var punches);
        punch = punches;
    }

    [Fact]
    [Trait("RF", "RF-AUT-001")]
    public async Task RF_AUT_001_CA1_the_export_of_a_work_site_holds_every_worker_adscribed_in_the_period_those_who_left_included_and_only_their_days_there()
    {
        var (export, files) = await GenerateAsync(Plan(workSites: [Monterrey]));

        // Beto left on 15 March and Carla moved from Tijuana on the 10th: both are in it; Diego, only ever in Tijuana, is not.
        files.Rows("trabajadores.csv").Select(static row => (row["employee.number"], row["employee.name"], row["workSite.code"], row["employment.start"],
                row["employment.end"], row["assignment.start"], row["assignment.end"]))
            .ShouldBe(
            [
                ("001", "Ana Torres", "MTY", "2020-01-01", "", "2020-01-01", ""),
                ("002", "Beto Ruiz", "MTY", "2021-05-01", "2027-03-15", "2021-05-01", "2027-03-15"),
                ("003", "Carla Díaz", "MTY", "2019-01-01", "", "2027-03-10", ""),
            ]);

        // Only their days there: Carla's day in Tijuana is not in it, and every row names the employer with the registration of its work site.
        var workdays = files.Rows("jornadas.csv");
        workdays.Select(static row => (row["employee.number"], row["workday.date"], row["workSite.code"], row["workSite.name"]))
            .ShouldBe(
            [
                ("001", "2027-03-03", "MTY", "Planta Monterrey"),
                ("001", "2027-03-31", "MTY", "Planta Monterrey"),
                ("002", "2027-03-10", "MTY", "Planta Monterrey"),
                ("003", "2027-03-12", "MTY", "Planta Monterrey"),
            ]);
        workdays.ShouldAllBe(row => row["employer.legalName"] == "Comercial del Norte, S.A. de C.V." && row["employer.rfc"] == "CNO010101AB1"
            && row["employer.registrationNumber"] == "Y9876543210");
        files.Rows("marcajes.csv").Select(static row => row["employee.number"]).Distinct().ShouldBe(["001", "003"]);

        // The cut is of the workers of the export, those who left included, and of no one else (04 REP-028: "el manifiesto declara los cortes").
        export.Cut.Keys.ShouldBe([Ana, Beto, Carla], ignoreOrder: true);
        export.Cut[Beto].LastSeq.ShouldBe(3);
    }

    [Fact]
    [Trait("RF", "RF-AUT-001")]
    public async Task Without_work_sites_the_export_holds_every_worker_of_the_employer_with_each_adscription_and_each_day_wherever_it_was()
    {
        var (export, files) = await GenerateAsync(Plan());

        files.Rows("trabajadores.csv").Select(static row => (row["employee.number"], row["workSite.code"], row["assignment.start"], row["assignment.end"]))
            .ShouldBe(
            [
                ("001", "MTY", "2020-01-01", ""),
                ("002", "MTY", "2021-05-01", "2027-03-15"),
                ("003", "TIJ", "2019-01-01", "2027-03-09"),
                ("003", "MTY", "2027-03-10", ""),
                ("004", "TIJ", "2022-01-01", ""),
            ]);
        files.Rows("jornadas.csv").Select(static row => (row["employee.number"], row["workday.date"], row["workSite.code"], row["employer.registrationNumber"]))
            .ShouldBe(
            [
                ("001", "2027-03-03", "MTY", "Y9876543210"),
                ("001", "2027-03-31", "MTY", "Y9876543210"),
                ("002", "2027-03-10", "MTY", "Y9876543210"),
                ("003", "2027-03-05", "TIJ", "Y1234567890"),
                ("003", "2027-03-12", "MTY", "Y9876543210"),
                ("004", "2027-03-05", "TIJ", "Y1234567890"),
            ]);
        export.Cut.Keys.ShouldBe([Ana, Beto, Carla, Diego], ignoreOrder: true);
    }

    [Fact]
    [Trait("RF", "RF-AUT-001")]
    public async Task An_export_of_some_workers_holds_only_them_and_reads_the_cut_of_only_them()
    {
        var (export, files) = await GenerateAsync(Plan(employees: [Beto]));

        foreach (var file in new[] { "jornadas.csv", "marcajes.csv", "trabajadores.csv" })
        {
            files.Rows(file).ShouldAllBe(row => row["employee.number"] == "002", file);
        }

        files.Rows("trabajadores.csv").Count.ShouldBe(1);
        export.Cut.Keys.ShouldBe([Beto]);
        sources.Attendance.Asked.ShouldAllBe(asked => asked.Employee == Beto, "the facts of the others are not even read");
    }

    [Fact]
    [Trait("RF", "RF-AUT-002")]
    public async Task RF_AUT_002_CA1_each_workday_has_its_start_and_end_in_iso_8601_with_offset_in_the_zone_of_reference_and_in_that_of_each_capture()
    {
        var (_, files) = await GenerateAsync(Plan(workSites: [Monterrey]));

        var ana = files.Rows("jornadas.csv")[0];
        ana["workday.referenceTimeZone"].ShouldBe(Mty);
        ana["workday.start"].ShouldBe("2027-03-03T09:00:00-06:00");
        ana["workday.end"].ShouldBe("2027-03-03T18:00:00-06:00");

        // Ana clocked in from a browser in Tijuana and out in Monterrey: each local time is of the zone where its punch was captured (Z6).
        ana["workday.startLocal"].ShouldBe("2027-03-03T07:00:00-08:00");
        ana["workday.endLocal"].ShouldBe("2027-03-03T18:00:00-06:00");
        ana["workday.workMode"].ShouldBe("OnSite");
        ana["workday.dayKind"].ShouldBe("Workday");
        (ana["workday.scheduledMinutes"], ana["workday.effectiveMinutes"], ana["workday.ordinaryMinutes"], ana["workday.excessOverAgreedMinutes"])
            .ShouldBe(("480", "480", "450", "30"));
        (ana["workday.computableBreakMinutes"], ana["workday.nonComputableBreakMinutes"]).ShouldBe(("30", "60"));
        ana["workday.flags"].ShouldBe("Corrected|NoAgreement");
        (ana["workday.noAgreement"], ana["workday.exempt"]).ShouldBe(("true", "false"));

        // A workday still open has its start and an empty end; its local start, without a punch at that instant, is in the zone of reference.
        var beto = files.Rows("jornadas.csv")[2];
        (beto["workday.start"], beto["workday.end"], beto["workday.startLocal"], beto["workday.endLocal"])
            .ShouldBe(("2027-03-10T08:00:00-06:00", "", "2027-03-10T08:00:00-06:00", ""));
        beto["workday.flags"].ShouldBe("Open");
    }

    [Fact]
    [Trait("RF", "RF-AUT-002")]
    public async Task A_punch_is_of_the_workday_the_reassignment_or_the_calculation_gave_it_or_of_its_local_date_and_only_the_period_and_the_employer_count()
    {
        var (_, files) = await GenerateAsync(Plan(workSites: [Monterrey]));

        var ana = files.Rows("marcajes.csv").Where(static row => row["employee.number"] == "001").ToList();

        // The night punch at 01:00 of 1 March is of the workday of 28 February (the calculation put it there, its local date alone would take it into
        // March) and the punch at 00:30 of 1 April is of the workday of 31 March (its local date alone would leave it out). The reassignment wins over
        // a calculation that has not seen it yet (RN-160), and the punch under another employer and Carla's punch in Tijuana are not in it.
        ana.Select(static row => (row["punch.folio"], row["punch.workdayDate"], row["punch.type"]))
            .ShouldBe(
            [
                (punch.ClockIn.Folio, "2027-03-03", "ClockIn"),
                (punch.ClockOut.Folio, "2027-03-03", "ClockOut"),
                (punch.Uncalculated.Folio, "2027-03-31", "ClockIn"),
                (punch.AfterMidnight.Folio, "2027-03-31", "ClockOut"),
                (punch.Reassigned.Folio, "2027-03-31", "ClockOut"),
            ]);
        var first = ana[0];
        first["punch.at"].ShouldBe("2027-03-03T09:00:00-06:00");
        first["punch.atLocal"].ShouldBe("2027-03-03T07:00:00-08:00");
        first["punch.captureTimeZone"].ShouldBe(Tij);
        first["punch.receivedAt"].ShouldBe("2027-03-03T09:00:02-06:00");
        (first["punch.timeSource"], first["punch.timeEvidenceStatus"], first["punch.channel"], first["punch.verificationOutcome"])
            .ShouldBe(("ServerReceipt", "Certified", "Web", "Passed"));
        (first["punch.status"], first["punch.corrected"], first["punch.disputed"], first["punch.capturedOffline"]).ShouldBe(("Valid", "false", "false", "false"));
        (first["punch.municipalityCode"], first["punch.deviceClock"], first["punch.breakType"]).ShouldBe(("19039", "", ""));

        // The punches are read around the period, and the workdays around it say which of them are of another date.
        var asked = sources.TimeTracking.Asked.First(asked => asked.Employee == Ana).Interval;
        asked.ShouldBe(new Interval(Instant.FromUtc(2027, 2, 27, 0, 0), Instant.FromUtc(2027, 4, 3, 0, 0)));
        sources.Attendance.Asked.ShouldContain((Ana, new DateInterval(new LocalDate(2027, 2, 27), new LocalDate(2027, 4, 2))));
    }

    [Fact]
    [Trait("RF", "RF-AUT-002")]
    [Trait("PRV", "PRV-035")]
    public async Task RF_AUT_002_CA2_by_default_the_exact_coordinates_are_neither_read_nor_written()
    {
        var (_, files) = await GenerateAsync(Plan(workSites: [Monterrey]));

        sources.TimeTracking.Asked.ShouldAllBe(static asked => !asked.WithCoordinates, "the source does not even decrypt them");
        files.Rows("marcajes.csv").ShouldAllBe(static row => row["punch.latitude"] == string.Empty && row["punch.longitude"] == string.Empty);
    }

    [Fact]
    [Trait("RF", "RF-AUT-002")]
    [Trait("PRV", "PRV-035")]
    public async Task RF_AUT_002_CA2_the_exact_coordinates_are_read_and_written_only_into_the_punches_when_the_request_included_them()
    {
        var (_, files) = await GenerateAsync(Plan(workSites: [Monterrey], coordinates: true));

        var first = files.Rows("marcajes.csv")[0];
        (first["punch.latitude"], first["punch.longitude"]).ShouldBe(("25.6866", "-100.3161"), "a negative number is written as it is, not as a formula");

        // The workdays read the punches only for the zone of their capture, never their coordinates.
        sources.TimeTracking.Asked.Count(static asked => asked.WithCoordinates).ShouldBe(3, "Ana, Beto and Carla in the file of punches");
        sources.TimeTracking.Asked.Count(static asked => !asked.WithCoordinates).ShouldBe(3, "Ana, Beto and Carla in the file of workdays");
    }

    [Fact]
    public async Task Each_file_is_written_in_the_order_of_the_template_committed_closed_and_described_by_the_hash_and_size_of_its_bytes_and_its_rows()
    {
        var (export, files) = await GenerateAsync(Plan(workSites: [Monterrey]));

        files.Opened.ShouldBe(
        [
            ("jornadas.csv", AuthorityExportGenerator.CsvContentType),
            ("marcajes.csv", AuthorityExportGenerator.CsvContentType),
            ("trabajadores.csv", AuthorityExportGenerator.CsvContentType),
        ]);
        export.Files.Select(static file => (file.FileName, file.RowCount)).ShouldBe([("jornadas.csv", 4), ("marcajes.csv", 6), ("trabajadores.csv", 3)]);
        foreach (var file in export.Files)
        {
            var written = files.Written[file.FileName];
            written.Closed.ShouldBeTrue(file.FileName);
            file.Sha256.ShouldBe(SHA256.HashData(written.Bytes), file.FileName);
            file.SizeBytes.ShouldBe(written.Bytes.LongLength, file.FileName);
            file.ContentType.ShouldBe("text/csv; charset=utf-8");
            files.Rows(file.FileName).Count.ShouldBe(file.RowCount);
        }

        files.Committed.ShouldBe(["jornadas.csv", "marcajes.csv", "trabajadores.csv"], "each one once complete, before it is closed");
        export.RowCount.ShouldBe(13);
    }

    [Fact]
    public async Task A_read_that_fails_half_way_leaves_its_file_closed_and_not_committed_and_the_failure_as_it_was()
    {
        var plan = Plan(workSites: [Monterrey]) with
        {
            Template = new ExportTemplateDefinition(
                [ExportSources.File("trabajadores", ExportVocabulary.Employees), ExportSources.File("marcajes", ExportVocabulary.Punches)]),
        };
        var broken = new InvalidOperationException("The punches cannot be read.");
        sources.TimeTracking.Failure = broken;
        var files = new ExportFiles();

        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => Generator(sources).GenerateAsync(plan, files.Open, TestContext.Current.CancellationToken));

        thrown.ShouldBeSameAs(broken);
        files.Opened.Select(static opened => opened.Name).ShouldBe(["trabajadores.csv", "marcajes.csv"]);
        files.Committed.ShouldBe(["trabajadores.csv"], "the file of the workers was complete; the job deletes it (part 29g-3)");
        files.Written["marcajes.csv"].Closed.ShouldBeTrue();
        files.Written["marcajes.csv"].Bytes.ShouldNotBeEmpty("control: its header was flushed to the upload, which is why only a commit makes a file");
    }

    [Fact]
    public async Task The_relations_are_read_in_pages_of_200_workers_and_the_cut_and_the_names_of_each_page_at_once()
    {
        var many = new ExportSources(Profile);
        for (var index = 1; index <= 450; index++)
        {
            var employee = EmployeeId.From(Guid.Parse($"0199d000-0000-7000-8000-{index:000000000000}"));
            many.Add(new EmployerEmployment(employee, Guid.CreateVersion7(), $"{index:0000}", new LocalDate(2020, 1, 1), null, [Adscription(Monterrey, 2020, null)]));
            many.Ledger.Heads[employee] = new ChainCut(index, new byte[32]);
        }

        many.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        var files = new ExportFiles();
        var plan = new AuthorityExportPlan(
            Employer,
            new HashSet<Guid>(),
            new HashSet<EmployeeId>(),
            March,
            false,
            new ExportTemplateDefinition([ExportSources.File("trabajadores", ExportVocabulary.Employees)]));

        var export = await Generator(many).GenerateAsync(plan, files.Open, TestContext.Current.CancellationToken);

        files.Rows("trabajadores.csv").Select(static row => row["employee.number"]).ShouldBe(Enumerable.Range(1, 450).Select(static index => $"{index:0000}"));
        many.Organization.Pages.Select(static page => page.After?.Value.ToString()[^4..]).ShouldBe([null, "0200", "0400", "0450"], "an empty page is the end");
        many.Organization.Pages.ShouldAllBe(static page => page.Limit == 200 && page.Dates == March);
        many.Ledger.Asked.ShouldBe([200, 200, 50]);
        many.Organization.NamesAsked.ShouldBe([200, 200, 50]);
        many.Organization.LabelsAsked.ShouldBe([Monterrey], "each work site is read once per export");
        export.Cut.Count.ShouldBe(450);
    }

    [Fact]
    public async Task A_file_in_a_format_this_deployment_does_not_write_fails_with_its_code_before_anything_is_written()
    {
        // The PDF waits for part 29h-2 (D62); the CSV and the XLSX before it are not written either.
        var plan = Plan() with
        {
            Template = new ExportTemplateDefinition(
            [
                ExportSources.File("jornadas", ExportVocabulary.Workdays),
                ExportSources.File("hoja", ExportVocabulary.Workdays, ExportFileFormat.Xlsx),
                ExportSources.File("pdf", ExportVocabulary.Workdays, ExportFileFormat.Pdf),
            ]),
        };
        var files = new ExportFiles();

        var failure = await Should.ThrowAsync<ExportGenerationException>(
            () => Generator(sources).GenerateAsync(plan, files.Open, TestContext.Current.CancellationToken));

        failure.Code.ShouldBe(ExportGenerationErrors.FormatNotSupported);
        failure.Message.ShouldBe("The export file pdf is a Pdf; this deployment writes CSV and XLSX files only.");
        files.Opened.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_xlsx_file_of_the_template_is_written_with_its_extension_and_type_and_says_cell_by_cell_what_its_csv_says()
    {
        sources.Ledger.Chain(Ana, 1, 2, 3, 4, 5, 6, 7);
        sources.Ledger.Chain(Carla, 1, 2);
        var csv = await GenerateAsync(Plan(workSites: [Monterrey], coordinates: true));
        var plan = Plan(workSites: [Monterrey], coordinates: true) with
        {
            Template = new ExportTemplateDefinition(
            [
                ExportSources.File("jornadas", ExportVocabulary.Workdays, ExportFileFormat.Xlsx),
                ExportSources.File("marcajes", ExportVocabulary.Punches, ExportFileFormat.Xlsx, withReferences: true),
                ExportSources.File("trabajadores", ExportVocabulary.Employees),
            ]),
        };
        var withReferences = plan with
        {
            Template = new ExportTemplateDefinition([ExportSources.File("marcajes", ExportVocabulary.Punches, withReferences: true)]),
        };
        var csvWithReferences = await GenerateAsync(withReferences);

        var (export, files) = await GenerateAsync(plan);

        files.Opened.ShouldBe(
        [
            ("jornadas.xlsx", AuthorityExportGenerator.XlsxContentType),
            ("marcajes.xlsx", AuthorityExportGenerator.XlsxContentType),
            ("trabajadores.csv", AuthorityExportGenerator.CsvContentType),
        ]);
        AuthorityExportGenerator.XlsxContentType.ShouldBe("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        export.Files.Select(static file => (file.FileName, file.ContentType, file.RowCount)).ShouldBe(
        [
            ("jornadas.xlsx", AuthorityExportGenerator.XlsxContentType, 4),
            ("marcajes.xlsx", AuthorityExportGenerator.XlsxContentType, 6),
            ("trabajadores.csv", AuthorityExportGenerator.CsvContentType, 3),
        ]);
        files.Committed.ShouldBe(["jornadas.xlsx", "marcajes.xlsx", "trabajadores.csv"]);
        foreach (var file in export.Files)
        {
            var written = files.Written[file.FileName];
            written.Closed.ShouldBeTrue(file.FileName);
            file.Sha256.ShouldBe(SHA256.HashData(written.Bytes), file.FileName);
            file.SizeBytes.ShouldBe(written.Bytes.LongLength, file.FileName);
        }

        // Each sheet is named after its file, has the headers of the CSV and, cell by cell, says what the CSV says, a date as a date, minutes as numbers
        // and a coordinate as a number, the instants with their offsets and the references to the chain as text.
        Same(files.Written["jornadas.xlsx"].Bytes, "jornadas", csv.Files.Written["jornadas.csv"].Bytes);
        Same(files.Written["marcajes.xlsx"].Bytes, "marcajes", csvWithReferences.Files.Written["marcajes.csv"].Bytes);
        var workdays = Xlsx.Read(files.Written["jornadas.xlsx"].Bytes);
        var (headers, workday) = (workdays.Rows[0].Select(static cell => cell.Value).ToList(), workdays.Rows[1]);
        workday[headers.IndexOf("workday.date")].IsNumber.ShouldBeTrue();
        workday[headers.IndexOf("workday.effectiveMinutes")].IsNumber.ShouldBeTrue();
        workday[headers.IndexOf("workday.exempt")].Type.ShouldBe("b");
        workday[headers.IndexOf("workday.start")].IsText.ShouldBeTrue();
        var punches = Xlsx.Read(files.Written["marcajes.xlsx"].Bytes);
        var punchHeaders = punches.Rows[0].Select(static cell => cell.Value).ToList();
        var latitude = punchHeaders.IndexOf("punch.latitude");
        punches.Rows.Skip(1).ShouldAllBe(row => row[latitude].IsNumber || row[latitude].Value == null);
        punches.Rows.Skip(1).ShouldContain(row => row[latitude].IsNumber, "the coordinates were asked for");
        punches.Rows.Skip(1).ShouldAllBe(row => row[punchHeaders.IndexOf(ExportVocabulary.PunchEntryHash)].IsText);
        export.RowCount.ShouldBe(13);
    }

    [Fact]
    public async Task An_xlsx_file_with_more_rows_than_a_sheet_holds_fails_with_its_code_and_is_not_committed()
    {
        var plan = Plan(workSites: [Monterrey]) with
        {
            Template = new ExportTemplateDefinition(
            [
                ExportSources.File("trabajadores", ExportVocabulary.Employees, ExportFileFormat.Xlsx),
                ExportSources.File("marcajes", ExportVocabulary.Punches, ExportFileFormat.Xlsx),
            ]),
        };
        var files = new ExportFiles();
        var generator = new AuthorityExportGenerator(sources.Organization, sources.Attendance, sources.TimeTracking, sources.Ledger) { MaxSheetRows = 5 };

        var failure = await Should.ThrowAsync<ExportGenerationException>(
            () => generator.GenerateAsync(plan, files.Open, TestContext.Current.CancellationToken));

        (failure.Code, failure.Message).ShouldBe((ExportGenerationErrors.FileTooLarge, "The export file marcajes has more than the 5 rows a sheet holds."));
        files.Opened.Select(static opened => opened.Name).ShouldBe(["trabajadores.xlsx", "marcajes.xlsx"]);
        files.Committed.ShouldBe(["trabajadores.xlsx"], "3 workers fit; the 6 punches do not, and their file is closed without its commit");
        files.Written["marcajes.xlsx"].Closed.ShouldBeTrue();
        ExportGenerationErrors.FileTooLarge.Length.ShouldBeLessThanOrEqualTo(64, "it fits in rep.ExportJob.ErrorCode");
    }

    [Fact]
    public async Task An_employer_that_is_no_longer_of_the_tenant_fails_with_its_code_before_anything_is_written()
    {
        var files = new ExportFiles();

        var failure = await Should.ThrowAsync<ExportGenerationException>(
            () => Generator(sources).GenerateAsync(Plan() with { EmployerId = OtherEmployer }, files.Open, TestContext.Current.CancellationToken));

        failure.Code.ShouldBe(ExportGenerationErrors.EmployerNotFound);
        files.Opened.ShouldBeEmpty();
    }

    [Fact]
    [Trait("RF", "RF-AUT-002")]
    public async Task A_template_with_the_references_writes_the_entryHash_the_chain_stores_for_each_punch_and_for_the_punches_of_each_workday()
    {
        sources.Ledger.Chain(Ana, 1, 2, 3, 4, 5, 6, 7);
        sources.Ledger.Chain(Carla, 1, 2);

        var (export, files) = await GenerateAsync(Plan(workSites: [Monterrey]) with { Template = ExportSources.EveryFieldWithReferences });

        // Each punch written: the hash of the entry of its LedgerSeq as the chain stores it, in lowercase hexadecimal (as the entry_hash of 30e).
        files.Rows("marcajes.csv").Select(static row => (row["employee.number"], row["punch.folio"], row["punch.entryHash"])).ShouldBe(
        [
            ("001", punch.ClockIn.Folio, Hex(Ana, 1)),
            ("001", punch.ClockOut.Folio, Hex(Ana, 2)),
            ("001", punch.Uncalculated.Folio, Hex(Ana, 4)),
            ("001", punch.AfterMidnight.Folio, Hex(Ana, 7)),
            ("001", punch.Reassigned.Folio, Hex(Ana, 5)),
            ("003", "J-00002-00000", Hex(Carla, 2)),
        ]);

        // Each workday: those of the punches the calculation put in it; one without punches (Beto's open day, Carla's) references none.
        files.Rows("jornadas.csv").Select(static row => (row["employee.number"], row["workday.date"], row["workday.entryHashes"])).ShouldBe(
        [
            ("001", "2027-03-03", $"{Hex(Ana, 1)}|{Hex(Ana, 2)}"),
            ("001", "2027-03-31", Hex(Ana, 7)),
            ("002", "2027-03-10", string.Empty),
            ("003", "2027-03-12", string.Empty),
        ]);

        // The seqs of the rows, by worker, which the package carries (ChainEvidenceRequest.ReferencedSeqs): not Ana's seq 3 (28 February) nor her seq 6
        // (another employer), which no row names; each read is of one worker and only for the files with the column.
        export.References.Keys.ShouldBe([Ana, Carla], ignoreOrder: true);
        export.References[Ana].ShouldBe([1, 2, 4, 5, 7]);
        export.References[Carla].ShouldBe([2]);
        sources.Ledger.AskedHashes.Select(static asked => (asked.Employee, string.Join(',', asked.Seqs)))
            .ShouldBe([(Ana, "1,2,7"), (Ana, "1,2,4,5,7"), (Carla, "2")]);
    }

    [Fact]
    public async Task Without_a_column_of_references_no_entryHash_is_read_and_nothing_is_referenced()
    {
        var (export, files) = await GenerateAsync(Plan(workSites: [Monterrey]));

        files.Rows("marcajes.csv")[0].ContainsKey(ExportVocabulary.PunchEntryHash).ShouldBeFalse("control: EveryField leaves the references out");
        sources.Ledger.AskedHashes.ShouldBeEmpty();
        export.References.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_references_of_a_workday_are_every_punch_in_it_the_invalidated_ones_included_in_ascending_seq_and_once_each()
    {
        var closing = ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 3, 20, 23, 0), Mty, Mty, PunchTypeCode.ClockOut, seq: 9);
        var opening = ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 3, 20, 14, 0), Mty, Mty, seq: 8);
        var invalidated = opening with { Punch = opening.Punch with { Status = PunchStatusCode.Invalidated } };
        sources.TimeTracking.Add(Ana, closing);
        sources.TimeTracking.Add(Ana, invalidated);
        sources.Attendance.Add(Ana, ExportFacts.Workday(
            new LocalDate(2027, 3, 20), Employer, Monterrey, Mty, closing.Punch.At, closing.Punch.At,
            [closing.Punch.PunchId, invalidated.Punch.PunchId, closing.Punch.PunchId]));
        sources.Ledger.Chain(Ana, 1, 2, 7, 8, 9);
        var plan = Plan(workSites: [Monterrey]) with
        {
            Template = new ExportTemplateDefinition([ExportSources.File("jornadas", ExportVocabulary.Workdays, withReferences: true)]),
        };

        var (export, files) = await GenerateAsync(plan);

        files.Rows("jornadas.csv").Single(static row => row["workday.date"] == "2027-03-20")["workday.entryHashes"]
            .ShouldBe($"{Hex(Ana, 8)}|{Hex(Ana, 9)}", "the order of the chain, not that of the calculation, and the invalidated punch too");
        export.References[Ana].ShouldBe([1, 2, 7, 8, 9]);
    }

    [Fact]
    public async Task More_references_than_a_read_takes_are_read_in_ascending_pages_of_at_most_1000_distinct_seqs_and_merged()
    {
        // Ana's 2,500 more punches of March (seqs 100 to 2599, one each 15 minutes from the 5th): with her 5 of the world in the period, 2,505 references,
        // more than two reads of IIntegrityLedger.MaxEntryHashes (MINOR of the review of #363).
        var start = Instant.FromUtc(2027, 3, 5, 15, 0);
        var many = Enumerable.Range(0, 2500)
            .Select(index => ExportFacts.Punch(Employer, Monterrey, start + Duration.FromMinutes(15 * index), Mty, Mty, seq: 100 + index))
            .ToList();
        foreach (var each in many)
        {
            sources.TimeTracking.Add(Ana, each);
        }

        sources.Ledger.Chain(Ana, [1, 2, 4, 5, 7, .. many.Select(static each => each.LedgerSeq)]);
        sources.Ledger.Chain(Carla, 2);
        sources.Ledger.Heads[Ana] = new ChainCut(2599, new byte[32]);
        var plan = Plan(workSites: [Monterrey]) with
        {
            Template = new ExportTemplateDefinition([ExportSources.File("marcajes", ExportVocabulary.Punches, withReferences: true)]),
        };

        var (export, files) = await GenerateAsync(plan);

        long[] expected = [1, 2, 4, 5, 7, .. Enumerable.Range(100, 2500).Select(static seq => (long)seq)];
        var pages = sources.Ledger.AskedHashes.Where(asked => asked.Employee == Ana).Select(static asked => asked.Seqs).ToList();
        pages.Select(static page => page.Length).ShouldBe([1000, 1000, 505], "three reads, none of more than 1000 seqs");
        pages.ShouldAllBe(page => page.Distinct().Count() == page.Length, "each read asks a seq once");
        pages.SelectMany(static page => page).ShouldBe(expected, "the pages are the seqs in ascending order, each in one page");
        export.References[Ana].ShouldBe(expected);

        // Every row has the hash of its own seq, whichever page read it.
        var rows = files.Rows("marcajes.csv").Where(static row => row["employee.number"] == "001").ToList();
        rows.Count.ShouldBe(expected.Length);
        rows.Select(static row => row["punch.entryHash"]).Order(StringComparer.Ordinal)
            .ShouldBe(expected.Select(seq => Hex(Ana, seq)).Order(StringComparer.Ordinal));
        rows.Single(row => row["punch.folio"] == many[1000].Folio)["punch.entryHash"].ShouldBe(Hex(Ana, 1100), "a seq of the second page");
        rows.Single(row => row["punch.folio"] == many[^1].Folio)["punch.entryHash"].ShouldBe(Hex(Ana, 2599), "the last seq, of the third page");
    }

    [Fact]
    public async Task A_punch_whose_entry_the_chain_does_not_have_fails_as_an_integrity_incident_instead_of_writing_an_empty_reference()
    {
        sources.Ledger.Chain(Ana, 1, 2, 4, 5, 7);
        var plan = Plan(workSites: [Monterrey]) with
        {
            Template = new ExportTemplateDefinition([ExportSources.File("marcajes", ExportVocabulary.Punches, withReferences: true)]),
        };

        var failure = await Should.ThrowAsync<EvidenceIntegrityException>(() => GenerateAsync(plan));

        (failure.Employee, failure.Seq, failure.Day).ShouldBe((Carla, 2L, (LocalDate?)null));
        failure.Message.Contains(Carla.Value.ToString(), StringComparison.OrdinalIgnoreCase).ShouldBeFalse("no personal data, not even the id of the worker, in the message");
    }

    [Fact]
    public async Task A_workday_with_a_punch_outside_the_read_of_its_punches_fails_instead_of_writing_its_references_without_it()
    {
        sources.Attendance.Add(Ana, ExportFacts.Workday(
            new LocalDate(2027, 3, 20), Employer, Monterrey, Mty, Instant.FromUtc(2027, 3, 20, 14, 0), null, [Guid.CreateVersion7()]));
        sources.Ledger.Chain(Ana, 1, 2, 3, 4, 5, 6, 7);
        var plan = Plan(workSites: [Monterrey]) with
        {
            Template = new ExportTemplateDefinition([ExportSources.File("jornadas", ExportVocabulary.Workdays, withReferences: true)]),
        };

        (await Should.ThrowAsync<InvalidOperationException>(() => GenerateAsync(plan))).Message.ShouldContain("entryHash");
    }

    [Fact]
    public void The_number_of_a_worker_is_that_of_the_relation_in_force_on_the_day_or_of_the_latest_one()
    {
        var worker = new AuthorityExportGenerator.ExportWorker(
            Ana,
            [
                new EmployerEmployment(Ana, Guid.CreateVersion7(), "A-1", new LocalDate(2020, 1, 1), new LocalDate(2027, 3, 9), []),
                new EmployerEmployment(Ana, Guid.CreateVersion7(), "A-2", new LocalDate(2027, 3, 20), null, []),
            ]);

        worker.NumberOn(new LocalDate(2027, 3, 9)).ShouldBe("A-1");
        worker.NumberOn(new LocalDate(2027, 3, 20)).ShouldBe("A-2");
        worker.NumberOn(new LocalDate(2027, 3, 15)).ShouldBe("A-2", "between relations, the latest one");
    }

    private static string Hex(EmployeeId employee, long seq) => Convert.ToHexStringLower(LedgerDouble.HashOf(employee, seq));

    private static AuthorityExportGenerator Generator(ExportSources sources) =>
        new(sources.Organization, sources.Attendance, sources.TimeTracking, sources.Ledger);

    private static AuthorityExportPlan Plan(Guid[]? workSites = null, EmployeeId[]? employees = null, bool coordinates = false) =>
        new(Employer, (workSites ?? []).ToHashSet(), (employees ?? []).ToHashSet(), March, coordinates, ExportSources.EveryField);

    private static AdscriptionPeriod Adscription(Guid workSite, int fromYear, LocalDate? to, LocalDate? from = null) =>
        new(workSite, workSite == Tijuana ? Tij : Mty, from ?? new LocalDate(fromYear, 1, 1), to);

    private static ExportSources World(out WorldPunches punches)
    {
        var world = new ExportSources(Profile);
        world.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        world.Organization.Labels[Tijuana] = new WorkSiteLabel(Tijuana, "TIJ", "Planta Tijuana");

        world.Add(new EmployerEmployment(Ana, Guid.CreateVersion7(), "001", new LocalDate(2020, 1, 1), null, [Adscription(Monterrey, 2020, null)]), "Ana Torres");
        world.Add(
            new EmployerEmployment(Beto, Guid.CreateVersion7(), "002", new LocalDate(2021, 5, 1), new LocalDate(2027, 3, 15),
                [Adscription(Monterrey, 2021, new LocalDate(2027, 3, 16), new LocalDate(2021, 5, 1))]),
            "Beto Ruiz");
        world.Add(
            new EmployerEmployment(Carla, Guid.CreateVersion7(), "003", new LocalDate(2019, 1, 1), null,
                [Adscription(Tijuana, 2019, new LocalDate(2027, 3, 10)), Adscription(Monterrey, 2027, null, new LocalDate(2027, 3, 10))]),
            "Carla Díaz");
        world.Add(new EmployerEmployment(Diego, Guid.CreateVersion7(), "004", new LocalDate(2022, 1, 1), null, [Adscription(Tijuana, 2022, null)]), "Diego Luna");

        // Ana: in on 3 March from a browser in Tijuana, out in Monterrey; a night punch at 01:00 of 1 March that the calculation put on 28 February; a
        // punch of 31 March that the calculation has not seen yet; a punch at 00:30 of 1 April that the calculation put on 31 March; a punch of 1 April
        // that a correction reassigned to 31 March while the calculation still has it on 1 April; a punch under another employer.
        punches = new WorldPunches(
            ExportFacts.Punch(
                Employer, Monterrey, Instant.FromUtc(2027, 3, 3, 15, 0), Tij, Mty, coordinates: new PunchCoordinates(25.6866m, -100.3161m, 12, false, false), seq: 1),
            ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 3, 4, 0, 0), Mty, Mty, PunchTypeCode.ClockOut, seq: 2),
            ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 3, 1, 7, 0), Mty, Mty, PunchTypeCode.ClockOut, seq: 3),
            ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 4, 1, 3, 0), Mty, Mty, seq: 4),
            ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 4, 1, 7, 0), Mty, Mty, PunchTypeCode.ClockOut, new LocalDate(2027, 3, 31), seq: 5),
            ExportFacts.Punch(OtherEmployer, Monterrey, Instant.FromUtc(2027, 3, 20, 15, 0), Mty, Mty, seq: 6),
            ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 4, 1, 6, 30), Mty, Mty, PunchTypeCode.ClockOut, seq: 7));
        foreach (var each in new[]
            {
                punches.ClockIn, punches.ClockOut, punches.Night, punches.Uncalculated, punches.Reassigned, punches.OtherEmployer, punches.AfterMidnight,
            })
        {
            world.TimeTracking.Add(Ana, each);
        }

        world.Attendance.Add(Ana, ExportFacts.Workday(
            new LocalDate(2027, 3, 3), Employer, Monterrey, Mty, Instant.FromUtc(2027, 3, 3, 15, 0), Instant.FromUtc(2027, 3, 4, 0, 0),
            [punches.ClockIn.Punch.PunchId, punches.ClockOut.Punch.PunchId], WorkdayStates.Corrected | WorkdayStates.NoAgreement));
        world.Attendance.Add(Ana, ExportFacts.Workday(
            new LocalDate(2027, 2, 28), Employer, Monterrey, Mty, Instant.FromUtc(2027, 2, 28, 20, 0), Instant.FromUtc(2027, 3, 1, 7, 0),
            [punches.Night.Punch.PunchId]));
        world.Attendance.Add(Ana, ExportFacts.Workday(
            new LocalDate(2027, 3, 31), Employer, Monterrey, Mty, Instant.FromUtc(2027, 4, 1, 0, 0), Instant.FromUtc(2027, 4, 1, 6, 30),
            [punches.AfterMidnight.Punch.PunchId]));
        world.Attendance.Add(Ana, ExportFacts.Workday(
            new LocalDate(2027, 4, 1), Employer, Monterrey, Mty, Instant.FromUtc(2027, 4, 1, 7, 0), null, [punches.Reassigned.Punch.PunchId], WorkdayStates.Open));

        // Beto: a workday still open on the 10th. Carla: a day in Tijuana before her transfer and one in Monterrey after it. Diego: Tijuana.
        world.Attendance.Add(Beto, ExportFacts.Workday(
            new LocalDate(2027, 3, 10), Employer, Monterrey, Mty, Instant.FromUtc(2027, 3, 10, 14, 0), null, flags: WorkdayStates.Open));
        world.Attendance.Add(Carla, ExportFacts.Workday(
            new LocalDate(2027, 3, 5), Employer, Tijuana, Tij, Instant.FromUtc(2027, 3, 5, 16, 0), Instant.FromUtc(2027, 3, 6, 0, 0)));
        world.Attendance.Add(Carla, ExportFacts.Workday(
            new LocalDate(2027, 3, 12), Employer, Monterrey, Mty, Instant.FromUtc(2027, 3, 12, 14, 0), Instant.FromUtc(2027, 3, 12, 22, 0)));
        world.Attendance.Add(Diego, ExportFacts.Workday(
            new LocalDate(2027, 3, 5), Employer, Tijuana, Tij, Instant.FromUtc(2027, 3, 5, 16, 0), Instant.FromUtc(2027, 3, 6, 0, 0)));
        world.TimeTracking.Add(Carla, ExportFacts.Punch(Employer, Tijuana, Instant.FromUtc(2027, 3, 5, 16, 0), Tij, Tij, seq: 1));
        world.TimeTracking.Add(Carla, ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 3, 12, 14, 0), Mty, Mty, seq: 2));

        world.Ledger.Heads[Ana] = new ChainCut(7, new byte[32]);
        world.Ledger.Heads[Beto] = new ChainCut(3, new byte[32]);
        world.Ledger.Heads[Carla] = new ChainCut(5, new byte[32]);
        world.Ledger.Heads[Diego] = new ChainCut(2, new byte[32]);
        return world;
    }

    private async Task<(GeneratedAuthorityExport Export, ExportFiles Files)> GenerateAsync(AuthorityExportPlan plan)
    {
        var files = new ExportFiles();
        var export = await Generator(sources).GenerateAsync(plan, files.Open, TestContext.Current.CancellationToken);
        return (export, files);
    }

    // The sheet of an XLSX file, named after its file, says cell by cell what the CSV of the same file says (Xlsx.AsCsvText reads each cell from its XML).
    private static void Same(byte[] xlsx, string name, byte[] csv)
    {
        var sheet = Xlsx.Read(xlsx);
        sheet.Name.ShouldBe(name);
        var rows = Csv.Read(csv);
        var headers = sheet.Rows[0].Select(static cell => cell.Value ?? string.Empty).ToList();
        headers.ShouldBe(rows[0].Keys);
        sheet.Rows.Count.ShouldBe(rows.Count + 1);
        for (var index = 0; index < rows.Count; index++)
        {
            sheet.Rows[index + 1].Select(static cell => cell.AsCsvText()).ShouldBe(rows[index].Values, $"{name} row {index + 1}");
        }

        sheet.Rows.SelectMany(static cells => cells).ShouldAllBe(static cell => !cell.Formula);
    }

    /// <summary>Ana's punches.</summary>
    private sealed record WorldPunches(
        PunchForExport ClockIn,
        PunchForExport ClockOut,
        PunchForExport Night,
        PunchForExport Uncalculated,
        PunchForExport Reassigned,
        PunchForExport OtherEmployer,
        PunchForExport AfterMidnight);
}
