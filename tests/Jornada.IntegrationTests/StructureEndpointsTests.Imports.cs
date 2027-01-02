using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The upload of a CSV file and the state of its import (07 <c>POST /imports</c>, <c>GET /imports/{id}</c>; RF-ADM-007, D57, 07 §1.4, §1.7 and §1.11;
/// BLK-F1-009 part 9f-2a) over a real Blob service (Azurite): one streamed multipart request writes the file to the private container under the prefix of
/// the tenant with a random name, computes its SHA-256 and creates the import in <c>Uploaded</c> once; the same key repeats the answer, the same file again
/// is a 409 that names the import only to whoever may read it; over a limit, malformed, or refused before reading, nothing is left behind (no blob, the
/// reservation closed and the key free); and the limits of the tenant answer 429 before the body is read.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Imports = "/api/v1/imports";

    private protected static readonly byte[] ImportCsv = Encoding.UTF8.GetBytes("numero,nombres,apellido\n1,Ana,Pérez\n2,Bruno,López\n");
}

public sealed partial class StructureEndpointsImportsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_007_an_upload_streams_the_file_to_the_private_container_and_creates_its_import_once()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => UseContainer(services, container));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (employer, _) = await StructureAsync(admin, "IMP990101AB1", "CDMX-IMP");
        using var scopedHr = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(employer));
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);

        // 202 with Location and the import in Uploaded, whose hash is the SHA-256 of the bytes sent.
        var key = Guid.NewGuid();
        var uploaded = await UploadAsync(hr, key, Body("Employees", ImportCsv));
        uploaded.Status.ShouldBe(HttpStatusCode.Accepted, uploaded.Text);
        var id = Guid.Parse(uploaded.Json!["id"]!.GetValue<string>());
        uploaded.Location.ShouldBe($"/api/v1/imports/{id:D}");
        uploaded.Json["kind"]!.GetValue<string>().ShouldBe("Employees");
        uploaded.Json["status"]!.GetValue<string>().ShouldBe("Uploaded");
        uploaded.Json["fileSha256"]!.GetValue<string>().ShouldBe(Convert.ToHexStringLower(SHA256.HashData(ImportCsv)));
        uploaded.Text.ShouldNotContain("datos.csv", Case.Insensitive, "never the name of the file");

        // The file is in the private container, exactly as sent, under the prefix of the tenant with a random name, and the job points at it.
        var blobs = await BlobsAsync(container);
        var blob = blobs.ShouldHaveSingleItem();
        blob.ShouldMatch($"^{TestDatabase.TenantA.Value:D}/[0-9a-f]{{8}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{12}}$");
        (await container.GetBlobClient(blob).DownloadContentAsync(Token)).Value.Content.ToArray().ShouldBe(ImportCsv);
        (await ImportScalarAsync(identity.Database, $"SELECT BlobPath FROM org.ImportJob WHERE Id = '{id}';")).ShouldBe(blob);
        (await ImportScalarAsync(identity.Database, $"SELECT Status + ':' + LOWER(CONVERT(varchar(36), ImportJobId)) FROM org.ImportUpload;")).ShouldBe($"Completed:{id}");
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportUploaded' AND EntityId = '{id}';")).ShouldBe("1");

        // The same transaction asks for its validation (07 §1.11 step 4; BLK-F1-009 part 9f-2b): one ImportValidationRequestedV1 with the job, in the outbox.
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM outbox.OutboxMessage WHERE Type = 'ImportValidationRequestedV1' AND JSON_VALUE(PayloadJson, '$.importJobId') = '{id:D}';"))
            .ShouldBe("1");

        // The state of the import, to whoever uploaded it and to the administrator of the whole tenant; to nobody else, and never to another tenant.
        (await GetImportAsync(hr, id)).Status.ShouldBe(HttpStatusCode.OK);
        var read = await GetImportAsync(admin, id);
        read.Status.ShouldBe(HttpStatusCode.OK);
        read.Json!.ToJsonString().ShouldBe(uploaded.Json.ToJsonString(), "the view of the 202 is the import as GET shows it");
        (await GetImportAsync(scopedHr, id)).Status.ShouldBe(HttpStatusCode.NotFound, "a narrower scope does not read a file of the whole tenant");
        (await GetImportAsync(otherAdmin, id)).Status.ShouldBe(HttpStatusCode.NotFound, "another tenant");
        (await GetImportAsync(hr, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);

        // The same key with the same file repeats the answer byte for byte, creates nothing and leaves no second blob. It read a body to compare its hash,
        // so it took one reservation: one admission of the hour (PA 9, comment 8066714140), closed and kept after its blob is gone.
        var replay = await UploadAsync(hr, key, Body("Employees", ImportCsv));
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;")).ShouldBe("2");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload WHERE Status = 'Aborted' AND FileDeletedAtUtc IS NOT NULL;")).ShouldBe("1");
        replay.Status.ShouldBe(HttpStatusCode.Accepted);
        replay.Replayed.ShouldBe("true");
        replay.Text.ShouldBe(uploaded.Text);
        replay.Location.ShouldBe(uploaded.Location);
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportJob;")).ShouldBe("1");
        (await BlobsAsync(container)).ShouldBe([blob]);

        // The same key with another file, or by another person, is not that request.
        var other = Encoding.UTF8.GetBytes("numero,nombres,apellido\n3,Carla,Ruiz\n");
        (await UploadAsync(hr, key, Body("Employees", other))).Code.ShouldBe("IdempotencyKeyReused");
        (await UploadAsync(admin, key, Body("Employees", ImportCsv))).Code.ShouldBe("IdempotencyKeyReused");
        (await BlobsAsync(container)).ShouldBe([blob]);

        // The same file with another key: 409 ImportAlreadyExists, which names the import to whoever may read it and to nobody else; no job, no blob.
        var again = await UploadAsync(admin, Guid.NewGuid(), Body("Employees", ImportCsv));
        again.Status.ShouldBe(HttpStatusCode.Conflict);
        again.Code.ShouldBe("ImportAlreadyExists");
        again.Json!["existingImportId"]!.GetValue<string>().ShouldBe(id.ToString("D"));
        var hidden = await UploadAsync(scopedHr, Guid.NewGuid(), Body("Employees", ImportCsv));
        hidden.Code.ShouldBe("ImportAlreadyExists");
        hidden.Json!.ContainsKey("existingImportId").ShouldBeFalse(hidden.Text);
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportJob;")).ShouldBe("1");
        (await BlobsAsync(container)).ShouldBe([blob]);

        // Another tenant uploads the same file as its own.
        (await UploadAsync(otherAdmin, Guid.NewGuid(), Body("Employees", ImportCsv))).Status.ShouldBe(HttpStatusCode.Accepted);

        // A 409 is an upload without effects: its key is free again, and the next request with it runs as a new one.
        var freed = Guid.NewGuid();
        (await UploadAsync(hr, freed, Body("Employees", ImportCsv))).Code.ShouldBe("ImportAlreadyExists");
        (await UploadAsync(hr, freed, Body("Employees", other))).Status.ShouldBe(HttpStatusCode.Accepted);

        // Once the job no longer holds the file (Failed with nothing applied), the same file creates a new import; a receipt holds it for good.
        await ImportSqlAsync(identity.Database, $"UPDATE org.ImportJob SET Status = 'Failed' WHERE Id = '{id}';");
        var anew = await UploadAsync(hr, Guid.NewGuid(), Body("Employees", ImportCsv));
        anew.Status.ShouldBe(HttpStatusCode.Accepted, anew.Text);
        await ImportSqlAsync(identity.Database, $"""
            UPDATE org.ImportJob SET Status = 'Failed' WHERE Id = '{anew.Json!["id"]!.GetValue<string>()}';
            INSERT INTO org.ImportReceipt (ImportJobId, TenantId, Kind, FileSha256, CommitMode, AppliedRows, CommittedAtUtc)
            VALUES (NEWID(), @tenant, 'Employees', 0x{Convert.ToHexString(SHA256.HashData(ImportCsv))}, 'ValidOnly', 2, SYSUTCDATETIME());
            """);
        var receipt = await UploadAsync(admin, Guid.NewGuid(), Body("Employees", ImportCsv));
        receipt.Code.ShouldBe("ImportAlreadyExists");
        receipt.Json!.ContainsKey("existingImportId").ShouldBeFalse("only the receipt is left: no datum of the job");
    }

    [Fact]
    public async Task RF_ADM_007_an_upload_over_its_limits_or_malformed_is_refused_and_leaves_nothing_behind()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => UseContainer(services, container));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var key = Guid.NewGuid();

        // A Content-Length over 25 MB: 413 before reading anything, not even a reservation.
        using (var declared = new HttpRequestMessage(HttpMethod.Post, Imports) { Content = new DeclaredContent(ImportVocabulary.MaxBodyBytes + 1) })
        {
            declared.Headers.Add("Idempotency-Key", key.ToString());
            using var response = await hr.SendAsync(declared, Token);
            response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
            JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!["code"]!.GetValue<string>().ShouldBe("PayloadTooLarge");
        }

        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;")).ShouldBe("0", "refused before the reservation");

        // Without Content-Length (chunked): a file one byte over 20 MB, and a body over 25 MB before the file (a long preamble), both stop in the reading.
        var big = new byte[ImportVocabulary.MaxFileBytes + 1];
        big.AsSpan().Fill((byte)'a');
        (await UploadAsync(hr, key, Body("Employees", big), chunked: true)).Code.ShouldBe("PayloadTooLarge");
        var preamble = new string('x', (int)ImportVocabulary.MaxBodyBytes);
        (await UploadAsync(hr, key, Body("Employees", ImportCsv, preamble: preamble), chunked: true)).Code.ShouldBe("PayloadTooLarge");

        // A file of exactly 20 MB is within the limit... but it is not a new import here: the point is that it is not a 413.
        var limit = new byte[ImportVocabulary.MaxFileBytes];
        limit.AsSpan().Fill((byte)'b');
        var atLimit = await UploadAsync(hr, Guid.NewGuid(), Body("Employees", limit), chunked: true);
        atLimit.Status.ShouldBe(HttpStatusCode.Accepted, atLimit.Text);

        // A multipart that is not the one of an upload: 400 ValidationFailed.
        foreach (var (body, why) in (IEnumerable<(byte[], string)>)[
            (Body("Employees", ImportCsv, close: false), "no closing boundary"),
            (Body(null, ImportCsv), "no kind"),
            (Body("Employees", null), "no file"),
            (Body("Employees", []), "an empty file"),
            (Body("Employees", ImportCsv, secondFile: ImportCsv), "two files"),
            (Body("Employees", ImportCsv, extraField: "mode"), "a field it does not know"),
            (Body("VacationBalances", ImportCsv), "a kind of the contract not enabled yet"),
            (Body("ScheduleAssignments", ImportCsv), "the other kind of the contract not enabled yet"),
            (Body("employees", ImportCsv), "a kind in another case"),
            (Body(new string('E', 65), ImportCsv), "a kind too long"),
        ])
        {
            var refused = await UploadAsync(hr, key, body);
            refused.Status.ShouldBe(HttpStatusCode.BadRequest, why);
            refused.Code.ShouldBe("ValidationFailed", why);
        }

        // A kind of the contract not enabled yet (PA 8, comment 8066714140): on the field kind, with the kinds supported, and no job.
        var notYet = await UploadAsync(hr, key, Body("ScheduleAssignments", ImportCsv));
        notYet.Json!["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["kind"], notYet.Text);
        notYet.Json["errors"]!["kind"]![0]!.GetValue<string>().ShouldBe("Tipos admitidos: Employees.");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportJob WHERE Kind <> 'Employees';")).ShouldBe("0");

        // The same refusals once the file already went out in blocks (1 MiB in UseContainer): a kind not enabled and a multipart without its closing boundary,
        // over a file of 3 MiB, stop after the upload staged blocks (comments 5055336302 and 5055351625 of the review).
        var blocks = new byte[3 * 1024 * 1024];
        blocks.AsSpan().Fill((byte)'c');
        foreach (var (body, why) in (IEnumerable<(byte[], string)>)[
            (Body("VacationBalances", blocks), "a kind not enabled, after the blocks of the file"),
            (Body("Employees", blocks, close: false), "no closing boundary, after the blocks of the file"),
        ])
        {
            var refused = await UploadAsync(hr, key, body, chunked: true);
            refused.Status.ShouldBe(HttpStatusCode.BadRequest, why);
        }

        // Not a multipart: 415, before reading anything.
        using (var json = new HttpRequestMessage(HttpMethod.Post, Imports) { Content = new StringContent("{\"kind\":\"Employees\"}", Encoding.UTF8, "application/json") })
        {
            json.Headers.Add("Idempotency-Key", key.ToString());
            using var response = await hr.SendAsync(json, Token);
            response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        }

        // Nothing is left behind: only the blob of the upload that went through, committed or not (no uncommitted blocks of an aborted upload: the 413 of the
        // file over 20 MB staged 20 of them); every other reservation closed with its file verified gone; the key free.
        (await BlobsAsync(container)).Count.ShouldBe(1);
        (await LeftInStorageAsync(identity.Database, container)).ShouldBeEmpty("no blob nor uncommitted block at the path of an aborted upload");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload WHERE Status = 'Aborted' AND FileDeletedAtUtc IS NOT NULL;")).ShouldBe("15");

        // Each record with its ImportFileDeleted (06 ENT-ImportJob, Archivo temporal, step 3): of the reservation, without the SHA-256 (a reservation does not
        // know it) nor anything personal; the twelve whose file never reached Storage say so.
        (await ImportScalarAsync(identity.Database, """
            SELECT COUNT(*) FROM compl.AuditEntry a JOIN org.ImportUpload u ON a.EntityId = LOWER(CONVERT(char(36), u.Id))
            WHERE a.Action = 'ImportFileDeleted' AND a.EntityType = 'ImportUpload' AND u.Status = 'Aborted' AND u.FileDeletedAtUtc IS NOT NULL;
            """)).ShouldBe("15");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportFileDeleted' AND JSON_VALUE(ScopeJson, '$.nothingStored') = 'true';"))
            .ShouldBe("12");
        (await ImportScalarAsync(identity.Database, """
            SELECT COUNT(*) FROM compl.AuditEntry
            WHERE Action = 'ImportFileDeleted' AND (ChangesJson IS NOT NULL OR (ScopeJson IS NOT NULL AND ScopeJson <> '{"nothingStored":true}'));
            """)).ShouldBe("0");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload WHERE Status <> 'Aborted';")).ShouldBe("1");
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe("0");
        (await UploadAsync(hr, key, Body("Employees", ImportCsv))).Status.ShouldBe(HttpStatusCode.Accepted, "the key of the refused uploads runs as new");
    }

    [Fact]
    public async Task RF_ADM_007_the_limits_of_the_tenant_and_a_key_in_progress_answer_before_the_body_is_read()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            UseContainer(services, container);
            services.PostConfigure<ImportUploadLimits>(static limits => limits.UploadsPerHour = 10);
        });
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);

        // Two uploads of the tenant streaming with their lease in force (07 §1.7: at most 2 at once): 429 with Retry-After, and no reservation.
        await ImportSqlAsync(identity.Database, Reservations(2, "Streaming", "DATEADD(MINUTE, 2, SYSUTCDATETIME())"));
        var busy = await UploadAsync(hr, Guid.NewGuid(), Body("Employees", ImportCsv));
        busy.Status.ShouldBe(HttpStatusCode.TooManyRequests);
        busy.Code.ShouldBe("RateLimited");
        busy.RetryAfter.ShouldBe("30");
        busy.Policy.ShouldBe("\"imports\";q=2", "a limit of concurrency: no window");
        busy.Limit.ShouldBe("\"imports\";r=0;t=30");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;")).ShouldBe("2");

        // A reservation whose lease ended does not count: the upload goes through (the third of the hour).
        await ImportSqlAsync(identity.Database, "UPDATE org.ImportUpload SET LeaseUntilUtc = DATEADD(MILLISECOND, 1, StartedAtUtc);");
        (await UploadAsync(hr, Guid.NewGuid(), Body("Employees", ImportCsv))).Status.ShouldBe(HttpStatusCode.Accepted);

        // Ten uploads started in the last hour (aborted or not): 429 until some leave the window.
        await ImportSqlAsync(identity.Database, Reservations(7, "Aborted", "DATEADD(MINUTE, 2, SYSUTCDATETIME())"));
        // A body that is not even a multipart: the 429 comes before reading it (read, it would be a 400), and nothing is reserved. Retry-After is the time
        // until the oldest of the ten leaves the window (PA 10, comment 8066714140), not a share of the hour.
        var before = await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;");
        var hour = await UploadAsync(hr, Guid.NewGuid(), Encoding.UTF8.GetBytes("no es un multipart"));
        hour.Status.ShouldBe(HttpStatusCode.TooManyRequests, hour.Text);
        int.Parse(hour.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture).ShouldBeInRange(3_300, 3_600);
        hour.Policy.ShouldBe("\"imports\";q=10;w=3600", "a quota of the hour: its window");
        hour.Limit.ShouldBe($"\"imports\";r=0;t={hour.RetryAfter}");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;")).ShouldBe(before);
        await ImportSqlAsync(identity.Database, "UPDATE TOP (2) org.ImportUpload SET StartedAtUtc = DATEADD(MINUTE, -61, StartedAtUtc), LeaseUntilUtc = DATEADD(MINUTE, -59, StartedAtUtc) WHERE Status = 'Aborted';");
        (await UploadAsync(hr, Guid.NewGuid(), Body("Employees", Encoding.UTF8.GetBytes("numero\n9\n")))).Status.ShouldBe(HttpStatusCode.Accepted);

        // A key in progress with its lease in force (another request with it is reading its file): 409 with Retry-After, and nothing reserved.
        var key = Guid.NewGuid();
        var person = await ImportScalarAsync(identity.Database, "SELECT TOP (1) CONVERT(varchar(36), UserId) FROM org.ImportUpload WHERE Status = 'Completed';");
        await ImportSqlAsync(identity.Database, $"""
            INSERT INTO api.IdempotencyRecord (TenantId, IdempotencyKey, UserId, RequestHash, Status, CreatedAtUtc, ExpiresAtUtc, LeaseUntilUtc)
            VALUES (@tenant, '{key}', '{person}', NULL, 0, SYSUTCDATETIME(), DATEADD(HOUR, 24, SYSUTCDATETIME()), DATEADD(MINUTE, 2, SYSUTCDATETIME()));
            """);
        var reservations = await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;");
        var inProgress = await UploadAsync(hr, key, Body("Employees", ImportCsv));
        inProgress.Status.ShouldBe(HttpStatusCode.Conflict);
        inProgress.Code.ShouldBe("Conflict");
        inProgress.RetryAfter.ShouldBe("1");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;")).ShouldBe(reservations);

        // Once its lease ends, the key is free again.
        await ImportSqlAsync(identity.Database, $"UPDATE api.IdempotencyRecord SET LeaseUntilUtc = DATEADD(MILLISECOND, 1, CreatedAtUtc) WHERE IdempotencyKey = '{key}';");
        (await UploadAsync(hr, key, Body("Employees", Encoding.UTF8.GetBytes("numero\n10\n")))).Status.ShouldBe(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task PRV_001_without_the_agreement_or_the_container_an_upload_reads_nothing_and_keeps_no_key()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        var key = Guid.NewGuid();
        await using (var api = await ApiServer.StartAsync(identity, services => UseContainer(services, container), dpaAccepted: false))
        {
            using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
            (await UploadAsync(hr, key, Body("Employees", ImportCsv))).Code.ShouldBe("DpaNotAccepted");
        }

        (await BlobsAsync(container)).ShouldBeEmpty();
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;")).ShouldBe("0");
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe("0");

        // Uploads on, but without the container of Imports:ContainerUri (no store): 503 with Retry-After, before anything.
        await using var bare = await ApiServer.StartAsync(identity, TurnOn);
        using var person = await PersonAsync(identity, bare, Roles.HrGeneralist);
        var down = await UploadAsync(person, key, Body("Employees", ImportCsv));
        down.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
        down.RetryAfter.ShouldNotBeNull();
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe("0");
    }

    [Fact]
    public async Task RF_ADM_007_uploads_are_off_by_default_and_then_an_upload_reads_nothing_reserves_nothing_and_counts_no_admission()
    {
        // The container is there, Imports:Enabled is not configured (the default of every environment until 9f-2b, 9f-2c and 9g close, PA 8 of the owner,
        // comment 8066714140): 503 with Retry-After, before the key, the reservation or Blob.
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(
            ServiceDescriptor.Scoped<IImportBlobStore>(provider => new BlobImportStore(container, provider.GetRequiredService<ITenantContext>(), 1024 * 1024))));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var key = Guid.NewGuid();

        var off = await UploadAsync(hr, key, Body("Employees", ImportCsv));
        off.Status.ShouldBe(HttpStatusCode.ServiceUnavailable, off.Text);
        off.RetryAfter.ShouldBe("60");

        // Not even a multipart: the body is not read (read, it would be a 415 or a 400).
        (await UploadAsync(hr, Guid.NewGuid(), Encoding.UTF8.GetBytes("no es un multipart"))).Status.ShouldBe(HttpStatusCode.ServiceUnavailable);

        (await BlobsAsync(container)).ShouldBeEmpty();
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload;")).ShouldBe("0", "no reservation, so no admission");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportJob;")).ShouldBe("0");
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe("0");
    }
}

