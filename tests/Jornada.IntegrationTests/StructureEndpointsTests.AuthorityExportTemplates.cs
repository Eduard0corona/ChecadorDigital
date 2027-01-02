using System.Globalization;
using System.IO.Compression;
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
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// RF-AUT-006 CA1 from end to end (BLK-F1-029 part 29l; RN-242, RN-243, TST-080 in part): the platform publishes the fictitious template "STPS-prueba"
/// through its endpoints, and from that day the export a tenant asks for goes with it and is generated with its files and headers, without deploying
/// code. The generation is the job of the worker (part 29g-3) over the real modules of the deployed API and a real Blob service (Azurite); the row of a
/// workday of the worker carries the fields and the format of the date of the template, not the ones of the own format (MINOR of the review of #314).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string PlatformTemplates = "/api/v1/platform/authority-export-templates";

    private protected const string PlatformSets = "/api/v1/platform/regulatory-parameter-sets";
}

public sealed partial class StructureEndpointsAuthorityExportTemplatesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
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
            // The store of the worker over the emulator, and the generation of the worker (ReportingModule.AddReportingWorker) next to the API, with the
            // signer of the worker over the keys the API publishes (AddJornadaManifestSigning).
            services.Replace(ServiceDescriptor.Scoped<IExportBlobStore>(provider => new BlobExportStore(container, provider.GetRequiredService<ITenantContext>())));
            services.TryAddSingleton<IManifestSigner>(static provider => provider.GetRequiredService<ManifestKeys>());
            services.TryAddScoped<AuthorityExportGenerator>();
            services.TryAddScoped<EvidencePackageWriter>();
            services.TryAddScoped<GenerateExportJob>();
        });
        var (_, author) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, first) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, second) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var employee = await HiredAsync(hr, Worker("E-001", employer, site, email: "uno@example.com"));
        var today = SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;

        // E-001 worked yesterday: its workday as the recalculation records it, which the generation reads with the real module of Attendance. Its date is
        // the cell the column "Fecha" of the template formats.
        var yesterday = today.PlusDays(-1);
        await WorkedAsync(identity.Database, employee, employer, site, yesterday);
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

            // The worker generates its package with the files, the headers, the fields and the format of "STPS-prueba": the number of the worker and the
            // date as dd/MM/yyyy, where a column without a format writes it as yyyy-MM-dd (ExportCellFormatter).
            using (TenantScope.Begin(TestDatabase.TenantA))
            {
                await using var scope = api.Factory.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().RunAsync(TestDatabase.TenantA, Guid.Parse(export), null, Token);
            }

            var (status, view, _) = await SendAsync(hr, HttpMethod.Get, $"/api/v1/exports/{export}");
            status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
            ((string?)view["summary"]!["status"]).ShouldBe("Completed", view.ToJsonString());
            var package = $"paquete-probatorio-{export}.zip";
            view["files"]!.AsArray().Select(static file => (string?)file!["name"]).ShouldBe([package]);

            var blobs = new List<string>();
            await foreach (var blob in container.GetBlobsAsync(cancellationToken: Token))
            {
                blobs.Add(blob.Name);
            }

            blobs.ShouldHaveSingleItem().ShouldStartWith($"{TestDatabase.TenantA.Value:D}/");

            // The package is what the link downloads, as application/zip under its name; its manifest names the template and is signed with a key that
            // /.well-known/jwks.json publishes.
            var (linked, link, _, _) = await IssueLinkAsync(hr, export, package);
            linked.ShouldBe(HttpStatusCode.OK, link.ToJsonString());
            var download = await DownloadFileAsync(hr, (string)link["downloadUrl"]!);
            (download.Status, download.ContentType, download.FileName).ShouldBe((HttpStatusCode.OK, "application/zip", package));
            using var archive = new ZipArchive(new MemoryStream(download.Bytes, writable: false), ZipArchiveMode.Read);
            var day = string.Create(CultureInfo.InvariantCulture, $"{yesterday.Day:00}/{yesterday.Month:00}/{yesterday.Year:0000}");
            Encoding.UTF8.GetString(Entry(archive, "datos/jornadas.csv")).ShouldBe($"\uFEFFNúmero de empleado,Fecha\r\nE-001,{day}\r\n");
            var manifest = Entry(archive, PackageV1.ManifestPath);
            (ManifestV1.Parse(manifest).Template.Code, ManifestV1.Parse(manifest).Folio).ShouldBe(("STPS-prueba", Guid.Parse(export)));
            var jwks = JwksV1.Read(await hr.GetByteArrayAsync(new Uri("/.well-known/jwks.json", UriKind.Relative), Token));
            jwks.Error.ShouldBeNull();
            ManifestSignatureV1.Verify(Entry(archive, PackageV1.SignaturePath), manifest, jwks.Jwks.ShouldNotBeNull()).IsValid.ShouldBeTrue();
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    // The bytes of an entry of a package.
    private protected static byte[] Entry(ZipArchive archive, string path)
    {
        using var content = archive.GetEntry(path).ShouldNotBeNull(path).Open();
        using var copy = new MemoryStream();
        content.CopyTo(copy);
        return copy.ToArray();
    }

    // A calculated workday of 09:00 to 18:00 in Mexico City (UTC−6) on the given date, as the recalculation writes it (BLK-F1-017 part 17c-1).
    private protected static async Task WorkedAsync(TestDatabase database, string employee, string employer, string site, LocalDate date)
    {
        var day = Iso(date);
        var next = Iso(date.PlusDays(1));
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var insert = AttendanceSchemaTests.Workday(
            1,
            ("EmployeeId", $"'{Guid.Parse(employee)}'"),
            ("WorkdayDate", $"'{day}'"),
            ("EmployerId", $"'{Guid.Parse(employer)}'"),
            ("WorkSiteId", $"'{Guid.Parse(site)}'"),
            ("FirstClockInUtc", $"'{day}T15:00:00'"),
            ("LastClockOutUtc", $"'{next}T00:00:00'"),
            ("SegmentsJson", """N'{"punches":[]}'"""),
            ("CalendarSplitJson", $$"""N'{"{{day}}":480}'"""),
            ("CalculatedAtUtc", $"'{next}T00:05:00'"));
        (await AppendOnlyTests.ExecuteAsync(connection, insert)).ShouldBe(1);
    }

    // A version of the catalogue that names "STPS-prueba" as the official format from the given day (RN-243).
    private protected static JsonObject StpsSet(string from) => new()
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
    private protected static JsonObject StpsTemplate(string from, string setId) => new()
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
