using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The CSV of the list of "Mi equipo hoy" (07 <c>GET /team/today/export</c>; 04 REP-003; RF-REP-012, SEC-054; BLK-F1-032 part 32e-2) over SQL Server: the
/// whole list in the order of the screen with its names, its hours in the zone of the site and its flags, an audit entry with the date, the filters, the
/// lines and the SHA-256 of the file, a recent authentication, and only the roles of <c>Team.Export</c>. Its clock is the real one, since the recent
/// authentication compares the sign-in of the token with it; the rows are of today in Mexico City. Synthetic names (11 §3.4).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];
}

public sealed partial class StructureEndpointsTeamTodayExportTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_REP_012_the_csv_of_my_team_today_is_the_whole_list_of_the_screen_in_the_audit_log_and_after_a_recent_authentication()
    {
        var start = Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds());
        var clock = new FieldEncryptionTests.MutableClock(start);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Núñez"));

        // Both were expected half an hour ago: Ana is working, without an agreement; Bruno has not registered, and his day holds a missing punch open.
        var expected = start - Duration.FromMinutes(30);
        await TodayFactsAsync(
            api, [Expected(ana, alfa, centro, expected, start, agreement: "WithoutAgreement"), Expected(bruno, alfa, centro, expected, start, missing: 1)]);
        await WorkingAsync(api, [Guid.Parse(ana)], start);
        var date = LocalDatePattern.Iso.Format(start.InZone(MexicoCity).Date);
        var hour = LocalTimePattern.CreateWithInvariantCulture("HH':'mm").Format(expected.InZone(MexicoCity).TimeOfDay);

        var screen = await TeamTodayAsync(admin);
        var file = await TeamTodayExportAsync(admin, "?separator=tab");
        file.Status.ShouldBe(HttpStatusCode.OK, file.Text);
        file.ContentType.ShouldBe("text/csv; charset=utf-8");
        file.FileName.ShouldBe($"REP-003_{date}.csv");
        file.CacheControl.ShouldBe("no-store");
        file.Bytes.Take(3).ShouldBe(Utf8Bom, "a spreadsheet in es-MX opens its accents");
        var lines = file.Text.Split("\r\n");
        lines.Length.ShouldBe(4, "the header, Bruno, Ana and the end of the last line");
        lines[0].ShouldBe("Id del trabajador\tTrabajador\tEstado\tEntrada\tEntrada programada\tZona horaria\tModalidad\tEn revisión\tMarcaje faltante\tSin convenio");
        lines[1].ShouldBe($"{bruno}\tBruno Núñez\tSin registrar\t\t{hour}\tAmerica/Mexico_City\tPresencial\tNo\tSí\tNo");
        lines[2].ShouldStartWith($"{ana}\tAna Zamora\tTrabajando\t");
        lines[2].ShouldEndWith($"\t{hour}\tAmerica/Mexico_City\tPresencial\tNo\tNo\tSí");
        screen.Body["people"]!.AsArray().Select(static person => person!["employeeId"]!.GetValue<string>()).ShouldBe([bruno, ana], "the order of the screen");

        // The export is in the audit log with its date, its filters, its lines and the SHA-256 of its file; never a name.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "ReportExported")
            .ShouldHaveSingleItem();
        (entry.EntityType, entry.EntityId).ShouldBe(("Report", "REP-003"));
        var scope = JsonNode.Parse(entry.ScopeJson.ShouldNotBeNull())!.AsObject();
        ((string?)scope["date"], (string?)scope["separator"], (string?)scope["format"]).ShouldBe((date, "tab", "csv"));
        entry.ChangesJson.ShouldNotBeNull().ShouldContain(Convert.ToHexStringLower(SHA256.HashData(file.Bytes)));
        (entry.ScopeJson + entry.ChangesJson).ShouldNotContain("Zamora");

        // A separator outside 07 and a date before yesterday are 400; a worker holds no Team.Export.
        (await TeamTodayExportAsync(admin, "?separator=pipe")).Status.ShouldBe(HttpStatusCode.BadRequest);
        var before = await TeamTodayExportAsync(admin, "?date=" + LocalDatePattern.Iso.Format(start.InZone(MexicoCity).Date.PlusDays(-3)));
        before.Status.ShouldBe(HttpStatusCode.BadRequest);
        before.Problem["errors"]!["date"].ShouldNotBeNull();
        using var worker = await LinkedPersonAsync(identity, api, bruno, Roles.Employee);
        (await TeamTodayExportAsync(worker)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Eleven minutes after the sign-in: 401 with the challenge of RFC 9470, and nothing more in the audit log.
        clock.Now = SystemClock.Instance.GetCurrentInstant() + Duration.FromMinutes(11);
        var stale = await TeamTodayExportAsync(admin);
        stale.Status.ShouldBe(HttpStatusCode.Unauthorized, stale.Text);
        ((string?)stale.Problem["code"]).ShouldBe("ReauthenticationRequired");
        stale.Challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static entry => entry.Action == "ReportExported").ShouldBe(1);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>
    /// A row of today in Mexico City of a worker expected at <paramref name="expected"/>, with 10 minutes of tolerance. A missing punch open comes with
    /// the incomplete workday the recalculation left, since CK_DailyEmployeeFact_Workdays holds no missing punch without a workday.
    /// </summary>
    private protected static DailyEmployeeFact Expected(
        string employee, string employer, string workSite, Instant expected, Instant now, string agreement = "Accepted", int missing = 0)
    {
        var local = expected.InZone(MexicoCity).TimeOfDay;
        return new DailyEmployeeFact
        {
            TenantId = TestDatabase.TenantA,
            EmployeeId = EmployeeId.From(Guid.Parse(employee)),
            WorkdayDate = now.InZone(MexicoCity).Date.ToDateOnly(),
            FactVersion = 1,
            UpdatedAtUtc = now.ToDateTimeUtc(),
            EmployerId = Guid.Parse(employer),
            WorkSiteId = Guid.Parse(workSite),
            DayKind = "Workday",
            ScheduleKind = "Fixed",
            ExpectedStartUtc = expected.ToDateTimeUtc(),
            ExpectedStartLocalMinute = (local.Hour * 60) + local.Minute,
            ShiftStartLocalMinute = (local.Hour * 60) + local.Minute,
            RegistrationGraceMinutes = 10,
            AgreementStatus = agreement,
            ReferenceTimeZone = "America/Mexico_City",
            EffectiveWorkMode = "OnSite",
            ScheduledMinutes = 480,
            MissingPunchOpenCount = missing,
            WorkdayCount = missing > 0 ? 1 : 0,
            CalculationVersion = missing > 0 ? 1 : null,
            RuleSetVersion = missing > 0 ? "LFT-2026-05" : null,
            WorkdayType = missing > 0 ? "Day" : null,
            ActualWorkdayType = missing > 0 ? "Day" : null,
            IsIncomplete = missing > 0,
        };
    }

    private protected static async Task<ExportedReport> TeamTodayExportAsync(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync($"{TeamTodayPath}/export{query}", Token);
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
}