public abstract partial class StructureEndpointsTests
{
    // Uploads on, as a test that uploads turns them on explicitly (Imports:Enabled is false by default).
    private protected static void TurnOn(IServiceCollection services) => services.PostConfigure<ImportOptions>(static options => options.Enabled = true);

    // The store of the deployed API, over the emulator instead of the account of Imports:ContainerUri; small blocks, so a file takes several. Uploads on.
    private protected static void UseContainer(IServiceCollection services, BlobContainerClient container)
    {
        TurnOn(services);
        services.Replace(ServiceDescriptor.Scoped<IImportBlobStore>(provider => new BlobImportStore(container, provider.GetRequiredService<ITenantContext>(), 1024 * 1024)));
    }

    // Every blob of the container, committed or not: a path with only uncommitted blocks (an upload abandoned before its commit) is listed too.
    private protected static async Task<List<string>> BlobsAsync(BlobContainerClient container)
    {
        List<string> names = [];
        await foreach (var item in container.GetBlobsAsync(new GetBlobsOptions { States = BlobStates.Uncommitted }, Token))
        {
            names.Add(item.Name);
        }

        return names;
    }

    // The paths of the aborted uploads that still hold anything in Storage: a blob, or blocks committed or not (Get Block List, uncommitted included).
    private protected static async Task<List<string>> LeftInStorageAsync(TestDatabase database, BlobContainerClient container)
    {
        var paths = await ImportScalarAsync(database, "SELECT STRING_AGG(BlobPath, ',') FROM org.ImportUpload WHERE Status = 'Aborted';");
        List<string> left = [];
        foreach (var path in (paths ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (await BlocksAsync(container, path) > 0 || await container.GetBlobClient(path).ExistsAsync(Token))
            {
                left.Add(path);
            }
        }

        return left;
    }

    // The blocks at a path, committed and uncommitted; none when nothing is there.
    private protected static async Task<int> BlocksAsync(BlobContainerClient container, string path)
    {
        try
        {
            var list = (await container.GetBlockBlobClient(path).GetBlockListAsync(BlockListTypes.All, cancellationToken: Token)).Value;
            return list.CommittedBlocks.Count() + list.UncommittedBlocks.Count();
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return 0;
        }
    }

    private protected static string Reservations(int count, string status, string leaseUntil) => string.Join('\n', Enumerable.Range(0, count).Select(_ => $"""
        INSERT INTO org.ImportUpload (Id, TenantId, UserId, BlobPath, StartedAtUtc, LeaseUntilUtc, Status, FileCleanupAttempts)
        VALUES (NEWID(), @tenant, NEWID(), LOWER(CONVERT(char(36), @tenant)) + '/' + LOWER(CONVERT(char(36), NEWID())), SYSUTCDATETIME(), {leaseUntil}, '{status}', 0);
        """));

    private protected static async Task ImportSqlAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AppendOnlyTests.ExecuteAsync(connection, statement);
    }

