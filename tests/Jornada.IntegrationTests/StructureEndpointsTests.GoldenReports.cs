using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Tests.Metrics;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-091 end to end (BLK-F1-032 part 32h): the golden set of 04 §3.0 that the unit tests of 32a compute (<see cref="LeonMarch2027"/>, work site León, 85
/// workers, March) written in <c>rep.DailyEmployeeFact</c> of SQL Server and read through the API: each MET of <c>met/v1</c> of REP-005, REP-010 and REP-019
/// with its <c>n_prov</c> and <c>n_disp</c>, the matrix of REP-004 with its totals by date, and the CSV of each one with the same figures as the screen,
/// within the scope of each role, in the server. Synthetic names and ids (11 §3.4).
/// </summary>
/// <remarks>
/// SUPUESTO: the dates go in March 2021, the twin of March 2027 (both years start on a Friday and neither is a leap year, so each date falls on the same
/// weekday): the export asks for a recent authentication against the clock of the API, which must then be the real one, and March 2027 is not closed yet
/// for it. The figures do not depend on the year: the closing of the evaluation (<c>CERR</c>) and the cut of MET-045 only ask for the month to be past, and
/// the weeks (the only reading of the regulatory catalogue by date) are not asked for.
/// </remarks>
public abstract partial class StructureEndpointsTests
{
    private protected const string GoldenRange = "?from=2021-03-01&to=2021-03-31";

    /// <summary>The metrics of REP-019 without a source in BLK-F1-032 (S2).</summary>
    private protected static readonly string[] WithoutSource = ["overdueIncomplete", "rejectedAttempts", "withoutConsent", "orphansResolved"];

    /// <summary>When the golden rows were written: after the month, on the clock of the projection.</summary>
    private protected static readonly Instant GoldenWrittenAt = Instant.FromUtc(2021, 4, 2, 18, 0);
}

public sealed partial class StructureEndpointsGoldenReportsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    [Trait("TST", "TST-091")]
    public async Task TST_091_the_golden_set_of_Leon_gives_the_metrics_of_04_on_screen_and_the_same_totals_in_each_csv_within_the_scope_of_each_role()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, static services => services.Replace(ServiceDescriptor.Singleton<IClock>(SystemClock.Instance)));
        var beta = await SeedLeonAsync(identity.Database);
        await TodayFactsAsync(api, LeonMarch2027.Rows.Select(GoldenFact));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", FactRows.Employer);

        // REP-005 by work site (MET-002, MET-003, MET-004, MET-058, MET-059), with the legend of D54 (DD-2) and its CSV.
        var attendance = await ReportAsync(hr, "attendance", GoldenRange + "&groupBy=workSite");
        attendance.Status.ShouldBe(HttpStatusCode.OK, attendance.Body.ToJsonString());
        Notices(attendance.Body).ShouldBe(["AuthorizedAbsencesNotRecorded"], "D54 (DD-2): until BLK-F2-010 records the authorized absences");
        (Figure(attendance.Body, "workers"), Figure(attendance.Body, "workerDays")).ShouldBe((LeonMarch2027.Workers, 2_635));
        var days = attendance.Body["totals"]!["attendance"]!;
        days.ShouldSatisfyAllConditions(
            () => Flags(days["scheduledDays"]).ShouldBe((1_870m, 41, 1), "MET-002"),
            () => Count(days["expectedDays"]).ShouldBe(1_870m, "MET-003: EXP = PROG until BLK-F2-010"),
            () => (Parts(days["attendanceRate"]), Flags(days["attendanceRate"]).Provisional).ShouldBe(((1_792L, 1_870L), 41), "MET-004"),
            () => Count(days["daysWithoutRecord"]).ShouldBe(78m, "Sin registro, never Falta (D63)"),
            () => (Parts(days["workedDayRate"]), Flags(days["workedDayRate"]).Provisional).ShouldBe(((1_785L, 1_870L), 35), "MET-058"),
            () => Flags(days["orphanDays"]).ShouldBe((7m, 6, 0), "MET-059"),
            () => Parts(days["orphanRate"]).ShouldBe((7L, 1_792L)));
        var site = attendance.Body["rows"]!.AsArray().ShouldHaveSingleItem()!;
        (site["groupId"]!.GetValue<Guid>(), site["groupName"]!.GetValue<string>()).ShouldBe((FactRows.Leon, "León"));
        AddsUpAsTheScreen(await ExportAsync(hr, "attendance", GoldenRange + "&groupBy=workSite&separator=semicolon"), attendance.Body);

        // REP-010 (MET-017, MET-018): the expected hours wait for the absences, and the difference is what was worked minus what was scheduled (D54).
        var hours = await ReportAsync(hr, "worked-vs-scheduled", GoldenRange);
        hours.Status.ShouldBe(HttpStatusCode.OK, hours.Body.ToJsonString());
        Notices(hours.Body).ShouldBe(["AuthorizedAbsencesNotRecorded", "AuthorizedOvertimeNotRecorded"]);
        var worked = hours.Body["totals"]!["workedTime"]!;
        worked.ShouldSatisfyAllConditions(
            () => Count(worked["scheduledHours"]).ShouldBe(14_960m, "MET-017"),
            () => worked["expectedHours"].ShouldBeNull("without the absences of BLK-F2-010: null, never 0"),
            () => Flags(worked["workedHours"]).ShouldBe((14_212m, 35, 1), "MET-018"),
            () => worked["workedHours"]!["numerator"]!.GetValue<long>().ShouldBe(852_720L),
            () => (Count(worked["provisionalHours"]), Count(worked["disputedHours"])).ShouldBe((70m, 1.5m)),
            () => worked["hoursPerWorkedDay"]!["denominator"]!.GetValue<long>().ShouldBe(1_792L),
            () => worked["differenceHours"]!.GetValue<decimal>().ShouldBe(-748m));
        AddsUpAsTheScreen(await ExportAsync(hr, "worked-vs-scheduled", GoldenRange + "&separator=semicolon"), hours.Body);

        // REP-019 (MET-020, MET-041, MET-043, MET-044, MET-045, MET-058, MET-059): León under 95 % with the five people without the agreement accepted.
        var quality = await ReportAsync(hr, "record-quality", GoldenRange);
        quality.Status.ShouldBe(HttpStatusCode.OK, quality.Body.ToJsonString());
        Notices(quality.Body).ShouldBe(["AuthorizedAbsencesNotRecorded", "EnforceabilityNotEvaluated"]);
        var record = quality.Body["totals"]!["recordQuality"]!;
        record.ShouldSatisfyAllConditions(
            () => Parts(record["incompleteRate"]).ShouldBe((14L, 1_799L), "MET-020"),
            () => Count(record["punches"]).ShouldBe(7_165m, "MET-041"),
            () => (Parts(record["validRate"]), Parts(record["underReviewRate"]), Parts(record["enteredUnderReviewRate"]))
                .ShouldBe(((7_118L, 7_165L), (35L, 7_165L), (420L, 7_165L))),
            () => (Parts(record["invalidatedRate"]), Parts(record["byCorrectionRate"])).ShouldBe(((12L, 7_165L), (58L, 7_165L))),
            () => Parts(record["correctedWorkdayRate"]).ShouldBe((58L, 1_799L), "MET-043"),
            () => (Parts(record["disputedRate"]), Count(record["disputedMinutes"])).ShouldBe(((1L, 1_799L), 90m), "MET-044"),
            () => record["agreementCut"]!.GetValue<string>().ShouldBe("2021-03-31"),
            () => Parts(record["agreementRate"]).ShouldBe((80L, 85L), "MET-045 at the cut"),
            () => (Count(record["pendingReacceptance"]), Count(record["withoutAgreement"])).ShouldBe((2m, 3m)),
            () => Parts(record["noAgreementWorkdayRate"]).ShouldBe((66L, 1_792L)),
            () => Parts(record["workedDayRate"]).ShouldBe((1_785L, 1_870L), "MET-058"),
            () => (Parts(record["orphanRate"]), Count(record["orphansOpen"]), Count(record["orphansClosedUnresolved"])).ShouldBe(((7L, 1_792L), 6m, 1m)),
            () => WithoutSource.ShouldAllBe(name => record[name] == null, "no source yet: null, never 0"));
        var highlight = quality.Body["highlights"]!.AsArray().ShouldHaveSingleItem()!;
        (highlight["workSiteId"]!.GetValue<Guid>(), highlight["workSiteName"]!.GetValue<string>()).ShouldBe((FactRows.Leon, "León"));
        (Parts(highlight["agreementRate"]), highlight["withoutAcceptedAgreement"]!.GetValue<int>()).ShouldBe(((80L, 85L), 5));
        highlight["workers"]!.AsArray()
            .Select(static worker => (worker!["employeeId"]!.GetValue<Guid>(), worker["agreementStatus"]!.GetValue<string>()))
            .ShouldBe(
                [
                    (FactRows.Worker(80).Value, "PendingReacceptance"), (FactRows.Worker(81).Value, "PendingReacceptance"),
                    (FactRows.Worker(82).Value, "WithoutAgreement"), (FactRows.Worker(83).Value, "WithoutAgreement"), (FactRows.Worker(84).Value, "Declined"),
                ],
                ignoreOrder: true);
        highlight["workers"]!.AsArray().ShouldAllBe(static worker => worker!["displayName"] != null);
        AddsUpAsTheScreen(await ExportAsync(hr, "record-quality", GoldenRange + "&separator=semicolon"), quality.Body);

        // REP-004: a cell for each worker and date whose totals by date add up to MET-002 and MET-004, and its CSV in the long format; never "Falta".
        var matrix = await ReportAsync(hr, "REP-004", GoldenRange + "&limit=100");
        matrix.Status.ShouldBe(HttpStatusCode.OK, matrix.Body.ToJsonString());
        Notices(matrix.Body).ShouldBe(["AuthorizedAbsencesNotRecorded"], "D54 (DD-2), also on the matrix");
        matrix.Body["rowCount"]!.GetValue<int>().ShouldBe(LeonMarch2027.Workers);
        var columns = matrix.Body["columns"]!.AsArray();
        columns.Count.ShouldBe(31);
        (Total(columns, "scheduled"), Total(columns, "present"), Total(columns, "withoutRecord")).ShouldBe((1_870, 1_792, 78));
        var statuses = matrix.Body["rows"]!.AsArray().SelectMany(static row => Statuses(row!)).ToList();
        statuses.Count.ShouldBe(2_635);
        statuses.ShouldAllBe(static status => status != null && status != "Pending", "every date of March is closed");
        (statuses.Count(static status => status == "WithoutRecord"), statuses.Count(static status => status == "Holiday"),
                statuses.Count(static status => status == "Rest"))
            .ShouldBe((78, 85, 680), "the 78 days Sin registro, the holiday of the 15th and the 8 days of rest of each worker");
        matrix.Body.ToJsonString().ShouldNotContain("Falta");
        var cells = await ExportAsync(hr, "REP-004", GoldenRange);
        cells.Status.ShouldBe(HttpStatusCode.OK, cells.Text);
        var lines = cells.Text.Split("\r\n");
        lines.Length.ShouldBe(2_635 + 2, "the header, a line for each worker and date and the end of the last line");
        lines.Count(static line => line.Contains(",Sin registro,SR,", StringComparison.Ordinal)).ShouldBe(78);
        cells.Text.ShouldNotContain("Falta");
        lines[1..^1].Select(static line => string.Join('|', line.Split(',')))
            .ShouldBe(
                matrix.Body["rows"]!.AsArray().SelectMany(static row => row!["matrix"]!["cells"]!.AsArray().Select(cell => MatrixCsvLine(row, cell))),
                "the CSV of REP-004 is the screen, worker by worker and date by date in its order: whose cell it is, then its status, abbreviation and flags");

        // The scope is applied in the server: HR of another employer, the executive viewer (D55: an empty scope until BLK-F3-003), the administrator of
        // another tenant and a filter outside the scope see none of these rows, in any report or CSV (the three are in the audience of REP-019).
        using var hrOfBeta = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", beta);
        using var executive = await PersonAsync(identity, api, Roles.ExecutiveViewer, "Employer", FactRows.Employer);
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        foreach (var (client, who, filter, exports) in new[]
                 {
                     (hrOfBeta, "HR of another employer", string.Empty, true), (executive, "the executive viewer", string.Empty, false),
                     (otherAdmin, "another tenant", string.Empty, true), (hr, "a filter outside the scope", $"&employerId={beta}", true),
                 })
        {
            await SeesNothingAsync(client, $"{who}: ", filter, exports);
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>
    /// <paramref name="client"/> reads none of the golden rows: REP-005, REP-010 and REP-019 come with zero workers, no rows and no highlight (no name of
    /// León), and their CSV is the header and a line <c>Total</c> equal to the empty screen; REP-004 has no row and its CSV is only the header. A role
    /// without <c>Report.Export</c> (the executive viewer) gets a 403 for every CSV instead.
    /// </summary>
    private protected static async Task SeesNothingAsync(HttpClient client, string who, string filter, bool exports)
    {
        foreach (var report in (string[])["attendance", "worked-vs-scheduled", "record-quality"])
        {
            var none = await ReportAsync(client, report, GoldenRange + "&groupBy=workSite" + filter);
            none.Status.ShouldBe(HttpStatusCode.OK, who + report + " " + none.Body.ToJsonString());
            (Figure(none.Body, "workers"), Figure(none.Body, "workerDays")).ShouldBe((0, 0), who + report);
            none.Body["rows"]!.AsArray().ShouldBeEmpty(who + report);
            (none.Body["highlights"]?.AsArray() ?? []).ShouldBeEmpty(who + report);
            var csv = await ExportAsync(client, report, GoldenRange + "&groupBy=workSite&separator=semicolon" + filter);
            if (exports)
            {
                AddsUpAsTheScreen(csv, none.Body);
            }
            else
            {
                csv.Status.ShouldBe(HttpStatusCode.Forbidden, who + report + " CSV");
            }
        }

        var matrix = await ReportAsync(client, "REP-004", GoldenRange + "&limit=100" + filter);
        matrix.Status.ShouldBe(HttpStatusCode.OK, who + "REP-004 " + matrix.Body.ToJsonString());
        matrix.Body["rowCount"]!.GetValue<int>().ShouldBe(0, who + "REP-004");
        matrix.Body["rows"]!.AsArray().ShouldBeEmpty(who + "REP-004");
        var cells = await ExportAsync(client, "REP-004", GoldenRange + filter);
        if (!exports)
        {
            cells.Status.ShouldBe(HttpStatusCode.Forbidden, who + "REP-004 CSV");
            return;
        }

        cells.Status.ShouldBe(HttpStatusCode.OK, who + cells.Text);
        var lines = cells.Text.Split("\r\n");
        (lines.Length, lines[^1]).ShouldBe((2, string.Empty), who + "REP-004 CSV: only the header");
    }

    /// <summary>
    /// The structure of the golden set in Organization, with plain SQL as the owner through RLS (as <see cref="TodayBoardPerformanceTests"/>): the employer
    /// and the work site León of <see cref="FactRows"/>, its 85 workers there since 2020 with the ids of the unit tests, and a second employer without
    /// anyone, whose id it returns. Synthetic names.
    /// </summary>
    private protected static async Task<Guid> SeedLeonAsync(TestDatabase database)
    {
        var beta = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES (@employer, @tenant, N'Dorada León', 'DOR990101AB1', 'Moral', 'Federal', N'{}', 'Active'),
                   (@beta, @tenant, N'Beta', 'BET990101AB2', 'Moral', 'Federal', N'{}', 'Active');
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@site, @tenant, 'LEON-01', N'León', 'Office', N'{}', 'America/Mexico_City', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @site, @employer, '2020-01-01');
            CREATE TABLE #Worker (N int NOT NULL PRIMARY KEY, Id uniqueidentifier NOT NULL);
            INSERT INTO #Worker (N, Id)
            SELECT N, CAST('00000000-0000-0000-0000-' + RIGHT('000000000000' + CAST(N AS varchar(12)), 12) AS uniqueidentifier)
            FROM (SELECT TOP (@workers) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N FROM sys.all_objects) AS numbers;
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            SELECT Id, @tenant, N'Persona', N'Dorada ' + CAST(N AS nvarchar(10)), N'Persona Dorada ' + CAST(N AS nvarchar(10)), 1, 0, 'Active' FROM #Worker;
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode,
                IsTrustedPosition, PayPeriodFrequency)
            SELECT NEWID(), @tenant, Id, @employer, 'L-' + CAST(N AS varchar(10)), '2020-01-01', '2020-01-01', NULL, NULL, 0, 'Weekly' FROM #Worker;
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            SELECT NEWID(), @tenant, Id, @site, '2020-01-01', NULL FROM #Worker;
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@employer", FactRows.Employer);
        command.Parameters.AddWithValue("@beta", beta);
        command.Parameters.AddWithValue("@site", FactRows.Leon);
        command.Parameters.AddWithValue("@workers", LeonMarch2027.Workers);
        await command.ExecuteNonQueryAsync(Token);
        return beta;
    }

    /// <summary>
    /// A golden row as the consumer of the daily fact writes it, on its twin date of March 2021: a date with a workday (worked, open, incomplete or
    /// provisional) carries the versions and the type of the workday; one without, none (<c>CK_DailyEmployeeFact_Workdays</c>).
    /// </summary>
    private protected static DailyEmployeeFact GoldenFact(FactRow row)
    {
        var date = new LocalDate(2021, row.Date.Month, row.Date.Day);
        date.DayOfWeek.ShouldBe(row.Date.DayOfWeek, "March 2021 is the twin of March 2027");
        var workday = row.EffectiveMinutes > 0 || row.IsIncomplete || row.IsProvisional || row.MissingPunchOpenCount > 0;
        return new DailyEmployeeFact
        {
            TenantId = TestDatabase.TenantA,
            EmployeeId = row.Employee,
            WorkdayDate = date.ToDateOnly(),
            FactVersion = 1,
            CalculationVersion = workday ? 1 : null,
            RuleSetVersion = workday ? "LFT-2026-05" : null,
            UpdatedAtUtc = GoldenWrittenAt.ToDateTimeUtc(),
            EmployerId = row.EmployerId,
            WorkSiteId = row.WorkSiteId,
            DayKind = row.DayKind.ToString(),
            IsHoliday = row.DayKind == DayKind.Holiday,
            ScheduleKind = row.ScheduleKind?.ToString(),
            AgreementStatus = row.AgreementStatus?.ToString(),
            NoAgreement = row.NoAgreement,
            WorkdayType = workday ? "Day" : null,
            ActualWorkdayType = workday ? "Day" : null,
            ReferenceTimeZone = row.ReferenceZone.Id,
            EffectiveWorkMode = row.WorkMode.ToString(),
            ScheduledMinutes = row.ScheduledMinutes,
            GrossMinutes = row.EffectiveMinutes,
            EffectiveMinutes = row.EffectiveMinutes,
            ProvisionalMinutes = row.ProvisionalMinutes,
            DisputedMinutes = row.DisputedMinutes,
            IsIncomplete = row.IsIncomplete,
            IsProvisional = row.IsProvisional,
            IsCorrected = row.IsCorrected,
            IsDisputed = row.IsDisputed,
            WorkdayCount = workday ? 1 : 0,
            MissingPunchOpenCount = row.MissingPunchOpenCount,
            PunchCount = row.PunchCount,
            PunchValidCount = row.PunchValidCount,
            PunchUnderReviewCount = row.PunchUnderReviewCount,
            PunchInitialUnderReviewCount = row.PunchInitialUnderReviewCount,
            PunchInvalidatedCount = row.PunchInvalidatedCount,
            PunchByCorrectionCount = row.PunchByCorrectionCount,
        };
    }

    /// <summary>
    /// The CSV of a summary separated by semicolons adds up as the screen does (TST-091): a line for each row of the screen with its figures and a last
    /// line <c>Total</c> with the totals, cell by cell, in the order of the screen; an empty cell where the screen has no source.
    /// </summary>
    private protected static void AddsUpAsTheScreen(ExportedReport csv, JsonObject screen)
    {
        csv.Status.ShouldBe(HttpStatusCode.OK, csv.Text);
        csv.Bytes.Take(3).ShouldBe(Utf8Bom);
        var lines = csv.Text.Split("\r\n");
        var rows = screen["rows"]!.AsArray();
        lines.Length.ShouldBe(rows.Count + 3, "the header, a line for each row, Total and the end of the last line");
        lines[^1].ShouldBeEmpty();
        var totals = ScreenCells(screen["totals"]!);
        lines[0].Split(';').Length.ShouldBe(4 + totals.Count);
        var total = lines[^2].Split(';');
        total[..4].ShouldBe(["", "Total", screen["from"]!.GetValue<string>(), screen["to"]!.GetValue<string>()]);
        total[4..].Select(CsvCell).ShouldBe(totals, "the line Total is the totals of the screen");
        for (var index = 0; index < rows.Count; index++)
        {
            var line = lines[index + 1].Split(';');
            line[0].ShouldBe(rows[index]!["groupId"]?.GetValue<string>() ?? string.Empty);
            line[4..].Select(CsvCell).ShouldBe(ScreenCells(rows[index]!["figures"]!), $"row {index}");
        }
    }

    /// <summary>The figures of the screen in the order of its JSON (the order of the columns of the CSV): a number, a text, or empty without a source.</summary>
    private protected static List<object> ScreenCells(JsonNode figures)
    {
        List<object> cells = [figures["workers"]!.GetValue<decimal>(), figures["workerDays"]!.GetValue<decimal>()];
        foreach (var section in (string[])["attendance", "workedTime", "recordQuality", "flags"])
        {
            if (figures[section] is not JsonObject metrics)
            {
                continue;
            }

            foreach (var (_, metric) in metrics)
            {
                cells.Add(metric switch
                {
                    null => string.Empty,
                    JsonObject value => value["value"]?.GetValue<decimal>() is { } number ? number : string.Empty,
                    _ when metric.GetValueKind() == JsonValueKind.String => metric.GetValue<string>(),
                    _ => metric.GetValue<decimal>(),
                });
            }
        }

        return cells;
    }

    private protected static object CsvCell(string cell) =>
        decimal.TryParse(cell, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : cell;

    /// <summary>The label and abbreviation of each status of the matrix as 04 REP-004 writes them (an oracle apart from <c>ReportCsv</c>).</summary>
    private protected static readonly Dictionary<string, (string Label, string Abbreviation)> MatrixTexts = new(StringComparer.Ordinal)
    {
        ["Attended"] = ("Asistió", "A"), ["Incomplete"] = ("Incompleta", "I"), ["UnderReview"] = ("En revisión", "?"),
        ["WithoutRecord"] = ("Sin registro", "SR"), ["Pending"] = ("Pendiente", "…"), ["Rest"] = ("Descanso", "D"), ["Holiday"] = ("Festivo", "Fe"),
        ["Remote"] = ("Remoto", "Rm"), ["NoSchedule"] = ("Sin horario", "SH"), ["Exempt"] = ("Exento", "Ex"), ["NotInForce"] = ("No vigente", "—"),
    };

    /// <summary>
    /// The line of the CSV of REP-004 that a cell of the screen must be, all ten columns: the worker of its row (id and name, which say whose cell it is), then
    /// its date, status, abbreviation and flags. None of the synthetic names, labels or dates holds a comma, so the line splits on it.
    /// </summary>
    private protected static string MatrixCsvLine(JsonNode row, JsonNode? cell)
    {
        var (label, abbreviation) = cell!["status"]?.GetValue<string>() is { } status ? MatrixTexts[status] : (string.Empty, string.Empty);
        return string.Join(
            '|',
            row["groupId"]?.GetValue<string>() ?? string.Empty, row["groupName"]?.GetValue<string>() ?? string.Empty, cell["date"]!.GetValue<string>(),
            label, abbreviation, YesNo(cell["worked"]), YesNo(cell["provisional"]), YesNo(cell["corrected"]), YesNo(cell["disputed"]),
            cell["noAgreement"] is { } none ? YesNo(none) : string.Empty);

        static string YesNo(JsonNode? flag) => flag!.GetValue<bool>() ? "Sí" : "No";
    }

    private protected static string?[] Notices(JsonObject report) => [.. report["notices"]!.AsArray().Select(static notice => notice!.GetValue<string>())];

    private protected static (decimal Value, int Provisional, int Disputed) Flags(JsonNode? metric) =>
        (metric!["value"]!.GetValue<decimal>(), metric["provisional"]!.GetValue<int>(), metric["disputed"]!.GetValue<int>());

    private protected static int Total(JsonArray columns, string name) => columns.Sum(column => column![name]!.GetValue<int>());
}
