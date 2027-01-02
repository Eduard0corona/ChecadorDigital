using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The CSV of a report on screen (07 <c>GET /reports/{reportCode}/export</c>; RF-REP-012, SEC-054; BLK-F1-032 part 32e-1) over SQL Server: the same report
/// as the screen in a file UTF-8 with BOM that adds up as the screen does, the matrix in its long format, an audit entry with the filters, the lines and the
/// SHA-256 of each file, a recent authentication, and only the roles of the export of reports in 07 (REP-019 only for its audience of 04 §4). Its clock is
/// the real one, since the recent authentication compares the sign-in of the token with it; the range is a past November. Synthetic names (11 §3.4).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
}

public sealed partial class StructureEndpointsReportExportTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_REP_012_the_csv_of_a_report_is_the_report_on_screen_with_its_line_Total_in_the_audit_log_and_after_a_recent_authentication()
    {
        var start = Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds());
        var clock = new FieldEncryptionTests.MutableClock(start);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        await TodayFactsAsync(api, [.. Week(ana, alfa, centro).Select(static fact => Worked(fact, 480)), .. Week(bruno, alfa, centro, from: 4)]);

        // The summary by work site: its header in es-MX, a line for the work site and the line Total with the totals the screen shows (TST-091).
        var screen = await ReportAsync(admin, "attendance", Range + "&groupBy=workSite");
        var summary = await ExportAsync(admin, "attendance", Range + "&groupBy=workSite&separator=semicolon");
        summary.Status.ShouldBe(HttpStatusCode.OK, summary.Text);
        summary.ContentType.ShouldBe("text/csv; charset=utf-8");
        summary.FileName.ShouldBe("REP-005_2026-11-02_2026-11-06.csv");
        summary.CacheControl.ShouldBe("no-store");
        summary.Bytes.Take(3).ShouldBe(Utf8Bom, "CA2: a spreadsheet in es-MX opens its accents");
        var lines = summary.Text.Split("\r\n");
        lines.Length.ShouldBe(4, "the header, the work site, Total and the end of the last line");
        lines[0].ShouldStartWith("Id del centro de trabajo;Centro de trabajo;Desde;Hasta;Trabajadores;Días-trabajador;Días programados;");
        lines[1].ShouldStartWith($"{centro};");
        lines[2].ShouldStartWith($";Total;2026-11-02;2026-11-06;{Figure(screen.Body, "workers")};{Figure(screen.Body, "workerDays")};");
        lines[2].ShouldStartWith(";Total;2026-11-02;2026-11-06;2;8;");

        // The matrix in the long format: a line for each worker and date, with its status and its abbreviation.
        var matrix = await ExportAsync(admin, "REP-004", Range);
        matrix.Status.ShouldBe(HttpStatusCode.OK, matrix.Text);
        var cells = matrix.Text.Split("\r\n")[1..^1];
        cells.Length.ShouldBe(10);
        cells.Count(line => line.StartsWith(ana, StringComparison.Ordinal)).ShouldBe(5);
        cells.ShouldContain(line => line.StartsWith(bruno, StringComparison.Ordinal) && line.Contains(",2026-11-02,No vigente,—,", StringComparison.Ordinal));
        cells.ShouldContain(line => line.StartsWith(ana, StringComparison.Ordinal) && line.Contains(",2026-11-02,Asistió,A,Sí,", StringComparison.Ordinal));

        // Each export is in the audit log with its filters, its lines and the SHA-256 of its file; ids and dates, never a name.
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "ReportExported")
            .OrderBy(static entry => entry.Seq)
            .ToList();
        entries.Select(static entry => (entry.EntityType, entry.EntityId)).ShouldBe([("Report", "REP-005"), ("Report", "REP-004")]);
        var scope = JsonNode.Parse(entries[0].ScopeJson.ShouldNotBeNull())!.AsObject();
        ((string?)scope["groupBy"], (string?)scope["separator"], (string?)scope["from"], (string?)scope["to"])
            .ShouldBe(("workSite", "semicolon", "2026-11-02", "2026-11-06"));
        var changes = entries[0].ChangesJson.ShouldNotBeNull();
        changes.ShouldContain(Convert.ToHexStringLower(SHA256.HashData(summary.Bytes)));
        entries.ShouldAllBe(static entry => !entry.ScopeJson!.Contains("Zamora") && !entry.ChangesJson!.Contains("Zamora"));

        // XLSX does not exist yet (422), nor a separator outside 07 (400).
        ((string?)(await ExportAsync(admin, "attendance", Range + "&format=xlsx")).Problem["code"]).ShouldBe("ReportOptionNotAvailable");
        (await ExportAsync(admin, "attendance", Range + "&separator=pipe")).Status.ShouldBe(HttpStatusCode.BadRequest);

        // Report.Export holds the roles of the export of reports in 07: the executive viewer, who sees only aggregates, does not export (D40).
        using var executive = await PersonAsync(identity, api, Roles.ExecutiveViewer, "Employer", Guid.Parse(alfa));
        (await ExportAsync(executive, "attendance", Range)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // REP-019 is of HR, the administrator and the auditor (04 §4, part 32d-2): payroll exports attendance but REP-019 is a 404 as a report that does not
        // exist, with nothing of it and nothing in the audit log; the administrator exports it.
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        (await ExportAsync(payroll, "attendance", Range)).Status.ShouldBe(HttpStatusCode.OK);
        foreach (var code in new[] { "record-quality", "REP-019" })
        {
            var hidden = await ExportAsync(payroll, code, Range);
            hidden.Status.ShouldBe(HttpStatusCode.NotFound, hidden.Text);
            ((string?)hidden.Problem["code"]).ShouldBe("NotFound");
            hidden.Text.ShouldNotContain("Arias");
        }

        var quality = await ExportAsync(admin, "record-quality", Range);
        quality.Status.ShouldBe(HttpStatusCode.OK, quality.Text);
        quality.FileName.ShouldBe("REP-019_2026-11-02_2026-11-06.csv");

        // Eleven minutes after the sign-in: 401 with the challenge of RFC 9470, and nothing more in the audit log.
        clock.Now = SystemClock.Instance.GetCurrentInstant() + Duration.FromMinutes(11);
        var stale = await ExportAsync(admin, "attendance", Range);
        stale.Status.ShouldBe(HttpStatusCode.Unauthorized, stale.Text);
        ((string?)stale.Problem["code"]).ShouldBe("ReauthenticationRequired");
        stale.Challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");
        // The two of the administrator, the one of attendance of payroll and REP-019 of the administrator: never the 404s of payroll.
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static entry => entry.Action == "ReportExported").ShouldBe(4);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<ExportedReport> ExportAsync(HttpClient client, string reportCode, string query)
    {
        using var response = await client.GetAsync($"{ReportsPath}/{reportCode}/export{query}", Token);
        var bytes = await response.Content.ReadAsByteArrayAsync(Token);
        var hasBom = bytes.AsSpan().StartsWith(Utf8Bom);
        var text = Encoding.UTF8.GetString(bytes, hasBom ? Utf8Bom.Length : 0, bytes.Length - (hasBom ? Utf8Bom.Length : 0));
        var problem = response.Content.Headers.ContentType?.MediaType == "application/problem+json" ? JsonNode.Parse(text)!.AsObject() : [];
        return new ExportedReport(
            response.StatusCode,
            bytes,
            text,
            problem,
            response.Content.Headers.ContentType?.ToString(),
            response.Content.Headers.ContentDisposition?.FileName?.Trim('"'),
            response.Headers.CacheControl?.ToString(),
            response.Headers.WwwAuthenticate.ToString());
    }

    private protected sealed record ExportedReport(
        HttpStatusCode Status,
        byte[] Bytes,
        string Text,
        JsonObject Problem,
        string? ContentType,
        string? FileName,
        string? CacheControl,
        string Challenge);
}
