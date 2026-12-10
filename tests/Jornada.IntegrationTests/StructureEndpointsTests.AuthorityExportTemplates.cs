using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// RF-AUT-006 CA1 from end to end (BLK-F1-029 part 29l; RN-242, RN-243, TST-080 in part): the platform publishes the fictitious template "STPS-prueba"
/// through its endpoints, and from that day the export a tenant asks for goes with it and is generated with its files and headers, without deploying
/// code. The generation is the job of the worker (part 29g-3) over the real modules of the deployed API and a real Blob service (Azurite).
/// </summary>
public sealed partial class StructureEndpointsTests
{
    private const string PlatformTemplates = "/api/v1/platform/authority-export-templates";

    private const string PlatformSets = "/api/v1/platform/regulatory-parameter-sets";

    [Fact]
    public async Task RF_AUT_006_CA1_a_template_the_platform_publishes_is_the_one_the_tenants_generate_with_from_that_day_without_deploying_code()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        var platform = new PlatformPeople();
        await using var api = await platform.StartApiAsync(identity, services =>
        {
            // The store of the worker over the emulator, and the generation of the worker (ReportingModule.AddReportingWorker) next to the API.
            services.Replace(ServiceDescriptor.Scoped<IExportBlobStore>(provider => new BlobExportStore(container, provider.GetRequiredService<ITenantContext>())));
            services.TryAddScoped<AuthorityExportGenerator>();
            services.TryAddScoped<GenerateExportJob>();
        });
        var (_, author) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, first) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, second) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        await HiredAsync(hr, Worker("E-001", employer, site, email: "uno@example.com"));
        var today = SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;
        using (author)
        using (first)
        using (second)
        {
            // Before: the own format (RN-242) is the one in force, with its files.
            var before = await QueuedExportAsync(hr, employer, Iso(today.PlusDays(-30)), Iso(today));
            (await ExportRowAsync(identity.Database, Guid.Parse(before)))["TemplateId"].ShouldBe(await OwnFormatIdAsync(identity.Database));

            // The platform publishes "STPS-prueba" from today: the version of the catalogue that names it, with its two approvals (RN-243), and the
            // template itself, through the endpoints of UX-121. Nothing is deployed.
            var (setStatus, setBody, _) = await SendAsync(author, HttpMethod.Post, PlatformSets, StpsSet(Iso(today)));
            setStatus.ShouldBe(HttpStatusCode.Created, setBody.ToJsonString());
            var setId = (string)setBody["set"]!["id"]!;
            var (created, draft, _) = await SendAsync(first, HttpMethod.Post, PlatformTemplates, StpsTemplate(Iso(today), setId));
            created.ShouldBe(HttpStatusCode.Created, draft.ToJsonString());
            var templateId = (string)draft["template"]!["id"]!;
            (await SendAsync(first, HttpMethod.Post, $"{PlatformSets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(second, HttpMethod.Post, $"{PlatformSets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(first, HttpMethod.Post, $"{PlatformSets}/{setId}/publish")).Status.ShouldBe(HttpStatusCode.OK);
            var (published, publishedBody, _) = await SendAsync(first, HttpMethod.Post, $"{PlatformTemplates}/{templateId}/publish");
            published.ShouldBe(HttpStatusCode.OK, publishedBody.ToJsonString());

            // The next export of the tenant, asked for as before (no template named), goes with "STPS-prueba", and its audit entry says so.
            var export = await QueuedExportAsync(hr, employer, Iso(today.PlusDays(-30)), Iso(today));
            (await ExportRowAsync(identity.Database, Guid.Parse(export)))["TemplateId"].ShouldBe(Guid.Parse(templateId));
            var requested = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
                .Single(entry => entry.EntityType == "ExportJob" && entry.EntityId == export && entry.Action == "ExportRequested");
            requested.ChangesJson.ShouldNotBeNull().ShouldContain("STPS-prueba");

            // The worker generates it with the files and the headers of "STPS-prueba".
            using (TenantScope.Begin(TestDatabase.TenantA))
            {
                await using var scope = api.Factory.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().RunAsync(TestDatabase.TenantA, Guid.Parse(export), null, Token);
            }

            var (status, view, _) = await SendAsync(hr, HttpMethod.Get, $"/api/v1/exports/{export}");
            status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
            ((string?)view["summary"]!["status"]).ShouldBe("Completed", view.ToJsonString());
            view["files"]!.AsArray().Select(static file => (string?)file!["name"]).ShouldBe(["jornadas.csv"]);

            var blobs = new List<string>();
            await foreach (var blob in container.GetBlobsAsync(cancellationToken: Token))
            {
                blobs.Add(blob.Name);
            }

            var path = blobs.ShouldHaveSingleItem();
            path.ShouldStartWith($"{TestDatabase.TenantA.Value:D}/");
            var content = (await container.GetBlobClient(path).DownloadContentAsync(Token)).Value.Content.ToArray();
            Encoding.UTF8.GetString(content).ShouldStartWith("﻿Número de empleado,Fecha\r\n");
        }
    }

    // A version of the catalogue that names "STPS-prueba" as the official format from the given day (RN-243).
    private static JsonObject StpsSet(string from) => new()
    {
        ["code"] = "STPS-PRUEBA",
        ["description"] = "Formato de la autoridad de prueba",
        ["sourceRef"] = "DOF de prueba",
        ["parameters"] = new JsonArray(new JsonObject
        {
            ["key"] = "authority_export_format",
            ["value"] = "STPS-prueba",
            ["validFrom"] = from,
            ["level"] = "S",
            ["legalBasis"] = "LFT 132 fr. XXXIV",
            ["sourceRef"] = "DOF de prueba",
        }),
        ["holidays"] = new JsonArray(),
    };

    // "STPS-prueba" v1: one file of workdays with the number of the worker and the date, other headers and another format than the own one.
    private static JsonObject StpsTemplate(string from, string setId) => new()
    {
        ["code"] = "STPS-prueba",
        ["validFrom"] = from,
        ["validTo"] = null,
        ["parameterSetId"] = setId,
        ["definition"] = new JsonObject
        {
            ["schema"] = "jornada-export-template/v1",
            ["files"] = new JsonArray(new JsonObject
            {
                ["name"] = "jornadas",
                ["dataset"] = "workdays",
                ["format"] = "csv",
                ["columns"] = new JsonArray(
                    new JsonObject { ["field"] = "employee.number", ["header"] = "Número de empleado" },
                    new JsonObject { ["field"] = "workday.date", ["header"] = "Fecha", ["format"] = "dd/MM/yyyy" }),
            }),
        },
    };
}
