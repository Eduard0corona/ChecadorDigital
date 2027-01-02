using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The export of a report in the background (07 <c>POST /exports/reports</c>; RF-REP-012, D54, D63; BLK-F1-032 part 32i-1) over SQL Server and a real
/// Blob service (Azurite): the request answers as <c>GET /reports/{reportCode}/export</c> does and queues the export with its audit entry; the job of the
/// queue <c>exports</c> (run here in the API, as Hangfire runs it in the worker) resolves the scope of the requester again and writes the CSV of the report,
/// without the limit of 10,000 lines, with its BOM, its separator and its SHA-256; its file is downloaded as any other export only while the scope of who
/// downloads it reaches every worker it holds. The clock is the real one (the recent authentication compares the sign-in with it); the range is a past
/// November, or a past quarter for the 50,000 lines. Synthetic names (11 §3.4).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string ReportExportsPath = "/api/v1/exports/reports";
}

public sealed partial class StructureEndpointsReportExportsInBackgroundTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task A_report_exported_in_the_background_writes_50000_lines_with_its_bom_its_header_its_separator_and_its_sha256()
    {
        var (azurite, container) = await ContainerAsync();
        await using var _ = azurite;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await BackgroundApiAsync(identity, container);
        var (admin, adminId) = await RequesterAsync(identity, api, Roles.TenantAdmin);
        using var __ = admin;

        // 544 workers of a quarter of 92 days, every day a row: 50,048 lines of a worker and a day, five times the limit of the export on screen.
        const int Workers = 544;
        const int Days = 92;
        await ManyFactsAsync(api, Workers, new LocalDate(2026, 8, 1), Days);
        var quarter = new JsonObject
        {
            ["reportCode"] = "attendance",
            ["from"] = "2026-08-01",
            ["to"] = "2026-10-31",
            ["granularity"] = "day",
            ["groupBy"] = "employee",
            ["separator"] = "semicolon",
        };
        var accepted = await BackgroundExportAsync(admin, quarter);
        accepted.Status.ShouldBe(HttpStatusCode.Accepted, accepted.Body.ToJsonString());
        var export = (string)accepted.Body["exportId"]!;
        ((string?)accepted.Body["status"]).ShouldBe("Queued");
        accepted.Location.ShouldBe($"/api/v1/exports/{export}");

        // The request waits in the queue as an export of a report, with its filters and the second factor of its session (SEC-024) for its generation.
        var queued = await ExportRowAsync(identity.Database, Guid.Parse(export));
        ((string)queued["Kind"]!, (string)queued["ReportCode"]!, (string)queued["Status"]!).ShouldBe(("Report", "REP-005", "Queued"));
        var filters = JsonNode.Parse((string)queued["FiltersJson"]!)!.AsObject();
        ((string?)filters["from"], (string?)filters["to"], (string?)filters["separator"], (bool?)filters["secondFactor"])
            .ShouldBe(("2026-08-01", "2026-10-31", "semicolon", true));

        await GenerateAsync(api, export);

        var completed = await ExportRowAsync(identity.Database, Guid.Parse(export));
        ((string)completed["Status"]!, (int)completed["RowCount"]!).ShouldBe(("Completed", Workers * Days));
        ((DateTime)completed["ExpiresAtUtc"]! - (DateTime)completed["CompletedAtUtc"]!).ShouldBe(TimeSpan.FromDays(7));
        var file = (await ExportFileRowsAsync(identity.Database, export)).ShouldHaveSingleItem();
        file.FileName.ShouldBe("rep-005_2026-08-01_2026-10-31.csv");
        (await ExportEmployeesAsync(identity.Database, export)).Count.ShouldBe(Workers, "the workers of its rows, each once");

        // Its file through its link: UTF-8 with BOM, the header of the report in es-MX, a line for each worker and day and the line Total, the separator
        // of the request, and the SHA-256 of the row in Repr-Digest and in the bytes.
        var downloaded = await DownloadFileAsync(admin, await ReportLinkAsync(admin, export, file.FileName));
        downloaded.Status.ShouldBe(HttpStatusCode.OK, Encoding.UTF8.GetString(downloaded.Bytes));
        downloaded.Bytes.Take(3).ShouldBe(Utf8Bom);
        downloaded.FileName.ShouldBe("rep-005_2026-08-01_2026-10-31.csv");
        downloaded.ContentType.ShouldBe("text/csv; charset=utf-8");
        SHA256.HashData(downloaded.Bytes).ShouldBe(file.Sha256);
        downloaded.Digest.ShouldBe($"sha-256=:{Convert.ToBase64String(file.Sha256)}:");
        var lines = Encoding.UTF8.GetString(downloaded.Bytes, 3, downloaded.Bytes.Length - 3).Split("\r\n");
        lines.Length.ShouldBe((Workers * Days) + 3, "the header, a line for each worker and day, Total and the end of the last line");
        lines[0].ShouldStartWith("Id del trabajador;Trabajador;Desde;Hasta;Trabajadores;Días-trabajador;");
        lines.Count(static line => line.StartsWith("e0000000-0000-0000-0000-000000000001;;2026-", StringComparison.Ordinal)).ShouldBe(Days);
        lines.ShouldContain(static line => line.StartsWith("e0000000-0000-0000-0000-000000000544;;2026-10-31;2026-10-31;1;1;", StringComparison.Ordinal));
        lines[^2].ShouldStartWith($";Total;2026-08-01;2026-10-31;{Workers};{Workers * Days};");
        lines[^1].ShouldBeEmpty();

        // The request is in the audit log as ExportRequested of the export, with the report and its filters; nothing personal and not the second factor.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Single(entry => entry.EntityType == "ExportJob" && entry.EntityId == export && entry.Action == "ExportRequested");
        entry.ActorUserId.ShouldBe(adminId);
        var scope = JsonNode.Parse(entry.ScopeJson.ShouldNotBeNull())!.AsObject();
        ((string?)scope["reportCode"], (string?)scope["groupBy"], (string?)scope["format"], (string?)scope["separator"])
            .ShouldBe(("attendance", "employee", "csv", "semicolon"));
        scope.ContainsKey("secondFactor").ShouldBeFalse();

        // ExportCompletedV1 in the outbox, once.
        var ended = (await PunchPipelineTests.EventsAsync(identity.Database)).Where(static message => message.Type == nameof(ExportCompletedV1))
            .Select(PunchPipelineTests.Read<ExportCompletedV1>)
            .Where(completion => completion.ExportId == Guid.Parse(export))
            .ToList();
        ended.ShouldHaveSingleItem().ShouldBe(new ExportCompletedV1(Guid.Parse(export), ExportJobKind.Report, ExportJobOutcome.Completed));
    }

    [Fact]
    public async Task A_report_exported_in_the_background_answers_as_the_export_on_screen_and_its_export_is_cancelled_retried_and_isolated_as_any_other()
    {
        var (azurite, container) = await ContainerAsync();
        await using var _ = azurite;
        var fault = new CompletionFault();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await BackgroundApiAsync(identity, container, fault);
        var (admin, _) = await RequesterAsync(identity, api, Roles.TenantAdmin);
        using var adminClient = admin;
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (formulaStatus, formulaSite, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("CDMX-02", "09", [alfa], name: "=1+1"));
        formulaStatus.ShouldBe(HttpStatusCode.Created, formulaSite.ToJsonString());
        var formula = (string)formulaSite["id"]!;
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, formula, kioskOnly: true), "Bruno", "Arias"));
        await TodayFactsAsync(api, [.. Week(ana, alfa, centro).Select(static fact => Worked(fact, 480)), .. Week(bruno, alfa, formula)]);
        using var siteHr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(centro));
        using var executive = await PersonAsync(identity, api, Roles.ExecutiveViewer, "Employer", Guid.Parse(alfa));
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);

        // The answers of GET /reports/{reportCode}/export, before anything is queued: 422 for what 07 lists but does not exist yet (the XLSX does, part
        // 32j-1), 404 for a report that does not exist or is not of the caller (REP-019 of payroll) and for an id the tenant does not have, 400 for a
        // shape out of 07, 403 without the permission (the executive, D40).
        await ShouldRefuseReportAsync(admin, November("attendance", ("format", "pdf")), HttpStatusCode.UnprocessableEntity, "ReportOptionNotAvailable");
        await ShouldRefuseReportAsync(admin, November("attendance", ("mode", "asClosed")), HttpStatusCode.UnprocessableEntity, "ReportOptionNotAvailable");
        await ShouldRefuseReportAsync(admin, November("REP-999"), HttpStatusCode.NotFound, "NotFound");
        await ShouldRefuseReportAsync(payroll, November("record-quality"), HttpStatusCode.NotFound, "NotFound");
        await ShouldRefuseReportAsync(admin, November("attendance", ("employerId", Guid.NewGuid().ToString())), HttpStatusCode.NotFound, "NotFound");
        await ShouldRefuseReportAsync(admin, November("attendance", ("separator", "pipe")), HttpStatusCode.BadRequest, "ValidationFailed");
        await ShouldRefuseReportAsync(admin, November("attendance", ("to", "2027-03-01")), HttpStatusCode.BadRequest, "ValidationFailed");
        var withoutCode = November("attendance");
        withoutCode.Remove("reportCode");
        await ShouldRefuseReportAsync(admin, withoutCode, HttpStatusCode.BadRequest, "ValidationFailed");
        await ShouldRefuseReportAsync(executive, November("attendance"), HttpStatusCode.Forbidden, "Forbidden");
        (await ExportCountAsync(identity.Database)).ShouldBe(0, "nothing refused is queued");

        // A filter outside the scope narrows the report, as on screen: HR of the work site asks for a worker of another one, and the export is queued.
        (await ExportAsync(siteHr, "attendance", Range + $"&employeeId={bruno}")).Status.ShouldBe(HttpStatusCode.OK);
        (await BackgroundExportAsync(siteHr, November("attendance", ("employeeId", bruno)))).Status.ShouldBe(HttpStatusCode.Accepted);

        // The same Idempotency-Key answers the same export, once in the queue.
        var key = Guid.NewGuid().ToString();
        var first = await BackgroundExportAsync(admin, November("attendance", ("groupBy", "workSite")), key);
        first.Status.ShouldBe(HttpStatusCode.Accepted, first.Body.ToJsonString());
        var replay = await BackgroundExportAsync(admin, November("attendance", ("groupBy", "workSite")), key);
        (replay.Status, replay.Replayed).ShouldBe((HttpStatusCode.Accepted, "true"));
        ((string?)replay.Body["exportId"]).ShouldBe((string?)first.Body["exportId"]);
        var reused = await BackgroundExportAsync(admin, November("attendance", ("groupBy", "employee")), key);
        (reused.Status, (string?)reused.Body["code"]).ShouldBe((HttpStatusCode.UnprocessableEntity, "IdempotencyKeyReused"), "the same key with another body");
        (await ExportCountAsync(identity.Database)).ShouldBe(2, "the one of HR of the work site and this one, its replay included");

        // Its requester cancels it while it waits; then it is no longer in the queue (409).
        var cancelled = (string)first.Body["exportId"]!;
        var (cancel, cancelView, _) = await SendAsync(admin, HttpMethod.Post, $"{Exports}/{cancelled}/cancel");
        cancel.ShouldBe(HttpStatusCode.OK, cancelView.ToJsonString());
        ((string?)cancelView["summary"]!["status"]).ShouldBe("Cancelled");
        await GenerateAsync(api, cancelled);
        (await ExportFileRowsAsync(identity.Database, cancelled)).ShouldBeEmpty("a cancelled export is never generated");
        var (again, againProblem, _) = await SendAsync(admin, HttpMethod.Post, $"{Exports}/{cancelled}/cancel");
        again.ShouldBe(HttpStatusCode.Conflict, againProblem.ToJsonString());
        ((string?)againProblem["code"]).ShouldBe("InvalidStateTransition");

        // A first attempt whose completion fails (SQL, the connection) is retried: its file is deleted, and the second one leaves one file, one completion
        // and one ExportCompletedV1.
        var retried = (string)(await BackgroundExportAsync(admin, November("attendance", ("groupBy", "workSite")))).Body["exportId"]!;
        fault.Remaining = 1;
        await Should.ThrowAsync<IOException>(() => GenerateAsync(api, retried, lastAttempt: false));
        ((string)(await ExportRowAsync(identity.Database, Guid.Parse(retried)))["Status"]!).ShouldBe("Running", "Hangfire retries it");
        (await BlobPathsAsync(container, retried)).ShouldBeEmpty("the file of the attempt that did not complete is deleted");
        await GenerateAsync(api, retried, lastAttempt: false);
        var file = (await ExportFileRowsAsync(identity.Database, retried)).ShouldHaveSingleItem();
        (await BlobPathsAsync(container, retried)).ShouldBe([file.BlobPath]);
        (await PunchPipelineTests.EventsAsync(identity.Database))
            .Where(static message => message.Type == nameof(ExportCompletedV1))
            .Select(PunchPipelineTests.Read<ExportCompletedV1>)
            .Count(completion => completion.ExportId == Guid.Parse(retried))
            .ShouldBe(1);

        // A cell that would start a formula is text in the file (SUPUESTO of 29a): the name of the work site "=1+1".
        var csv = await DownloadFileAsync(admin, await ReportLinkAsync(admin, retried, file.FileName));
        csv.Status.ShouldBe(HttpStatusCode.OK);
        var text = Encoding.UTF8.GetString(csv.Bytes, 3, csv.Bytes.Length - 3);
        text.ShouldContain($"\r\n{formula},'=1+1,2026-11-02,2026-11-06,");
        text.ShouldNotContain(",=1+1,");

        // A completed export is no longer cancelled (409).
        (await SendAsync(admin, HttpMethod.Post, $"{Exports}/{retried}/cancel")).Status.ShouldBe(HttpStatusCode.Conflict);

        // SEC-003: the administrator of tenant B finds nothing of it: not the export, nor its cancellation, nor a link, nor its download.
        var url = await ReportLinkAsync(admin, retried, file.FileName);
        using var tenantBAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        await ShouldNotFindAsync(tenantBAdmin, HttpMethod.Get, $"{Exports}/{retried}");
        await ShouldNotFindAsync(tenantBAdmin, HttpMethod.Post, $"{Exports}/{retried}/cancel");
        await ShouldNotFindLinkAsync(tenantBAdmin, retried, file.FileName);
        await ShouldNotFindFileAsync(tenantBAdmin, url);
    }

    [Fact]
    public async Task A_report_exported_in_the_background_is_generated_with_the_scope_its_requester_has_when_it_is_generated()
    {
        var (azurite, container) = await ContainerAsync();
        await using var _ = azurite;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await BackgroundApiAsync(identity, container);
        var (admin, _) = await RequesterAsync(identity, api, Roles.TenantAdmin);
        using var adminClient = admin;
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (emptyStatus, emptySite, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("CDMX-02", "09", [alfa]));
        emptyStatus.ShouldBe(HttpStatusCode.Created, emptySite.ToJsonString());
        var marta = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Marta", "Rey"));
        var wendy = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Wendy", "Solís"));
        var xavier = await WorkerIdAsync(admin, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Xavier", "Torres"));
        var elisa = await WorkerIdAsync(admin, Named(Worker("E-004", alfa, centro, kioskOnly: true), "Elisa", "Vela"));
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(wendy), Manager(marta, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(xavier), Manager(marta, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created);
        await TodayFactsAsync(api, [.. Week(wendy, alfa, centro).Select(fact => Managed(fact, marta)), .. Week(xavier, alfa, centro).Select(fact => Managed(fact, marta))]);

        // Permission removed between the request and the generation: the export fails with ExportAccessRevoked and no file.
        var (hr, hrId) = await RequesterAsync(identity, api, Roles.HrGeneralist);
        using var hrClient = hr;
        var revoked = await QueuedReportExportAsync(hr, November("attendance"));
        await RevokeRolesAsync(admin, hrId);
        await GenerateAsync(api, revoked);
        await ShouldHaveFailedAsync(identity.Database, revoked, "ExportAccessRevoked");

        // Member suspended between the request and the generation: the same.
        var (suspendedHr, suspendedId) = await RequesterAsync(identity, api, Roles.HrGeneralist);
        using var suspendedClient = suspendedHr;
        var suspended = await QueuedReportExportAsync(suspendedHr, November("attendance"));
        await identity.SetMembershipStatusAsync(suspendedId, TenantA, MembershipStatus.Suspended);
        await GenerateAsync(api, suspended);
        await ShouldHaveFailedAsync(identity.Database, suspended, "ExportAccessRevoked");

        // A scope that reaches nobody when it is generated (HR of a work site without workers): ExportScopeEmpty, no file.
        using var emptyHr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse((string)emptySite["id"]!));
        var empty = await QueuedReportExportAsync(emptyHr, November("attendance"));
        await GenerateAsync(api, empty);
        await ShouldHaveFailedAsync(identity.Database, empty, "ExportScopeEmpty");

        // A scope narrowed between the request and the generation (D54, D63): Xavier moves to Elisa's team, and the file of Marta holds Wendy only, as her
        // screen shows it now.
        using var manager = await LinkedPersonAsync(identity, api, marta);
        var narrowed = await QueuedReportExportAsync(manager, November("attendance", ("groupBy", "employee")));
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(xavier), Manager(elisa, TodayInMexicoCity()))).Status.ShouldBe(HttpStatusCode.Created);
        await GenerateAsync(api, narrowed);
        var row = await ExportRowAsync(identity.Database, Guid.Parse(narrowed));
        ((string)row["Status"]!, (int)row["RowCount"]!).ShouldBe(("Completed", 1));
        (await ExportEmployeesAsync(identity.Database, narrowed)).ShouldBe([Guid.Parse(wendy)]);
        var file = (await ExportFileRowsAsync(identity.Database, narrowed)).ShouldHaveSingleItem();
        var csv = await DownloadFileAsync(manager, await ReportLinkAsync(manager, narrowed, file.FileName));
        var text = Encoding.UTF8.GetString(csv.Bytes, 3, csv.Bytes.Length - 3);
        text.ShouldContain($"\r\n{wendy},");
        text.ShouldNotContain(xavier);
        text.ShouldNotContain("Torres");
    }

    [Fact]
    public async Task The_file_of_a_report_exported_in_the_background_is_downloaded_only_while_the_scope_of_who_downloads_it_reaches_every_worker_it_holds()
    {
        var (azurite, container) = await ContainerAsync();
        await using var _ = azurite;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await BackgroundApiAsync(identity, container);
        var (admin, _) = await RequesterAsync(identity, api, Roles.TenantAdmin);
        using var adminClient = admin;
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var marta = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Marta", "Rey"));
        var wendy = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Wendy", "Solís"));
        var xavier = await WorkerIdAsync(admin, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Xavier", "Torres"));
        var elisa = await WorkerIdAsync(admin, Named(Worker("E-004", alfa, centro, kioskOnly: true), "Elisa", "Vela"));
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(wendy), Manager(marta, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(xavier), Manager(marta, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created);
        await TodayFactsAsync(api, [.. Week(wendy, alfa, centro).Select(fact => Managed(fact, marta)), .. Week(xavier, alfa, centro).Select(fact => Managed(fact, marta))]);

        // D63: the file of Marta holds Wendy and Xavier, and she downloads it while both are of her team.
        using var manager = await LinkedPersonAsync(identity, api, marta);
        var export = await QueuedReportExportAsync(manager, November("attendance", ("groupBy", "employee")));
        await GenerateAsync(api, export);
        (await ExportEmployeesAsync(identity.Database, export)).ShouldBe([Guid.Parse(wendy), Guid.Parse(xavier)], ignoreOrder: true);
        var file = (await ExportFileRowsAsync(identity.Database, export)).ShouldHaveSingleItem();
        var url = await ReportLinkAsync(manager, export, file.FileName);
        (await DownloadFileAsync(manager, url)).Status.ShouldBe(HttpStatusCode.OK);

        // Wendy moves to Elisa's team: Marta, who still manages Xavier, no longer gets a link nor the file, also with the link she already had (404, as an
        // export she does not see). The administrator, who reaches the whole tenant, still downloads it.
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(wendy), Manager(elisa, TodayInMexicoCity()))).Status.ShouldBe(HttpStatusCode.Created);
        await ShouldNotFindLinkAsync(manager, export, file.FileName);
        await ShouldNotFindFileAsync(manager, url);
        (await DownloadFileAsync(admin, await ReportLinkAsync(admin, export, file.FileName))).Status.ShouldBe(HttpStatusCode.OK);

        // Permission removed after the generation: HR of the tenant downloaded the file, and once their role is revoked gets a 404 for its link and its file.
        var (hr, hrId) = await RequesterAsync(identity, api, Roles.HrGeneralist);
        using var hrClient = hr;
        var hrExport = await QueuedReportExportAsync(hr, November("attendance"));
        await GenerateAsync(api, hrExport);
        var hrFile = (await ExportFileRowsAsync(identity.Database, hrExport)).ShouldHaveSingleItem();
        var hrUrl = await ReportLinkAsync(hr, hrExport, hrFile.FileName);
        (await DownloadFileAsync(hr, hrUrl)).Status.ShouldBe(HttpStatusCode.OK);
        await RevokeRolesAsync(admin, hrId);
        await ShouldNotFindLinkAsync(hr, hrExport, hrFile.FileName);
        await ShouldNotFindFileAsync(hr, hrUrl);

        // Seven days after its completion its files expire with their workers: the link is then 409 ExportFileExpired for the administrator.
        using (var tenantScope = TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var clock = (FieldEncryptionTests.MutableClock)scope.ServiceProvider.GetRequiredService<IClock>();
            clock.Now = SystemClock.Instance.GetCurrentInstant() + Duration.FromDays(7) + Duration.FromMinutes(1);
            (await scope.ServiceProvider.GetRequiredService<ExpiredExportsJob>().ExpireAsync(Token)).ShouldBe(2);
        }

        (await ExportEmployeesAsync(identity.Database, export)).ShouldBeEmpty("the workers of the file go with it");
        ((string)(await ExportRowAsync(identity.Database, Guid.Parse(export)))["Status"]!).ShouldBe("Expired");
        (await BlobPathsAsync(container, export)).ShouldBeEmpty();
        var (expired, expiredProblem, _, _) = await IssueLinkAsync(admin, export, file.FileName);
        expired.ShouldBe(HttpStatusCode.Conflict, expiredProblem.ToJsonString());
        ((string?)expiredProblem["code"]).ShouldBe("ExportFileExpired");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>
    /// The API with the store of the exports over <paramref name="container"/> and what the worker uses to generate and expire them (run by the test, as
    /// Hangfire runs them): its clock is the real one, but can move forward. <paramref name="fault"/> fails completions of reports when the test arms it.
    /// </summary>
    private protected static Task<ApiServer> BackgroundApiAsync(IdentityServer identity, BlobContainerClient container, CompletionFault? fault = null) =>
        ApiServer.StartAsync(identity, services =>
        {
            var start = Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds());
            services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(start)));
            services.Replace(ServiceDescriptor.Scoped<IExportBlobStore>(provider => new BlobExportStore(container, provider.GetRequiredService<ITenantContext>())));
            services.TryAddScoped<ReportExportGenerator>();
            services.TryAddScoped<GenerateExportJob>();
            services.TryAddScoped<ExpiredExportsJob>();
            if (fault is not null)
            {
                var dispatcher = services.Single(static service => service.ServiceType == typeof(IDispatcher));
                services.Replace(ServiceDescriptor.Scoped<IDispatcher>(provider => new FaultyCompletions(
                    dispatcher.ImplementationFactory?.Invoke(provider) as IDispatcher
                        ?? (IDispatcher)ActivatorUtilities.CreateInstance(provider, dispatcher.ImplementationType!),
                    fault)));
            }
        });

    private protected static async Task<(TzdbBlobStoreTests.Azurite Azurite, BlobContainerClient Container)> ContainerAsync()
    {
        var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        return (azurite, await azurite.NewContainerAsync());
    }

    /// <summary>A person of tenant A with a role over the whole tenant, and their id.</summary>
    private protected static async Task<(HttpClient Client, Guid User)> RequesterAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    /// <summary>The body of a request of <paramref name="reportCode"/> over the week of November of <see cref="Week"/>, with some fields more.</summary>
    private protected static JsonObject November(string reportCode, params (string Name, string Value)[] fields)
    {
        var body = new JsonObject { ["reportCode"] = reportCode, ["from"] = "2026-11-02", ["to"] = "2026-11-06" };
        foreach (var (name, value) in fields)
        {
            body[name] = value;
        }

        return body;
    }

    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? Location, string? Replayed)> BackgroundExportAsync(
        HttpClient client, JsonObject body, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ReportExportsPath) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (
            response.StatusCode,
            text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(),
            response.Headers.Location?.ToString(),
            response.Headers.TryGetValues("Idempotent-Replayed", out var replayed) ? string.Join(',', replayed) : null);
    }

    private protected static async Task<string> QueuedReportExportAsync(HttpClient client, JsonObject body)
    {
        var accepted = await BackgroundExportAsync(client, body);
        accepted.Status.ShouldBe(HttpStatusCode.Accepted, accepted.Body.ToJsonString());
        return (string)accepted.Body["exportId"]!;
    }

    private protected static async Task ShouldRefuseReportAsync(HttpClient client, JsonObject body, HttpStatusCode status, string code)
    {
        var (actual, problem, _, _) = await BackgroundExportAsync(client, body);
        actual.ShouldBe(status, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe(code, problem.ToJsonString());
    }

    /// <summary>Runs the job of the queue <c>exports</c> for <paramref name="export"/> inside tenant A, as Hangfire does (its last attempt by default).</summary>
    private protected static async Task GenerateAsync(ApiServer api, string export, bool lastAttempt = true)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(Guid.Parse(export), lastAttempt, Token);
    }

    private protected static async Task ShouldHaveFailedAsync(TestDatabase database, string export, string code)
    {
        var row = await ExportRowAsync(database, Guid.Parse(export));
        ((string)row["Status"]!, (string?)row["ErrorCode"]).ShouldBe(("Failed", code));
        (await ExportFileRowsAsync(database, export)).ShouldBeEmpty();
        (await ExportEmployeesAsync(database, export)).ShouldBeEmpty();
        (await PunchPipelineTests.EventsAsync(database))
            .Where(static message => message.Type == nameof(ExportCompletedV1))
            .Select(PunchPipelineTests.Read<ExportCompletedV1>)
            .Single(completion => completion.ExportId == Guid.Parse(export))
            .Status.ShouldBe(ExportJobOutcome.Failed);
    }

    /// <summary>Revokes every role assignment of <paramref name="user"/> through the API (07 <c>POST /role-assignments/{id}/revoke</c>).</summary>
    private protected static async Task RevokeRolesAsync(HttpClient admin, Guid user)
    {
        var (status, page, _) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/role-assignments?userId={user:D}");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        foreach (var assignment in page["items"]!.AsArray())
        {
            var (revoked, view, _) = await SendAsync(admin, HttpMethod.Post, $"/api/v1/role-assignments/{(string)assignment!["id"]!}/revoke");
            revoked.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        }
    }

    private protected static async Task<string> ReportLinkAsync(HttpClient client, string export, string fileName)
    {
        var (status, body, _, _) = await IssueLinkAsync(client, export, fileName);
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        return (string)body["downloadUrl"]!;
    }

    private protected static string TodayInMexicoCity() =>
        LocalDatePattern.Iso.Format(SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date);

    /// <summary>
    /// <paramref name="workers"/> workers of tenant A with a row of <c>rep.DailyEmployeeFact</c> for each of <paramref name="days"/> days from
    /// <paramref name="from"/>, in one statement: copies of one row (of a date outside the range) for synthetic ids <c>e0000000-…-{n}</c>.
    /// </summary>
    private protected static async Task ManyFactsAsync(ApiServer api, int workers, LocalDate from, int days)
    {
        var template = Guid.Parse("e0000000-0000-0000-0000-000000000000");
        var templateDate = from.PlusDays(-1);
        await TodayFactsAsync(api, [Worked(Day(template.ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), templateDate), 480)]);
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var columns = context.Model.FindEntityType(typeof(DailyEmployeeFact))!.GetProperties().Select(static property => property.GetColumnName()).ToList();
        var values = columns.Select(static column => column switch
        {
            "EmployeeId" => "CONVERT(uniqueidentifier, 'e0000000-0000-0000-0000-' + RIGHT('000000000000' + CONVERT(varchar(12), w.i), 12))",
            "WorkdayDate" => "DATEADD(DAY, d.k, @from)",
            _ => $"t.[{column}]",
        });
        var sql = $"""
            WITH n AS (SELECT TOP (@count) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b),
                 w AS (SELECT i FROM n WHERE i <= @workers),
                 d AS (SELECT i - 1 AS k FROM n WHERE i <= @days)
            INSERT INTO rep.DailyEmployeeFact ({string.Join(", ", columns.Select(static column => $"[{column}]"))})
            SELECT {string.Join(", ", values)}
            FROM rep.DailyEmployeeFact AS t CROSS JOIN w CROSS JOIN d
            WHERE t.EmployeeId = @template AND t.WorkdayDate = @templateDate;
            """;
        var inserted = await context.Database.ExecuteSqlRawAsync(
            sql,
            [
                new SqlParameter("@count", Math.Max(workers, days)),
                new SqlParameter("@workers", workers),
                new SqlParameter("@days", days),
                new SqlParameter("@from", from.ToDateOnly()),
                new SqlParameter("@template", template),
                new SqlParameter("@templateDate", templateDate.ToDateOnly()),
            ],
            Token);
        inserted.ShouldBe(workers * days);
    }

    private protected static async Task<List<(string FileName, string BlobPath, byte[] Sha256)>> ExportFileRowsAsync(TestDatabase database, string export)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT [FileName], BlobPath, Sha256 FROM rep.ExportFile WHERE ExportJobId = @export;";
        command.Parameters.Add(new SqlParameter("@export", Guid.Parse(export)));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, string, byte[])> files = [];
        while (await reader.ReadAsync(Token))
        {
            files.Add((reader.GetString(0), reader.GetString(1), (byte[])reader.GetValue(2)));
        }

        return files;
    }

    private protected static async Task<List<Guid>> ExportEmployeesAsync(TestDatabase database, string export)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EmployeeId FROM rep.ExportEmployee WHERE ExportJobId = @export;";
        command.Parameters.Add(new SqlParameter("@export", Guid.Parse(export)));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<Guid> employees = [];
        while (await reader.ReadAsync(Token))
        {
            employees.Add(reader.GetGuid(0));
        }

        return employees;
    }

    private protected static async Task<List<string>> BlobPathsAsync(BlobContainerClient container, string export)
    {
        List<string> paths = [];
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions { Prefix = $"{TenantA:D}/{export}/" }, Token))
        {
            paths.Add(blob.Name);
        }

        return paths;
    }

    /// <summary>How many completions of a report the next generations lose before they reach the database (the connection cut, SQL unavailable).</summary>
    private protected sealed class CompletionFault
    {
        public int Remaining { get; set; }
    }

    private protected sealed class FaultyCompletions(IDispatcher inner, CompletionFault fault) : IDispatcher
    {
        public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken)
        {
            if (command is CompleteReportExportCommand && fault.Remaining > 0)
            {
                fault.Remaining--;
                throw new IOException("The connection was cut before the completion reached the database.");
            }

            return inner.Send(command, cancellationToken);
        }

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => inner.Query(query, cancellationToken);
    }
}
