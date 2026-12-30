using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Notifications;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.Platform;
using Jornada.Modules.Reporting;
using Jornada.Modules.Reporting.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.Requests;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of an ARCO request with the data of its titular (D56; 08 §4.10; 07 <c>/arco-requests/{id}/respond</c>: "acceso genera <c>ExportJob</c>
/// <c>ArcoAccess</c>"; BLK-F1-033 part 33i-1a), end to end over SQL Server: Compliance names the export of the authorized resolution and asks Reporting
/// for it through the outbox; Reporting queues it and its job writes the package <c>jornada-arco-access/v1</c> that Compliance reads in one
/// <c>SNAPSHOT</c> read through the handlers of each category (here the real ones of <c>Notifications</c>), as its canonical bytes (JCS), whose SHA-256 is
/// that of the file; the completion records the delivery (<c>compl.ArcoCommandRun</c> and the audit) in the transaction of the export, once. Everything
/// under the row-level security of <c>compl</c>, <c>notif</c> and <c>rep</c>; nothing personal reaches a log.
/// </summary>
public sealed partial class ArcoAccessExportTests(SqlServerFixture sql)
{
    private const string AccessResolution = """{"admissibility":"Admissible","category":"Location","grounds":[],"measure":"Deliver"},{"admissibility":"Admissible","category":"Notifications","grounds":[],"measure":"Deliver"}""";

    private static readonly Instant Created = Instant.FromUtc(2027, 7, 1, 15, 0, 0) + Duration.FromMilliseconds(250);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PRV_018_the_access_of_an_answered_request_is_one_canonical_package_whose_file_has_its_SHA_256_and_is_delivered_once()
    {
        var (ana, anaUser, bruno) = (EmployeeId.From(Guid.CreateVersion7()), Guid.CreateVersion7(), Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts((ana, anaUser)));
        await using var database = world.Database;

        // Ana's: two notices about her own record (N-07, N-14) and the answer of another worker to the correction she proposed (N-09), each with its push
        // or e-mail; and what is not hers: a notice of Bruno's, and one of her user in tenant B.
        var proposed = await NotificationAsync(database, TestDatabase.TenantA, anaUser, NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-06-03"}""", "Push", "Email");
        var missing = await NotificationAsync(
            database, TestDatabase.TenantA, anaUser, NotificationCatalog.MissingPunchDetected, """{"fecha_jornada":"2027-06-04","tipo_registro":"ClockOut"}""", "Push");
        var answered = await NotificationAsync(
            database, TestDatabase.TenantA, anaUser, NotificationCatalog.CorrectionResponded, """{"fecha_jornada":"2027-05-28","respuesta":"Rejected"}""", "Email");
        await NotificationAsync(database, TestDatabase.TenantA, bruno, NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-06-09"}""", "Push");
        await NotificationAsync(database, TestDatabase.TenantB, anaUser, NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-06-10"}""", "Push");
        var (request, resolutionSha) = await AnsweredRequestAsync(database, ana.Value, 1, AccessResolution);
        var operatorUser = UserId.From(Guid.CreateVersion7());

        // Compliance names the export and asks for it; Reporting queues it; its job writes and completes it.
        var exportId = (await RequestAsync(database, request, resolutionSha, operatorUser)).Value.ExportId;
        (await RowsAsync(database, $"SELECT ResponseExportJobId, UpdatedByUserId FROM compl.ArcoRequest WHERE Id = '{request}';"))
            .ShouldBe([$"{exportId}|{operatorUser.Value}"]);
        await DispatchAsync(database);
        world.Jobs.Enqueued.ShouldBe([(TestDatabase.TenantA, exportId)], "queued once, in the tenant of the request");
        await GenerateAsync(database, exportId);
        await DispatchAsync(database);

        var job = await ExportAsync(database, exportId);
        (job.Kind, job.Status, job.RequestedByUserId, job.ErrorCode).ShouldBe((nameof(ExportKind.ArcoAccess), nameof(ExportJobStatus.Completed), operatorUser, null));
        job.FiltersJson.ShouldBe($$"""{"arcoRequestId":"{{request}}"}""");
        var file = (await FilesAsync(database, exportId)).ShouldHaveSingleItem();
        (file.FileName, file.ContentType).ShouldBe(($"acceso-arco-{exportId}.json", "application/json"));
        var bytes = world.Blobs.Read(file.BlobPath, "application/json");
        file.Sha256.ShouldBe(SHA256.HashData(bytes), "the SHA-256 of the export is that of its file");
        file.SizeBytes.ShouldBe(bytes.Length);
        var package = JsonNode.Parse(bytes)!.AsObject();
        Jcs.Canonicalize(package).ShouldBe(bytes, "the file is the canonical form (JCS) of its content");

        // The form jornada-arco-access/v1: the request, its resolution, the titular, the cut, and each category ordered with every store of the inventory.
        ((string?)package["schema"], (string?)package["arcoRequestId"], (string?)package["folio"], (string?)package["exportId"]).ShouldBe(
            ("jornada-arco-access/v1", request.ToString(), "A-0001", exportId.ToString()));
        ((string?)package["tenantId"], (string?)package["subjectEmployeeId"], (string?)package["resolutionSha256"])
            .ShouldBe((TestDatabase.TenantA.Value.ToString(), ana.Value.ToString(), Convert.ToHexStringLower(resolutionSha)));
        ((bool?)package["complete"], (int?)package["items"]).ShouldBe((true, 7), "3 notifications and 4 deliveries; Location has its handler (part 33g-1e)");
        Categories(package).ShouldBe(["Location", "Notifications"]);
        var location = Category(package, "Location");
        location["items"]!.GetValue<int>().ShouldBe(0);
        var punchLocation = Store(location["stores"]!.AsArray(), "Sql:time.PunchLocation");
        ((string?)punchLocation["status"], (int?)punchLocation["items"]).ShouldBe(("Delivered", 0), "delivered, empty: she has no punch here");

        var notifications = Category(package, "Notifications");
        var stores = notifications["stores"]!.AsArray();
        stores.Select(static store => (string?)store!["store"]).ShouldBe(["Sql:notif.Notification", "Sql:notif.NotificationDelivery"]);
        var records = Store(stores, "Sql:notif.Notification");
        ((string?)records["status"], (int?)records["items"]).ShouldBe(("Delivered", 3));
        records["itemsSha256"]!.GetValue<string>().ShouldBe(Digest($"{proposed:D}", $"{missing:D}", $"{answered:D}"));
        var own = Record(records, proposed);
        ((string?)own["eventCode"], (string?)own["title"], (bool?)own["thirdPartyDataWithheld"]).ShouldBe(("CorrectionProposed", "Corrección por revisar", false));
        ((string?)own["body"]).ShouldBe("Hay un cambio propuesto en tu registro del jue 03/06. Revísalo y responde si estás de acuerdo.", "as her center shows it");
        own["payload"]!.ToJsonString().ShouldBe("""{"fecha_jornada":"2027-06-03"}""");
        ((string?)own["createdAt"]).ShouldBe("2027-07-01T15:00:00.250Z");
        Record(records, missing)["payload"]!.ToJsonString().ShouldBe("""{"fecha_jornada":"2027-06-04","tipo_registro":"ClockOut"}""");

        // N-09 tells Ana about the record of another worker: she gets that she received it, when and its title; never its values, body, link or subject.
        var third = Record(records, answered);
        third.Select(static field => field.Key).Order(StringComparer.Ordinal).ShouldBe(
            ["createdAt", "deliverAfter", "eventCode", "expiresAt", "isCritical", "readAt", "subjectType", "thirdPartyDataWithheld", "title"]);
        ((bool?)third["thirdPartyDataWithheld"], (string?)third["title"]).ShouldBe((true, "Respuesta a una corrección"));
        foreach (var value in new[] { "2027-05-28", "28/05", "Rejected", "no aceptó" })
        {
            Encoding.UTF8.GetString(bytes).ShouldNotContain(value, Case.Sensitive, "the answer of the other worker");
        }

        Encoding.UTF8.GetString(bytes).ShouldNotContain("2027-06-09", Case.Sensitive, "Bruno's");
        Encoding.UTF8.GetString(bytes).ShouldNotContain("2027-06-10", Case.Sensitive, "tenant B's");

        var deliveries = Store(stores, "Sql:notif.NotificationDelivery");
        ((string?)deliveries["status"], (int?)deliveries["items"]).ShouldBe(("Delivered", 4));
        deliveries["records"]!.AsArray().Select(static record => (string?)record!["id"])
            .ShouldBe([.. new[] { $"{proposed:D}/Push", $"{proposed:D}/Email", $"{missing:D}/Push", $"{answered:D}/Email" }.Order(StringComparer.Ordinal)]);
        deliveries["records"]![0]!["fields"]!.AsObject().Select(static field => field.Key)
            .ShouldBe(["attempts", "channel", "lastErrorCode", "notificationId", "providerMessageId", "sentAt", "status"]);

        // The export says what it holds; the delivery is recorded once per category, with the digest of the output of the pipeline the package carries.
        (job.RowCount, (string?)JsonNode.Parse(job.CutoffJson)!["basis"]).ShouldBe((7, "ArcoAccessReadAt"));
        (await ExportEmployeesAsync(database, exportId)).ShouldBe([ana.Value]);
        (await RowsAsync(database, "SELECT Measure, DataCategory, IsDryRun, ItemCount, HeldCount, OperatorUserId, OutputSha256 FROM compl.ArcoCommandRun ORDER BY DataCategory;"))
            .ShouldBe(
            [
                $"Deliver|Location|False|0|0|{operatorUser.Value}|{location["outputSha256"]}",
                $"Deliver|Notifications|False|7|0|{operatorUser.Value}|{notifications["outputSha256"]}",
            ]);
        var audit = await RowsAsync(database, "SELECT Action, EntityType, EntityId, ScopeJson FROM compl.AuditEntry ORDER BY Seq;");
        audit.Select(static row => string.Join('|', row.Split('|').Take(2))).ShouldBe(
            ["ArcoAccessRequested|ArcoRequest", "ExportRequested|ExportJob", "PersonalDataProcessed|ArcoRequest", "PersonalDataProcessed|ArcoRequest"]);
        audit[3].ShouldContain($"\"packageSha256\":\"{Convert.ToHexStringLower(file.Sha256)}\"");
        audit[3].ShouldContain($"\"exportId\":\"{exportId}\"");

        // Once: a second access of the same resolution is refused; so is a later record of the same delivery (refused by the check that reads the
        // executions first; two completions at the same time are the next test); and the job run again finds its export completed and writes nothing.
        (await RequestAsync(database, request, resolutionSha, operatorUser)).Error!.Code.ShouldBe(ArcoAccessOrders.ArcoAccessAlreadyDelivered);
        (await RecordAgainAsync(database, new ArcoAccessDelivery(request, exportId, ana, resolutionSha, file.Sha256, 7, Created, [])))
            .Code.ShouldBe(ArcoAccessOrders.ArcoAccessAlreadyDelivered);
        await RecordOutsideATransactionAsync(database, new ArcoAccessDelivery(request, exportId, ana, resolutionSha, file.Sha256, 7, Created, []));
        await GenerateAsync(database, exportId);
        (await ExportAsync(database, exportId)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
        (await FilesAsync(database, exportId)).Count.ShouldBe(1);
        world.Blobs.Count.ShouldBe(1);
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.ArcoCommandRun;")).ShouldBe(["2"]);

        // Nothing of Ana, her account, her notices or the operator reaches a log.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { ana.Value.ToString(), anaUser.ToString(), operatorUser.Value.ToString(), "2027-06-03", "Corrección", "A-0001" })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_the_request_of_another_tenant_is_neither_asked_for_nor_read_nor_recorded()
    {
        var ana = EmployeeId.From(Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts((ana, Guid.CreateVersion7())));
        await using var database = world.Database;
        var (request, sha) = await AnsweredRequestAsync(database, ana.Value, 1, AccessResolution);

        // B cannot ask for the access of A's request: under the row-level security of compl it does not exist.
        (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()), TestDatabase.TenantB)).Error!.Code
            .ShouldBe(PersonalDataPipeline.ArcoRequestNotFound);

        // Nor can an export of B that names it (a message of another tenant replayed): the package is never read and nothing is delivered.
        var forged = Guid.CreateVersion7();
        await QueueAsync(database, TestDatabase.TenantB, forged, request);
        await GenerateAsync(database, forged, TestDatabase.TenantB);
        var failed = await ExportAsync(database, forged, TestDatabase.TenantB);
        (failed.Status, failed.ErrorCode).ShouldBe((nameof(ExportJobStatus.Failed), PersonalDataPipeline.ArcoRequestNotFound));
        (await FilesAsync(database, forged, TestDatabase.TenantB)).ShouldBeEmpty();
        world.Blobs.Count.ShouldBe(0);

        // Nor can B record its delivery (MINOR of the review of #449): in the scope of B the request does not exist.
        var categories = new ArcoAccessCategory[] { new(DataCategory.Location, 0, new byte[32]), new(DataCategory.Notifications, 0, new byte[32]) };
        (await RecordAgainAsync(database, new ArcoAccessDelivery(request, forged, ana, sha, new byte[32], 0, Created, categories), TestDatabase.TenantB))
            .Code.ShouldBe(PersonalDataPipeline.ArcoRequestNotFound);

        // Nothing of the access in either tenant: each counted under its own row-level security (and the outbox, which has none, by its column).
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            (await RowsAsync(database, "SELECT COUNT(*) FROM compl.ArcoCommandRun;", tenant)).ShouldBe(["0"], tenant.ToString());
            (await RowsAsync(database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action IN ('ArcoAccessRequested', 'PersonalDataProcessed');", tenant))
                .ShouldBe(["0"], tenant.ToString());
            (await RowsAsync(database, $"SELECT COUNT(*) FROM outbox.OutboxMessage WHERE TenantId = '{tenant.Value}' AND Type LIKE '%RequestExport%';", tenant))
                .ShouldBe(["0"], tenant.ToString());
        }

        // What B wrote is only its forged export, queued and failed.
        (await RowsAsync(database, "SELECT Action FROM compl.AuditEntry ORDER BY Seq;", TestDatabase.TenantB)).ShouldBe(["ExportRequested"]);
        (await RowsAsync(database, "SELECT ResponseExportJobId FROM compl.ArcoRequest;")).ShouldBe(["null"]);
    }

    [Fact]
    public async Task PRV_018_two_completions_of_one_access_at_the_same_time_deliver_it_once_and_the_loser_ends_refused()
    {
        // MINOR of the review of #449: two completions of the same export at once, with READ_COMMITTED_SNAPSHOT (as Azure SQL, 05 §11.3). A lock on
        // compl.ArcoCommandRun held by the test stops the first one when it goes to insert its executions; the second one waits for the lock of the
        // delivery of the request, which the first one holds, and reads only after the first one commits: it ends with ArcoAccessAlreadyDelivered, not
        // with an error of SQL. Without that lock both read no execution and waited here on the table, and in opposite orders of their categories each one
        // then waited on a key of the other in the unique index (request, measure, category): SQL Server ended one as the victim of a deadlock (1205).
        var ana = EmployeeId.From(Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts((ana, Guid.CreateVersion7())), readCommittedSnapshot: true);
        await using var database = world.Database;
        var (request, sha) = await AnsweredRequestAsync(database, ana.Value, 1, AccessResolution);
        var exportId = (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()))).Value.ExportId;
        await DispatchAsync(database);
        await ExecuteAsync(database, $"UPDATE rep.ExportJob SET Status = 'Running', StartedAtUtc = DATEADD(SECOND, 1, RequestedAtUtc) WHERE Id = '{exportId}';");
        var generation = Convert.FromHexString((await RowsAsync(database, $"SELECT RowVersion FROM rep.ExportJob WHERE Id = '{exportId}';")).Single());
        var delivery = new ArcoAccessDelivery(
            request, exportId, ana, sha, new byte[32], 0, Created, [new(DataCategory.Location, 0, new byte[32]), new(DataCategory.Notifications, 0, new byte[32])]);

        await using (var gate = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (Microsoft.Data.SqlClient.SqlTransaction)await gate.BeginTransactionAsync(Token);
            await using (var lockCommand = gate.CreateCommand())
            {
                lockCommand.Transaction = transaction;
                lockCommand.CommandText = "SELECT COUNT(*) FROM compl.ArcoCommandRun WITH (TABLOCKX, HOLDLOCK);";
                await lockCommand.ExecuteScalarAsync(Token);
            }

            var completions = Enumerable.Range(0, 2).Select(_ => CompleteAsync(database, exportId, generation, delivery)).ToArray();
            await BlockedAsync(database, 2);
            (await WaitingLocksAsync(database)).ShouldBe(["APPLICATION", "OBJECT"], "one on the table of the test, the other on the lock of the delivery");
            await transaction.RollbackAsync(Token);
            var outcomes = await Task.WhenAll(completions);
            outcomes.ShouldBe(["Completed", ArcoAccessOrders.ArcoAccessAlreadyDelivered], ignoreOrder: true);
        }

        (await RowsAsync(database, $"SELECT DataCategory, COUNT(*) FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{request}' GROUP BY DataCategory ORDER BY DataCategory;"))
            .ShouldBe(["Location|1", "Notifications|1"]);
        (await FilesAsync(database, exportId)).Count.ShouldBe(1);
        (await ExportAsync(database, exportId)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'PersonalDataProcessed';")).ShouldBe(["2"], "the winner's, one per category");
    }

    [Fact]
    public async Task PRV_018_the_unique_key_of_the_executions_still_refuses_a_delivery_that_a_writer_without_the_lock_is_recording()
    {
        // The second barrier, behind the lock of the delivery: a writer that does not take it (none does) is inserting the execution of one category and has
        // not committed when a completion reads. With READ_COMMITTED_SNAPSHOT the completion reads none and goes to insert its own, waits on the key of that
        // category in the unique index (request, measure, category), and, once the writer commits, ends with ArcoAccessAlreadyDelivered, not with an error
        // of SQL; nothing of it stays.
        var ana = EmployeeId.From(Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts((ana, Guid.CreateVersion7())), readCommittedSnapshot: true);
        await using var database = world.Database;
        var (request, sha) = await AnsweredRequestAsync(database, ana.Value, 1, AccessResolution);
        var exportId = (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()))).Value.ExportId;
        await DispatchAsync(database);
        await ExecuteAsync(database, $"UPDATE rep.ExportJob SET Status = 'Running', StartedAtUtc = DATEADD(SECOND, 1, RequestedAtUtc) WHERE Id = '{exportId}';");
        var generation = Convert.FromHexString((await RowsAsync(database, $"SELECT RowVersion FROM rep.ExportJob WHERE Id = '{exportId}';")).Single());
        var delivery = new ArcoAccessDelivery(
            request, exportId, ana, sha, new byte[32], 0, Created, [new(DataCategory.Location, 0, new byte[32]), new(DataCategory.Notifications, 0, new byte[32])]);

        await using (var writer = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (Microsoft.Data.SqlClient.SqlTransaction)await writer.BeginTransactionAsync(Token);
            await using (var insert = writer.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = $"""
                    INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId,
                        StartedAtUtc, CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
                    VALUES (NEWID(), '{TestDatabase.TenantA.Value}', '{request}', 0x{Convert.ToHexString(sha)}, 'Deliver', 'Location', 0, NEWID(),
                        '2027-07-01T15:00:00', '2027-07-01T15:00:00', 0, 0, 0x{Convert.ToHexString(new byte[32])});
                    """;
                await insert.ExecuteNonQueryAsync(Token);
            }

            var completion = CompleteAsync(database, exportId, generation, delivery);
            await BlockedAsync(database, 1);
            (await WaitingLocksAsync(database)).ShouldBe(["KEY"], "on the key of the category in the unique index, not on the lock of the delivery");
            await transaction.CommitAsync(Token);
            (await completion).ShouldBe(ArcoAccessOrders.ArcoAccessAlreadyDelivered);
        }

        (await RowsAsync(database, $"SELECT DataCategory, COUNT(*) FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{request}' GROUP BY DataCategory ORDER BY DataCategory;"))
            .ShouldBe(["Location|1"], "the writer's, and nothing of the completion");
        (await FilesAsync(database, exportId)).ShouldBeEmpty();
        (await ExportAsync(database, exportId)).Status.ShouldBe(nameof(ExportJobStatus.Running));
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'PersonalDataProcessed';")).ShouldBe(["0"]);
    }

    [Fact]
    public async Task PRV_018_an_access_is_delivered_only_with_its_package_and_the_pipeline_only_simulates_it()
    {
        // MINOR of the review of #449: executed for real through the pipeline, an access would record Deliver with no package (AccessAsync only counts),
        // and the request could no longer ask for it (ArcoAccessAlreadyDelivered). It is refused, and records nothing; its simulation is still allowed.
        var (ana, anaUser) = (EmployeeId.From(Guid.CreateVersion7()), Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts((ana, anaUser)));
        await using var database = world.Database;
        await NotificationAsync(database, TestDatabase.TenantA, anaUser, NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-06-03"}""", "Push");
        var (request, sha) = await AnsweredRequestAsync(database, ana.Value, 1, AccessResolution);
        var operatorUser = UserId.From(Guid.CreateVersion7());
        ExecuteArcoMeasureCommand Measure(DataCategory category, bool dryRun) =>
            new(TestDatabase.TenantA, request, sha, category, PersonalDataOperation.Access, operatorUser, dryRun);

        foreach (var category in new[] { DataCategory.Location, DataCategory.Notifications })
        {
            ((await SendAsync(database, TestDatabase.TenantA, Measure(category, dryRun: false))).Error?.Code)
                .ShouldBe(PersonalDataPipeline.ArcoAccessOnlyByPackage, category.ToString());
        }

        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.ArcoCommandRun), (SELECT COUNT(*) FROM compl.AuditEntry), (SELECT COUNT(*) FROM compl.PurgeLogEntry);"))
            .ShouldBe(["0|0|0"]);

        var simulated = (await SendAsync(database, TestDatabase.TenantA, Measure(DataCategory.Notifications, dryRun: true))).Value;
        (simulated.AlreadyDone, simulated.ItemCount).ShouldBe((false, 2), "the notification and its push, counted");

        // The delivery goes with its package, once, and the simulation did not take its place.
        var exportId = (await RequestAsync(database, request, sha, operatorUser)).Value.ExportId;
        await DispatchAsync(database);
        await GenerateAsync(database, exportId);
        (await ExportAsync(database, exportId)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
        (await RowsAsync(database, "SELECT Measure, DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun ORDER BY IsDryRun DESC, DataCategory;"))
            .ShouldBe(["Deliver|Notifications|True|2", "Deliver|Location|False|0", "Deliver|Notifications|False|2"]);
        ((await SendAsync(database, TestDatabase.TenantA, Measure(DataCategory.Notifications, dryRun: false))).Error?.Code)
            .ShouldBe(PersonalDataPipeline.ArcoAccessOnlyByPackage, "not even after the delivery");
    }

    [Fact]
    public async Task PRV_018_a_worker_without_an_account_gets_a_package_that_says_each_store_delivered_nothing()
    {
        var carla = EmployeeId.From(Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts());
        await using var database = world.Database;
        await NotificationAsync(database, TestDatabase.TenantA, Guid.CreateVersion7(), NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-06-03"}""", "Push");
        var (request, sha) = await AnsweredRequestAsync(
            database, carla.Value, 1, """{"admissibility":"Admissible","category":"Notifications","grounds":[],"measure":"Deliver"}""");

        var exportId = (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()))).Value.ExportId;
        await DispatchAsync(database);
        await GenerateAsync(database, exportId);

        var job = await ExportAsync(database, exportId);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 0));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, exportId)).Single().BlobPath, "application/json"))!.AsObject();
        ((bool?)package["complete"], (int?)package["items"]).ShouldBe((true, 0), "every store of the category has its handler, and none holds anything of hers");
        Category(package, "Notifications")["stores"]!.ToJsonString().ShouldBe(
            $$"""[{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"Sql:notif.Notification"},{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"Sql:notif.NotificationDelivery"}]""");
        (await RowsAsync(database, "SELECT Measure, DataCategory, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["Deliver|Notifications|0"]);
    }

    [Fact]
    public async Task PRV_018_an_access_is_asked_for_only_as_the_intact_resolution_orders_it_and_only_its_last_export_delivers_it()
    {
        var ana = EmployeeId.From(Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts((ana, Guid.CreateVersion7())));
        await using var database = world.Database;
        var (request, sha) = await AnsweredRequestAsync(database, ana.Value, 1, AccessResolution);
        var (suppression, suppressionSha) = await AnsweredRequestAsync(
            database, ana.Value, 2, """{"admissibility":"Admissible","category":"Notifications","grounds":[],"measure":"Suppress"}""");
        var operatorUser = UserId.From(Guid.CreateVersion7());

        (await RequestAsync(database, request, new byte[32], operatorUser)).Error!.Code.ShouldBe(PersonalDataPipeline.ArcoResolutionMismatch);
        (await RequestAsync(database, suppression, suppressionSha, operatorUser)).Error!.Code
            .ShouldBe(PersonalDataPipeline.ArcoMeasureNotResolved, "the resolution suppresses, it delivers nothing");
        (await RequestAsync(database, Guid.CreateVersion7(), sha, operatorUser)).Error!.Code.ShouldBe(PersonalDataPipeline.ArcoRequestNotFound);
        (await RowsAsync(database, "SELECT COUNT(*) FROM outbox.OutboxMessage;")).ShouldBe(["0"], "a refusal asks Reporting for nothing");

        // Asked for twice before it is generated: the request names the second export, so the first one fails and delivers nothing.
        var first = (await RequestAsync(database, request, sha, operatorUser)).Value.ExportId;
        var second = (await RequestAsync(database, request, sha, operatorUser)).Value.ExportId;
        await DispatchAsync(database);
        world.Jobs.Enqueued.Select(static job => job.Export).ShouldBe([first, second]);
        await GenerateAsync(database, first);
        var superseded = await ExportAsync(database, first);
        (superseded.Status, superseded.ErrorCode).ShouldBe((nameof(ExportJobStatus.Failed), ArcoAccessOrders.ArcoAccessExportSuperseded));
        (await FilesAsync(database, first)).ShouldBeEmpty();
        world.Blobs.Commits.ShouldBe(0, "the package of an export the request no longer names is not even read");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.ArcoCommandRun;")).ShouldBe(["0"]);

        await GenerateAsync(database, second);
        (await ExportAsync(database, second)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
        (await RowsAsync(database, $"SELECT DataCategory FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{request}' ORDER BY DataCategory;"))
            .ShouldBe(["Location", "Notifications"]);

        // A request closed between its access and the generation (the responsible marked it effected) no longer orders it: the export fails with the code
        // of Compliance, and nothing is delivered or kept.
        var (closed, closedSha) = await AnsweredRequestAsync(database, ana.Value, 3, AccessResolution);
        var late = (await RequestAsync(database, closed, closedSha, operatorUser)).Value.ExportId;
        await DispatchAsync(database);
        await ExecuteAsync(database, $"UPDATE compl.ArcoRequest SET Status = 'Effected', ClosedAtUtc = '2027-07-20T17:00:00' WHERE Id = '{closed}';");
        await GenerateAsync(database, late);
        var failed = await ExportAsync(database, late);
        (failed.Status, failed.ErrorCode).ShouldBe((nameof(ExportJobStatus.Failed), PersonalDataPipeline.ArcoRequestNotAnswered));
        (await FilesAsync(database, late)).ShouldBeEmpty();
        world.Blobs.Count.ShouldBe(1, "the package of the second export only");
        (await RowsAsync(database, $"SELECT COUNT(*) FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{closed}';")).ShouldBe(["0"]);
    }

    private static Task<Result<ArcoAccessRequested>> RequestAsync(TestDatabase database, Guid request, byte[] sha, UserId operatorUser, TenantId? tenant = null) =>
        SendAsync(database, tenant ?? TestDatabase.TenantA, new RequestArcoAccessCommand(tenant ?? TestDatabase.TenantA, request, sha, operatorUser));

    private static async Task<Result<T>> SendAsync<T>(TestDatabase database, TenantId tenant, ICommand<T> command)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
    }

    // As the worker delivers the outbox: every message to its consumer, until none is left.
    private static async Task DispatchAsync(TestDatabase database)
    {
        var dispatcher = database.Services.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await PunchPipelineTests.EventsAsync(database)).Where(static message => message.ProcessedAtUtc is null).Select(static message => message.LastError)
            .ShouldBeEmpty("every message was delivered");
    }

    // As Hangfire runs the generation, inside its tenant (TenantJobFilter), on its last attempt.
    private static async Task GenerateAsync(TestDatabase database, Guid export, TenantId? tenant = null)
    {
        var current = tenant ?? TestDatabase.TenantA;
        using var tenantScope = TenantScope.Begin(current);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().RunAsync(current, export, null, Token);
    }

    // An export of the access of request, queued in tenant as Reporting queues the one another module asks for.
    private static async Task QueueAsync(TestDatabase database, TenantId tenant, Guid export, Guid request) =>
        (await SendAsync(
            database, tenant, new QueueRequestedExportCommand(export, RequestedExportKind.ArcoAccess, request, UserId.From(Guid.CreateVersion7()), Created)))
        .IsSuccess.ShouldBeTrue();

    // The delivery recorded again, after the first one, in the tenant given and in a transaction of its own, as the completion of the export records it:
    // refused by Compliance, with its code.
    private static async Task<ArcoAccessRefusedException> RecordAgainAsync(TestDatabase database, ArcoAccessDelivery delivery, TenantId? tenant = null)
    {
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var packages = scope.ServiceProvider.GetRequiredService<IArcoAccessPackages>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        return await Should.ThrowAsync<ArcoAccessRefusedException>(() => unitOfWork.ExecuteInTransactionAsync(
            async cancellationToken =>
            {
                await packages.RecordDeliveredAsync(delivery, UserId.From(Guid.CreateVersion7()), cancellationToken);
                return Result.Success(0);
            },
            Token));
    }

    // The delivery recorded outside a transaction: refused before it reads anything (its lock would end with nothing to hold it).
    private static async Task RecordOutsideATransactionAsync(TestDatabase database, ArcoAccessDelivery delivery)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var packages = scope.ServiceProvider.GetRequiredService<IArcoAccessPackages>();
        await Should.ThrowAsync<InvalidOperationException>(() => packages.RecordDeliveredAsync(delivery, UserId.From(Guid.CreateVersion7()), Token));
    }

    // One completion of the export as the generation that took it sends it, in its own scope and transaction: how it ended.
    private static async Task<string> CompleteAsync(TestDatabase database, Guid export, byte[] generation, ArcoAccessDelivery delivery)
    {
        await Task.Yield();
        var file = new StoredExportFile($"acceso-arco-{export}.json", ExportBlobPaths.New(TestDatabase.TenantA, export), "application/json", new byte[32], 2);
        try
        {
            var result = await SendAsync(database, TestDatabase.TenantA, new CompleteArcoAccessExportCommand(export, generation, file, delivery));
            return result.IsSuccess ? "Completed" : result.Error!.Code;
        }
        catch (ExportGenerationException refused)
        {
            return refused.Code;
        }
    }

    // The kinds of the locks the sessions of the database of the test wait on, in order (sys.dm_tran_locks: OBJECT, KEY, APPLICATION…).
    private static Task<List<string>> WaitingLocksAsync(TestDatabase database) =>
        RowsAsync(database, "SELECT resource_type FROM sys.dm_tran_locks WHERE request_status = 'WAIT' AND resource_database_id = DB_ID() ORDER BY resource_type;");

    // Waits until count sessions of the database of the test wait on a lock (the one the test holds, or the one of the first that waits on it).
    private static async Task BlockedAsync(TestDatabase database, int count)
    {
        await using var connection = await database.OpenAsync();
        for (var attempt = 0; attempt < 600; attempt++)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0;";
            if ((int)(await command.ExecuteScalarAsync(Token))! >= count)
            {
                return;
            }

            await Task.Delay(50, Token);
        }

        throw new TimeoutException($"{count} sessions never waited on the lock of the test.");
    }

    private static async Task<ExportJob> ExportAsync(TestDatabase database, Guid export, TenantId? tenant = null)
    {
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().ExportJobs.AsNoTracking().SingleAsync(job => job.Id == export, Token);
    }

    private static async Task<List<ExportFile>> FilesAsync(TestDatabase database, Guid export, TenantId? tenant = null)
    {
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().ExportFiles.AsNoTracking()
            .Where(file => file.ExportJobId == export).ToListAsync(Token);
    }

    private static async Task<List<Guid>> ExportEmployeesAsync(TestDatabase database, Guid export)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().ExportEmployees.AsNoTracking()
            .Where(row => row.ExportJobId == export).Select(static row => row.EmployeeId).ToListAsync(Token);
    }

    private static List<string?> Categories(JsonObject package) =>
        [.. package["categories"]!.AsArray().Select(static category => (string?)category!["category"])];

    private static JsonObject Category(JsonObject package, string name) =>
        package["categories"]!.AsArray().Single(category => (string?)category!["category"] == name)!.AsObject();

    private static JsonObject Store(JsonArray stores, string name) => stores.Single(store => (string?)store!["store"] == name)!.AsObject();

    private static JsonObject Record(JsonObject store, Guid id) =>
        store["records"]!.AsArray().Single(record => (string?)record!["id"] == id.ToString())!["fields"]!.AsObject();

    // The SHA-256 of the JCS array of the ids in ordinal order (the version 1 of 33c-2), written here by hand, in lower-case hex.
    private static string Digest(params string[] items) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes("[" + string.Join(',', items.Order(StringComparer.Ordinal).Select(static item => $"\"{item}\"")) + "]")));

    // A notification of recipient, created at Created, with its deliveries skipped on the channels given, as 21e-1 writes them.
    private static async Task<Guid> NotificationAsync(
        TestDatabase database, TenantId tenant, Guid recipient, NotificationEventDefinition definition, string payload,
        params string[] channels)
    {
        var id = Guid.CreateVersion7();
        await NotificationCenterTests.InsertAsync(database, tenant.Value, recipient, id, Created, definition, payload);
        await using var connection = await database.OpenAsync(tenant);
        foreach (var channel in channels)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO notif.NotificationDelivery (TenantId, NotificationId, Channel, Status, Attempts, LastErrorCode)
                VALUES (@tenant, @id, @channel, 'Skipped', 0, 'ChannelDisabled');
                """;
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@channel", channel);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        return id;
    }

    // An access request of the worker, answered, with its authorized resolution in canonical form (JCS) with the decisions given, and its SHA-256.
    private static async Task<(Guid Request, byte[] Sha)> AnsweredRequestAsync(TestDatabase database, Guid subject, int folio, string decisions)
    {
        var (request, user) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var folioText = string.Create(CultureInfo.InvariantCulture, $"A-{folio:0000}");
        var json = $$"""{"controller":"Employer","decidedAt":"2027-07-15T17:00:00.000Z","decidedBy":"{{user}}","decisions":[{{decisions}}],"folio":"{{folioText}}","requestId":"{{request}}","right":"Access","v":1}""";
        var sha = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        await ExecuteAsync(database, $"""
            INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject,
                ReceivedAtUtc, ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, AnsweredAtUtc, OutcomeCode, EffectDueDate, CreatedByUserId)
            VALUES ('{request}', @tenant, {folio}, '{folioText}', 'Access', 'Employer', 'HumanResources', 'Email', '{subject}', 1, '2027-07-01T15:00:00', '2027-07-01',
                'Answered', '2027-07-22', '2027-07-29', '2027-07-15T17:00:00', 'Granted', '2027-08-05', '{user}');
            INSERT INTO compl.ArcoResolution (TenantId, ArcoRequestId, CanonicalVersion, DecidedByUserId, DecidedAtUtc, OutcomeCode, CanonicalJson, ResolutionSha256)
            VALUES (@tenant, '{request}', 1, '{user}', '2027-07-15T17:00:00', 'Granted', N'{json}', 0x{Convert.ToHexString(sha)});
            """);
        return (request, sha);
    }

    private static async Task ExecuteAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    // Each row of the tenant given (A by default), under its row-level security, as its columns joined by '|': null, lower-case hex for binary,
    // invariant text for the rest.
    private static async Task<List<string>> RowsAsync(TestDatabase database, string query, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => reader.IsDBNull(column) ? "null"
                : reader.GetValue(column) is byte[] bytes ? Convert.ToHexStringLower(bytes) : Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    /// <summary>
    /// The host of the API and of the worker over one database: Platform, Organization, Scheduling, TimeTracking and Attendance (the handlers of their
    /// stores, parts 33i-1c-1, 33i-1c-2, 33i-1b-1 and 33i-1d-1), Compliance (the ARCO requests, the pipeline and the audit log), Requests (the handlers of
    /// its steps and notes, its delegations and escalations, and its requests and their events: parts 33i-1e-2b, 33i-1e-3 and 33i-1e-4), Notifications (the handlers of the category) and Reporting (the handler of its daily facts) with its worker,
    /// its outbox and a store of files in memory; the attendance, the
    /// punches and the facts of the authority exports behind the doubles of part 29f, which nothing here reads; the accounts of the workers given; the
    /// generation driven by the test.
    /// </summary>
    private async Task<World> WorldAsync(Accounts accounts, bool withIdentity = false, bool readCommittedSnapshot = false)
    {
        var logs = new Logs();
        var blobs = new Blobs();
        var jobs = new Jobs();
        var sources = new ExportSources(null);
        var signing = new ManifestSigningOptions { ActiveKey = "export-signing-v1" };
        signing.PublishedKeys.Add("export-signing-v1");
        var database = await TestDatabase.CreateAsync(
            sql, withOutbox: true, withRoles: true, withIdentity: withIdentity, withDataKeys: true, withLedger: true, withSchedules: true, withPunches: true,
            withAttendance: true, withReporting: true, withRequests: true, withNotifications: true, readCommittedSnapshot: readCommittedSnapshot, configure: services =>
        {
            services.AddLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddSchedulingModule();
            services.AddTimeTrackingModule();
            services.AddAttendanceModule();
            services.AddComplianceModule();
            services.AddRequestsModule();
            services.AddNotificationsModule();
            services.AddReportingModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
            services.AddSingleton<IRecipientQueries>(accounts);
            services.AddSingleton<IAttendanceQueries>(sources.Attendance);
            services.AddSingleton<ITimeTrackingQueries>(sources.TimeTracking);
            services.AddSingleton<ICorrectionExportQueries>(sources.Corrections);
            services.AddSingleton<IIntegrityLedger>(sources.Ledger);
            services.AddSingleton<IAgreementEvidence>(sources.Agreements);
            services.AddSingleton<IIntegrityEvidence>(new EvidenceDouble());
            services.AddSingleton<IManifestSigner>(new LocalManifestKeys(signing));
            services.AddUnusedExportServices();
            services.AddUnusedHangfire();
            services.AddOutboxDispatcher();
            services.AddSingleton(blobs);
            services.AddScoped<IExportBlobStore, MemoryExportStore>();
            services.AddSingleton<IExportGenerationJobs>(jobs);
            services.AddReportingWorker();
        });
        return new World(database, logs, blobs, jobs);
    }

    private sealed record World(TestDatabase Database, Logs Logs, Blobs Blobs, Jobs Jobs);

    /// <summary>The accounts of the workers (Organization, <c>Recipients</c>): the user of each worker given.</summary>
    private sealed class Accounts(params (EmployeeId Employee, Guid User)[] accounts) : IRecipientQueries
    {
        public ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access never looks for a recipient to notify.");

        public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            ValueTask.FromResult(accounts.Where(account => account.Employee == employee).Select(static account => (UserId?)UserId.From(account.User)).FirstOrDefault());

        public ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
            Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access never looks for recipients to notify.");

        public ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access never looks for recipients to notify.");

        public ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
            EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access never looks for recipients to notify.");

        public ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
            EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access never looks for recipients to notify.");
    }

    /// <summary>The generations Reporting enqueues in Hangfire, recorded: the test runs them itself.</summary>
    private sealed class Jobs : IExportGenerationJobs
    {
        public List<(TenantId Tenant, Guid Export)> Enqueued { get; } = [];

        public void Enqueue(TenantId tenant, Guid exportId) => Enqueued.Add((tenant, exportId));
    }

    /// <summary>The container <c>exports</c>, in memory: each committed blob by its path, with its type.</summary>
    private sealed class Blobs
    {
        private readonly Dictionary<string, (byte[] Content, string ContentType)> _blobs = new(StringComparer.Ordinal);

        /// <summary>How many blobs were committed, deleted or not since.</summary>
        public int Commits { get; private set; }

        public int Count
        {
            get
            {
                lock (_blobs)
                {
                    return _blobs.Count;
                }
            }
        }

        public byte[] Read(string path, string contentType)
        {
            lock (_blobs)
            {
                var (content, type) = _blobs[path];
                type.ShouldBe(contentType);
                return content;
            }
        }

        public void Commit(string path, byte[] content, string contentType)
        {
            lock (_blobs)
            {
                _blobs.TryAdd(path, (content, contentType)).ShouldBeTrue("a blob is never overwritten");
                Commits++;
            }
        }

        public bool Delete(string path)
        {
            lock (_blobs)
            {
                return _blobs.Remove(path);
            }
        }
    }

    /// <summary>The store of the files of the exports over <see cref="Blobs"/>, with the paths of the tenant of the scope (as <c>BlobExportStore</c>).</summary>
    private sealed class MemoryExportStore(Blobs blobs, ITenantContext tenantContext) : IExportBlobStore
    {
        private TenantId Tenant => tenantContext.TenantId ?? throw new InvalidOperationException("The store of the exports works in the scope of a tenant.");

        public string NewPath(Guid exportJobId) => ExportBlobPaths.New(Tenant, exportJobId);

        public IExportBlobUpload Start(string path, string contentType) => new Upload(blobs, Checked(path), contentType);

        public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(new MemoryStream(blobs.Read(Checked(path), "application/json"), writable: false));

        public Task<bool> DeleteAsync(string path, CancellationToken cancellationToken) => Task.FromResult(blobs.Delete(Checked(path)));

        private string Checked(string path) =>
            ExportBlobPaths.IsOf(path, Tenant) ? path : throw new ArgumentException("The path is not of an export of the tenant of the scope.", nameof(path));

        private sealed class Upload(Blobs blobs, string path, string contentType) : IExportBlobUpload
        {
            private readonly MemoryStream _content = new();

            public Stream Content => _content;

            public Task CommitAsync(CancellationToken cancellationToken)
            {
                blobs.Commit(path, _content.ToArray(), contentType);
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => _content.DisposeAsync();
        }
    }

    /// <summary>What the modules log, with its exception and the values of its state, as text.</summary>
    private sealed class Logs : ILoggerProvider
    {
        private readonly List<string> _entries = [];

        public string Text()
        {
            lock (_entries)
            {
                return string.Join('\n', _entries);
            }
        }

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private void Add(string entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        private sealed class Logger(Logs logs) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(';', pairs.Select(static pair => $"{pair.Key}={pair.Value}")) : string.Empty;
                logs.Add($"{logLevel}|{eventId.Id}|{formatter(state, exception)}|{values}|{exception}");
            }
        }
    }
}