    private protected static async Task<string?> ImportScalarAsync(TestDatabase database, string query)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (await command.ExecuteScalarAsync(Token))?.ToString();
    }

    private protected static async Task<(HttpStatusCode Status, JsonObject? Json)> GetImportAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"{Imports}/{id:D}", Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length > 0 ? JsonNode.Parse(text)!.AsObject() : null);
    }

    private protected sealed record Uploaded(
        HttpStatusCode Status, string Text, JsonObject? Json, string? Location, string? Replayed, string? RetryAfter, string? Policy = null, string? Limit = null)
    {
        public string? Code => Json?["code"]?.GetValue<string>();
    }

    private protected const string Boundary = "----jornada-prueba-9f2a";

    private protected static async Task<Uploaded> UploadAsync(HttpClient client, Guid key, byte[] body, bool chunked = false)
    {
        HttpContent content = chunked ? new StreamContent(new ForwardOnlyStream(body)) : new ByteArrayContent(body);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={Boundary}");
        using var request = new HttpRequestMessage(HttpMethod.Post, Imports) { Content = content };
        request.Headers.Add("Idempotency-Key", key.ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        JsonObject? json = null;
        if (text.StartsWith('{'))
        {
            json = JsonNode.Parse(text)!.AsObject();
        }

        return new Uploaded(
            response.StatusCode,
            text,
            json,
            response.Headers.Location?.OriginalString,
            response.Headers.TryGetValues("Idempotent-Replayed", out var replayed) ? replayed.Single() : null,
            response.Headers.RetryAfter?.Delta is { } delta ? ((int)delta.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            response.Headers.TryGetValues("RateLimit-Policy", out var policy) ? policy.Single() : null,
            response.Headers.TryGetValues("RateLimit", out var limit) ? limit.Single() : null);
    }

    private protected static byte[] Body(
        string? kind, byte[]? file, bool close = true, string? preamble = null, byte[]? secondFile = null, string? extraField = null)
    {
        using var stream = new MemoryStream();
        void Text(string text) => stream.Write(Encoding.UTF8.GetBytes(text));
        if (preamble is not null)
        {
            Text(preamble + "\r\n");
        }

        if (kind is not null)
        {
            Text($"--{Boundary}\r\nContent-Disposition: form-data; name=\"kind\"\r\n\r\n{kind}\r\n");
        }

        foreach (var part in (IEnumerable<byte[]?>)[file, secondFile])
        {
            if (part is null)
            {
                continue;
            }

            Text($"--{Boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"datos.csv\"\r\nContent-Type: text/csv\r\n\r\n");
            stream.Write(part);
            Text("\r\n");
        }

        if (extraField is not null)
        {
            Text($"--{Boundary}\r\nContent-Disposition: form-data; name=\"{extraField}\"\r\n\r\nValidOnly\r\n");
        }

        if (close)
        {
            Text($"--{Boundary}--\r\n");
        }

        return stream.ToArray();
    }

    /// <summary>A body without a known length: the client sends it chunked, so only the count while reading can stop it.</summary>
    private protected sealed class ForwardOnlyStream(byte[] bytes, int failAfter = int.MaxValue) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // A client that leaves half-way: its body breaks after failAfter bytes.
            if (_position >= failAfter)
            {
                throw new IOException("The client left.");
            }

            var read = Math.Min(count, Math.Min(bytes.Length, failAfter) - _position);
            Array.Copy(bytes, _position, buffer, offset, read);
            _position += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A multipart that declares a Content-Length it would only send if read: the API must answer from the header alone.</summary>
    private protected sealed class DeclaredContent : HttpContent
    {
        private readonly long _length;

        public DeclaredContent(long length)
        {
            _length = length;
            Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={Boundary}");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            // A few bytes, then nothing: a server that read the body would wait for the rest instead of answering.
            await stream.WriteAsync(Encoding.UTF8.GetBytes($"--{Boundary}\r\n"));
            await Task.Delay(Timeout.Infinite, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }
    }
}
