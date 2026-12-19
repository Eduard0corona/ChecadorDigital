using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of the notices of the escalated missing punches of a worker (BLK-F1-033 part 33i-1d-2a; D56, D59; 08 §4.10, "Solicitudes": the access
/// "Procede"): <c>notif.MissingPunchEscalationNotice</c> of <c>Requests</c> in the package <c>jornada-arco-access/v1</c>, with the notices of its titular and
/// nothing else: not the notice of a colleague, not the notification the manager received about her (which is the manager's), not who changed a notice,
/// and nothing of tenant B; nothing personal in a log. Under a legal hold the access still delivers, and no notice is suppressed, blocked, dissociated or
/// erased by term, nor is a hold asked.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private const string NoticeResolution =
        """{"admissibility":"Admissible","category":"Notifications","grounds":[],"measure":"Deliver"},{"admissibility":"Admissible","category":"Requests","grounds":[],"measure":"Deliver"}""";

    private const string NoticeStore = "Sql:notif.MissingPunchEscalationNotice";

    private static readonly string[] NoticeFields =
    [
        "attempts", "channel", "closedReason", "createdAt", "deliveredAt", "lastAttemptAt", "missingPunchId", "missingType", "occurrenceId", "recipientCategory",
        "status", "updatedAt", "workdayDate",
    ];

    [Fact]
    public async Task PRV_018_the_access_delivers_the_notices_of_the_escalated_missing_punches_of_the_worker_and_nothing_of_their_recipients_her_colleague_or_tenant_B()
    {
        var org = new OrganizationWorld();
        var notices = new NoticeWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedNoticesAsync(database, org, notices);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, NoticeResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode).ShouldBe((nameof(ExportJobStatus.Completed), null));
        var bytes = world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var package = JsonNode.Parse(bytes)!.AsObject();
        Categories(package).ShouldBe(["Notifications", "Requests"]);
        ((bool?)package["complete"]).ShouldBe(false, "the other stores of Requests are still to be written");

        // The store delivered with Ana's two notices, each by its key in the tenant, with the digest of both keys.
        var requests = Category(package, "Requests")["stores"]!.AsArray();
        var store = Store(requests, NoticeStore);
        ((string?)store["status"], (int?)store["items"]).ShouldBe(("Delivered", 2));
        var (delivered, closed) = ($"{notices.AnaDelivered:D}/Web", $"{notices.AnaClosed:D}/Web");
        ((string?)store["itemsSha256"]).ShouldBe(Digest(delivered, closed));
        Ids(store).ShouldBe([.. new[] { delivered, closed }.Order(StringComparer.Ordinal)]);

        // Each notice field by field: the occurrence and the row of Attendance, the date of the workday as a date, the type, the category of routing, and
        // what happened to it with its instants in UTC to the millisecond; never the worker, the tenant, who changed it or its version.
        var one = Fields(store, delivered);
        one.Select(static field => field.Key).ShouldBe(NoticeFields);
        ((string?)one["occurrenceId"], (string?)one["channel"], (string?)one["missingPunchId"], (string?)one["workdayDate"], (string?)one["missingType"])
            .ShouldBe((notices.AnaDelivered.ToString(), "Web", notices.AnaDeliveredRow.ToString(), "2026-09-17", "ClockOut"));
        ((string?)one["recipientCategory"], (string?)one["status"], (long?)one["attempts"], (string?)one["closedReason"])
            .ShouldBe(("Manager", "Delivered", 2L, null));
        ((string?)one["createdAt"], (string?)one["lastAttemptAt"], (string?)one["deliveredAt"], (string?)one["updatedAt"])
            .ShouldBe(("2026-09-19T06:00:00.250Z", "2026-09-19T06:05:00.123Z", "2026-09-19T06:05:00.123Z", "2026-09-19T06:05:00.123Z"));
        var other = Fields(store, closed);
        ((string?)other["workdayDate"], (string?)other["missingType"], (string?)other["recipientCategory"], (string?)other["status"], (string?)other["closedReason"])
            .ShouldBe(("2026-09-15", "ClockIn", "Hr", "Closed", "Resolved"));
        ((long?)other["attempts"], (string?)other["deliveredAt"], (string?)other["lastAttemptAt"]).ShouldBe((1L, null, "2026-09-17T06:00:00.000Z"));

        // The notification the manager received about her (N-14 escalated) is the manager's: not in her notifications, nor anywhere in her package.
        var mine = Store(Category(package, "Notifications")["stores"]!.AsArray(), "Sql:notif.Notification");
        ((string?)mine["status"], (int?)mine["items"]).ShouldBe(("Delivered", 0));

        // Nothing of Bruno's notice, of the manager, of who wrote or changed a notice, or of tenant B.
        foreach (var absent in new[] { notices.BrunoOccurrence, notices.BrunoRow, notices.InB, notices.InBRow, notices.ManagerUser, notices.ManagerNotification, org.Hr })
        {
            text.ShouldNotContain(absent.ToString(), Case.Insensitive);
        }

        foreach (var value in new[] { "2026-09-12", "2026-09-13", "BreakStart", "BreakEnd" })
        {
            text.ShouldNotContain(value, Case.Sensitive, "the dates and types of the notices of Bruno and of tenant B");
        }

        // Nothing of Ana or of her notices reaches a log.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { org.Ana.ToString(), org.AnaUser.ToString(), notices.AnaDelivered.ToString(), notices.AnaClosed.ToString(), notices.AnaDeliveredRow.ToString(), "/Web" })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_an_escalated_missing_punch_gets_the_store_of_the_notices_delivered_empty()
    {
        // Carlos, the boss Ana had, is a worker with no notice of his own: the store says so, with the digest of no item.
        var org = new OrganizationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedNoticesAsync(database, org, new NoticeWorld());
        var (request, sha) = await AnsweredRequestAsync(database, org.Carlos, 1, NoticeResolution);

        var job = await AccessExportAsync(database, request, sha);
        job.Status.ShouldBe(nameof(ExportJobStatus.Completed));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"))!.AsObject();
        Store(Category(package, "Requests")["stores"]!.AsArray(), NoticeStore).ToJsonString()
            .ShouldBe($$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{NoticeStore}}"}""");
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_still_delivers_and_no_notice_is_suppressed_blocked_dissociated_or_erased_by_term_nor_a_hold_asked()
    {
        var org = new OrganizationWorld();
        var notices = new NoticeWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedNoticesAsync(database, org, notices);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{org.Ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "Requests"));
        var before = await NoticeSnapshotAsync(database);

        // The handler as the pipeline calls it, with the real filter of Requests: the suppression does not apply, the block of a resolution records only the
        // resolution, the dissociation keeps the pseudonymous row (it has no note), the block by term is of BLK-F2-001 and R-LAB never deletes. Nothing is
        // erased, so the filter is never asked, for Ana (held) or Bruno.
        foreach (var worker in new[] { org.Ana, org.Bruno })
        {
            var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
            var suppressed = await NoticeHandlerAsync(database, (handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token));
            (suppressed.Result.Applies, suppressed.Result.NotApplicableGround, suppressed.Asked).ShouldBe((false, PersonalDataGround.LegalObligation, 0));
            var blocked = await NoticeHandlerAsync(database, (handler, holds) => handler.BlockAsync(Personal(subject, holds), Token));
            (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0));
            foreach (var selection in new RetentionSelection[] { new RetentionSelection.OfSubjects(subject), new RetentionSelection.RecordedBefore(Created) })
            {
                var dissociated = await NoticeHandlerAsync(database, (handler, holds) => handler.ExpireAsync(Term(RetentionMeasure.Dissociate, selection, holds), Token));
                (dissociated.Result.Applies, dissociated.Result.Outcomes.Count, dissociated.Asked).ShouldBe((true, 0, 0));
                foreach (var (measure, pending) in new[] { (RetentionMeasure.Block, "BLK-F2-001"), (RetentionMeasure.Delete, "never deletes") })
                {
                    (await Should.ThrowAsync<InvalidOperationException>(() => NoticeHandlerAsync(
                        database, (handler, holds) => handler.ExpireAsync(Term(measure, selection, holds), Token))))
                        .Message.ShouldContain(pending, Case.Sensitive, $"{measure}");
                }
            }
        }

        // The hold is real: the filter of Requests holds Ana and not Bruno.
        (await NoticeHeldAsync(database, org.Ana), await NoticeHeldAsync(database, org.Bruno)).ShouldBe((true, false));

        // The access is no erasure: it delivers what the hold keeps.
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, NoticeResolution);
        var job = await AccessExportAsync(database, request, sha);
        job.Status.ShouldBe(nameof(ExportJobStatus.Completed));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"))!.AsObject();
        ((int?)Store(Category(package, "Requests")["stores"]!.AsArray(), NoticeStore)["items"]).ShouldBe(2);

        (await NoticeSnapshotAsync(database)).ShouldBe(before, "nothing of notif changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    /// <summary>
    /// One call of the handler of <c>notif.MissingPunchEscalationNotice</c> as the pipeline makes it: in the tenant of A, in the transaction of the unit of
    /// work of its scope, with the real filter of the legal holds of <c>Requests</c>; what it answered and how many times it asked.
    /// </summary>
    private static async Task<(PersonalDataResult Result, int Asked)> NoticeHandlerAsync(
        TestDatabase database, Func<IPersonalDataHandler, ILegalHoldFilter, Task<PersonalDataResult>> call)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>()
            .Single(static handler => handler.Category == DataCategory.Requests && handler.Store.Name == "notif.MissingPunchEscalationNotice");
        var filter = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, DataCategory.Requests, NullLogger.Instance);
        var result = await scope.ServiceProvider.GetRequiredService<Jornada.Application.IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
            async _ => await call(handler, filter),
            Token);
        return (result.Value, filter.Asked);
    }

    // Whether the real filter of Requests holds the worker in tenant A.
    private static async Task<bool> NoticeHeldAsync(TestDatabase database, Guid worker)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var filter = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, DataCategory.Requests, NullLogger.Instance);
        return (await filter.IsHeldAsync(PersonalDataSubject.Of(EmployeeId.From(worker)), dataDays: null, Token)).IsHeld;
    }

    // Every row of the notices, the notifications and their deliveries in each tenant, under its row-level security, with every column (the version of a
    // row included, which any change moves).
    private static async Task<List<string>> NoticeSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var (table, order) in new[]
            {
                ("notif.MissingPunchEscalationNotice", "OccurrenceId, Channel"), ("notif.Notification", "Id"), ("notif.NotificationDelivery", "NotificationId, Channel"),
            })
            {
                var read = await RowsAsync(database, $"SELECT * FROM {table} ORDER BY {order};", tenant);
                read.Count.ShouldBeGreaterThan(0, $"{tenant} {table}: every table holds rows to keep");
                rows.AddRange(read.Select(row => $"{tenant.Value}|{table}|{row}"));
            }
        }

        return rows;
    }

    /// <summary>
    /// Over the world of <see cref="SeedOrganizationAsync"/>, in tenant A: Ana's two notices on the web, one delivered to her manager on its second attempt
    /// (last changed by HR) and one of HR closed because her missing punch was resolved before (created by HR); a notice of Bruno still pending; and the
    /// notification the manager received about Ana (N-14 escalated) with its push. In tenant B, a notice for Ana's id and a notification of her user, which
    /// row-level security keeps out.
    /// </summary>
    private static async Task SeedNoticesAsync(TestDatabase database, OrganizationWorld org, NoticeWorld notices)
    {
        await ExecuteAsync(database, $"""
            {NoticeInsert}
            VALUES (@tenant, '{notices.AnaDelivered}', 'Web', '{notices.AnaDeliveredRow}', '{org.Ana}', '2026-09-17', 'ClockOut', 'Manager', 'Delivered', 2,
                    '2026-09-19T06:05:00.123', '2026-09-19T06:05:00.123', NULL, '2026-09-19T06:00:00.250', NULL, '2026-09-19T06:05:00.123', '{org.Hr}'),
                   (@tenant, '{notices.AnaClosed}', 'Web', '{Guid.CreateVersion7()}', '{org.Ana}', '2026-09-15', 'ClockIn', 'Hr', 'Closed', 1,
                    '2026-09-17T06:00:00', NULL, 'Resolved', '2026-09-17T05:00:00', '{org.Hr}', '2026-09-17T06:00:00', NULL),
                   (@tenant, '{notices.BrunoOccurrence}', 'Web', '{notices.BrunoRow}', '{org.Bruno}', '2026-09-12', 'BreakStart', 'Manager', 'Pending', 0,
                    NULL, NULL, NULL, '2026-09-14T06:00:00', NULL, NULL, NULL);
            """);
        await NotificationCenterTests.InsertAsync(
            database, TestDatabase.TenantA.Value, notices.ManagerUser, notices.ManagerNotification, Created, NotificationCatalog.MissingPunchEscalated,
            """{"tipo_registro":"ClockOut","fecha_jornada":"2026-09-17"}""");
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            "INSERT INTO notif.NotificationDelivery (TenantId, NotificationId, Channel, Status, Attempts, LastErrorCode) "
            + $"VALUES (@tenant, '{notices.ManagerNotification}', 'Push', 'Skipped', 0, 'ChannelDisabled');");
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            $"""
            {NoticeInsert}
            VALUES (@tenant, '{notices.InB}', 'Web', '{notices.InBRow}', '{org.Ana}', '2026-09-13', 'BreakEnd', 'Manager', 'Pending', 0, NULL, NULL, NULL,
                    '2026-09-14T06:00:00', NULL, NULL, NULL);
            """);
        await NotificationAsync(database, TestDatabase.TenantB, org.AnaUser, NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2026-09-13"}""", "Push");
    }

    private const string NoticeInsert = """
        INSERT INTO notif.MissingPunchEscalationNotice (TenantId, OccurrenceId, Channel, MissingPunchId, EmployeeId, WorkdayDate, MissingType, RecipientCategory,
            Status, Attempts, LastAttemptAtUtc, DeliveredAtUtc, ClosedReason, CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
        """;

    /// <summary>The rows of <see cref="SeedNoticesAsync"/>.</summary>
    private sealed class NoticeWorld
    {
        public Guid AnaDelivered { get; } = Guid.CreateVersion7();

        public Guid AnaDeliveredRow { get; } = Guid.CreateVersion7();

        public Guid AnaClosed { get; } = Guid.CreateVersion7();

        public Guid BrunoOccurrence { get; } = Guid.CreateVersion7();

        public Guid BrunoRow { get; } = Guid.CreateVersion7();

        public Guid InB { get; } = Guid.CreateVersion7();

        public Guid InBRow { get; } = Guid.CreateVersion7();

        public Guid ManagerUser { get; } = Guid.CreateVersion7();

        public Guid ManagerNotification { get; } = Guid.CreateVersion7();
    }
}
