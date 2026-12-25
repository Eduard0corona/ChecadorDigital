using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of the audit log, its network, the legal holds and the purge log of a worker (BLK-F1-033 part 33i-1e-2a; D56; 08 §4.10: of the logs "la
/// parte que identifica al titular"), in the package <c>jornada-arco-access/v1</c>: the entries where she acted, with her network, and those about her
/// without who acted when it was someone else; never the network of someone else, what she did to a colleague, an entry of a colleague, the case, the
/// reason or the author of a hold, a hold or a purge of someone else, or anything of tenant B; nothing personal in a log. Under a legal hold the access
/// still delivers, and no operation changes a row of the five tables, nor asks a hold.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private const string AuditResolution =
        """{"admissibility":"Admissible","category":"Audit","grounds":[],"measure":"Deliver"},{"admissibility":"Admissible","category":"Network","grounds":[],"measure":"Deliver"}""";

    private const string AnaChanges = """[{"field":"Email","changed":true,"digest":"a1a1"}]""";

    private const string HrChanges = """[{"field":"hireDate","before":"2027-01-01","after":"2027-01-02"}]""";

    private const string BrunoScope = """{"team":"team-bruno"}""";

    // The digests of a colleague's changes are markers with letters that are not hexadecimal, so that no GUID or SHA-256 of the package can contain them
    // by chance (a four-digit hexadecimal marker appears in about 1.4% of the packages; CI of #518).
    private const string OnBrunoChanges = """[{"field":"note","changed":true,"digest":"huella-sobre-colega"}]""";

    private const string BrunoChanges = """[{"field":"Email","changed":true,"digest":"huella-de-colega"}]""";

    private const string EmptySummary = "{}";

    private const string PolicyChanges = """[{"field":"radiusM","before":100,"after":150}]""";

    private static readonly (string Category, string Store)[] AuditStores =
    [
        ("Audit", "Sql:compl.AuditEntry"), ("Audit", "Sql:compl.LegalHold"), ("Audit", "Sql:compl.PurgeLogEntry"), ("Network", "Sql:compl.AuditEntryNetwork"),
    ];

    // The network of the punches and the rejected submissions (part 33g-1e).
    private static readonly string[] TimeNetworkStores = ["Sql:time.PunchNetwork", "Sql:time.RejectedSubmission"];

    [Fact]
    public async Task PRV_018_the_access_delivers_the_part_of_the_logs_that_identifies_the_worker_and_nothing_of_who_else_acted_a_colleague_or_tenant_B()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var a = await SeedAuditAsync(database);
        var (request, sha) = await AnsweredRequestAsync(database, a.Ana, 3, AuditResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 11));
        var text = Encoding.UTF8.GetString(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"));
        var package = JsonNode.Parse(text)!.AsObject();
        ((bool?)package["complete"], (int?)package["items"]).ShouldBe((true, 11), "the network of the punches and the rejected submissions has its handler (part 33g-1e)");
        Categories(package).ShouldBe(["Audit", "Network"]);
        TimeNetworkStores.Select(name => $"{name}|{(string?)Store(Category(package, "Network")["stores"]!.AsArray(), name)["status"]}|{(int?)Store(Category(package, "Network")["stores"]!.AsArray(), name)["items"]}")
            .ShouldBe(["Sql:time.PunchNetwork|Delivered|0", "Sql:time.RejectedSubmission|Delivered|0"], "she has no web punch nor rejected submission here");
        AuditStores.Select(pair => $"{pair.Store}|{(string?)Store(Category(package, pair.Category)["stores"]!.AsArray(), pair.Store)["status"]}|"
            + $"{(int?)Store(Category(package, pair.Category)["stores"]!.AsArray(), pair.Store)["items"]}").ShouldBe(
            ["Sql:compl.AuditEntry|Delivered|5", "Sql:compl.LegalHold|Delivered|2", "Sql:compl.PurgeLogEntry|Delivered|2", "Sql:compl.AuditEntryNetwork|Delivered|2"]);

        // The entries: hers on herself, HR's on her, hers on Bruno and on her correction, and the system's on her (the package writes them by id).
        var entries = Store(Category(package, "Audit")["stores"]!.AsArray(), "Sql:compl.AuditEntry");
        ((string?)entries["itemsSha256"]).ShouldBe(Digest(a.Id(1001), a.Id(1002), a.Id(1003), a.Id(1007), a.Id(1008)));
        entries["records"]!.AsArray().Select(static record => (long?)record!["fields"]!["seq"]).ShouldBe([1001L, 1002L, 1003L, 1007L, 1008L], ignoreOrder: true);
        var own = Fields(entries, a.Id(1001));
        ((bool?)own["titularActed"], (bool?)own["aboutTitular"], (string?)own["actorUserId"], (string?)own["actorRole"], (string?)own["ipCommitment"])
            .ShouldBe((true, true, a.AnaUser.ToString(), "Employee", Convert.ToHexStringLower(a.AnaCommitment)));
        ((string?)own["changes"], (string?)own["reason"], (bool?)own["actorWithheld"], (bool?)own["contentWithheld"]).ShouldBe((AnaChanges, "CorrectionOfData", false, false));
        var byHr = Fields(entries, a.Id(1002));
        ((string?)byHr["actorKind"], (string?)byHr["actorUserId"], (string?)byHr["actorRole"], (string?)byHr["ipCommitment"], (bool?)byHr["actorWithheld"])
            .ShouldBe(("User", null, null, null, true), "who acted on her is the person of HR's");
        ((string?)byHr["changes"], (bool?)byHr["aboutTitular"], (bool?)byHr["contentWithheld"]).ShouldBe((HrChanges, true, false));
        var onBruno = Fields(entries, a.Id(1003));
        ((string?)onBruno["actorUserId"], (string?)onBruno["actorRole"], (string?)onBruno["entityType"], (string?)onBruno["changes"], (string?)onBruno["scope"])
            .ShouldBe((a.AnaUser.ToString(), "Manager", "Employee", null, null), "what she did to Bruno is his");
        ((bool?)onBruno["aboutTitular"], (bool?)onBruno["contentWithheld"]).ShouldBe((false, true));
        ((string?)Fields(entries, a.Id(1007))["actorKind"], (bool?)Fields(entries, a.Id(1007))["actorWithheld"]).ShouldBe(("System", false));
        ((string?)Fields(entries, a.Id(1008))["entityType"], (bool?)Fields(entries, a.Id(1008))["contentWithheld"]).ShouldBe(("PunchCorrection", true));

        // The network of her own actions only, never that of HR's action on her.
        var network = Store(Category(package, "Network")["stores"]!.AsArray(), "Sql:compl.AuditEntryNetwork");
        ((string?)network["itemsSha256"]).ShouldBe(Digest(a.Id(1001), a.Id(1003)));
        ((string?)Fields(network, a.Id(1001))["ipAddress"], (string?)Fields(network, a.Id(1001))["userAgent"]).ShouldBe(("203.0.113.7", "Navegador de Ana"));
        ((string?)Fields(network, a.Id(1003))["ipAddress"]).ShouldBe("203.0.113.8");

        // Her two holds, with what they freeze and never their case, reasons or authors.
        var holds = Store(Category(package, "Audit")["stores"]!.AsArray(), "Sql:compl.LegalHold");
        ((string?)holds["itemsSha256"]).ShouldBe(Digest($"{a.Released:D}", $"{a.Active:D}"));
        var active = Record(holds, a.Active);
        ((string?)active["categories"], (string?)active["status"], (string?)active["periodFrom"], (bool?)active["caseReferenceWithheld"], (bool?)active["placedByWithheld"])
            .ShouldBe(("""["Audit","Network"]""", "Active", "2027-01-01", true, true));
        var released = Record(holds, a.Released);
        ((string?)released["status"], (string?)released["releasedAt"], (bool?)released["releasedByWithheld"], (bool?)released["releaseReasonWithheld"])
            .ShouldBe(("Released", "2027-03-01T16:00:00.000Z", true, true));

        // The purge log: what the run kept of her and what her earlier request deleted, never an entry of several people or of Bruno.
        var purges = Store(Category(package, "Audit")["stores"]!.AsArray(), "Sql:compl.PurgeLogEntry");
        ((string?)purges["itemsSha256"]).ShouldBe(Digest(a.Purge("HeldSkipped", a.Ana, 1), a.Purge("Deleted", null, 12)));
        var byRequest = Fields(purges, a.Purge("Deleted", null, 12));
        ((string?)byRequest["arcoRequestId"], (string?)byRequest["retentionRunId"], (long?)byRequest["itemCount"]).ShouldBe((a.Earlier.Request.ToString(), null, 12L));

        foreach (var other in new[] { a.Hr, a.Bruno.Employee, a.BrunoUser, a.Bruno.Request, a.Carla, a.Correction, a.OnBruno, a.OnSite, a.InB, a.RunInB })
        {
            text.ShouldNotContain(other.ToString(), Case.Insensitive);
        }

        foreach (var withheld in new[]
        {
            "Bruno", "JL-777", "JL-100", "Demanda", "Inspecci", "Laudo", "198.51.100.9", "Navegador de RH", "Navegador de Bruno", "Navegador en B", "192.0.2.1",
            "huella-sobre-colega", "huella-de-colega", "team-bruno", "radiusM", "HrAdmin", "Caso en B", "Motivo en B", Convert.ToHexStringLower(a.HrCommitment), Convert.ToHexStringLower(a.AnaSalt), Convert.ToHexStringLower(a.HrSalt),
        })
        {
            text.ShouldNotContain(withheld, Case.Insensitive);
        }

        (await RowsAsync(database, $"SELECT DataCategory, ItemCount FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{request}' ORDER BY DataCategory;"))
            .ShouldBe(["Audit|9", "Network|2"]);

        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { a.Ana.ToString(), a.AnaUser.ToString(), "203.0.113.7", "Navegador de Ana", "A-0003", Convert.ToHexStringLower(a.AnaCommitment) })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_user_reaches_only_the_entries_where_they_acted_and_a_worker_without_an_account_those_about_them_without_network()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var a = await SeedAuditAsync(database);

        var byUser = PersonalDataSubject.Of(UserId.From(a.AnaUser));
        (await DeliveredAsync(database, "Audit", "compl.AuditEntry", byUser)).ShouldBe([a.Id(1001), a.Id(1003), a.Id(1008)], "her actions, not what was done to her");
        (await DeliveredAsync(database, "Network", "compl.AuditEntryNetwork", byUser)).ShouldBe([a.Id(1001), a.Id(1003)]);
        (await DeliveredAsync(database, "Audit", "compl.LegalHold", byUser)).ShouldBeEmpty("a hold freezes a worker");
        (await DeliveredAsync(database, "Audit", "compl.PurgeLogEntry", byUser)).ShouldBeEmpty("the purge log names a worker");

        // A worker: her holds in the order they were placed, and her purges in the order they were written.
        var ana = PersonalDataSubject.Of(EmployeeId.From(a.Ana));
        (await DeliveredAsync(database, "Audit", "compl.LegalHold", ana)).ShouldBe([a.Released.ToString(), a.Active.ToString()]);
        (await DeliveredAsync(database, "Audit", "compl.PurgeLogEntry", ana)).ShouldBe([a.Purge("HeldSkipped", a.Ana, 1), a.Purge("Deleted", null, 12)]);
        (await DeliveredAsync(database, "Audit", "compl.AuditEntry", ana)).ShouldBe([a.Id(1001), a.Id(1002), a.Id(1003), a.Id(1007), a.Id(1008)], "by seq");

        // Carla never had an account: HR's action on her is hers, without HR's network; no entry has her as its actor.
        var carla = PersonalDataSubject.Of(EmployeeId.From(a.Carla));
        (await DeliveredAsync(database, "Audit", "compl.AuditEntry", carla)).ShouldBe([a.Id(1009)]);
        (await DeliveredAsync(database, "Network", "compl.AuditEntryNetwork", carla)).ShouldBeEmpty();
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_of_the_logs_still_delivers_and_no_operation_changes_a_row_nor_asks_a_hold()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var a = await SeedAuditAsync(database);
        var (request, sha) = await AnsweredRequestAsync(database, a.Ana, 3, AuditResolution);
        var before = await AuditSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of its category and Ana's hold on Audit and Network in force: the logs are kept for
        // their retention of security, the hold for the life of the tenant, the network erases only through the signed procedure of the retention role, the block of a resolution records only
        // the resolution and the block by term is of BLK-F2-001. Nothing is erased, so the filter is never asked, for Ana (held) or Bruno.
        foreach (var (category, name) in AuditStores)
        {
            var store = name["Sql:".Length..];
            foreach (var worker in new[] { a.Ana, a.Bruno.Employee })
            {
                var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
                var selection = new RetentionSelection.OfSubjects(subject);
                Task<(PersonalDataResult Result, int Asked)> Suppress() =>
                    ComplianceHandlerAsync(database, category, store, (handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token));
                if (store == "compl.AuditEntryNetwork")
                {
                    // It erases only through its signed procedure (part 33g-1f-1), inside the operation that holds the lock of the legal holds of the
                    // tenant: called here without it, the procedure refuses before anything is listed or asked.
                    (await Should.ThrowAsync<SqlException>(Suppress)).Number.ShouldBe(52002, store);
                }
                else
                {
                    var suppressed = await Suppress();
                    var ground = store == "compl.LegalHold" ? PersonalDataGround.LegalObligation : PersonalDataGround.SecurityAndIntegrity;
                    (suppressed.Result.NotApplicableGround, suppressed.Asked).ShouldBe((ground, 0), store);
                }

                var blocked = await ComplianceHandlerAsync(database, category, store, (handler, holds) => handler.BlockAsync(Personal(subject, holds), Token));
                (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0), store);
                foreach (var measure in new[] { RetentionMeasure.Dissociate, RetentionMeasure.Delete })
                {
                    Task<(PersonalDataResult Result, int Asked)> Expire() =>
                        ComplianceHandlerAsync(database, category, store, (handler, holds) => handler.ExpireAsync(Term(measure, selection, holds), Token));
                    if (store == "compl.LegalHold")
                    {
                        (await Expire()).Result.NotApplicableGround.ShouldBe(PersonalDataGround.LegalObligation, $"{store} {measure}");
                    }
                    else if (store == "compl.AuditEntryNetwork")
                    {
                        // R-IP deletes the row whole and selects it by age, never by people (part 33g-1f-1).
                        (await Should.ThrowAsync<InvalidOperationException>(Expire)).Message
                            .ShouldContain(measure == RetentionMeasure.Delete ? "never by people" : "does not apply to it", Case.Sensitive, $"{store} {measure}");
                    }
                    else if (measure == RetentionMeasure.Delete)
                    {
                        (await Should.ThrowAsync<InvalidOperationException>(Expire)).Message.ShouldContain("33g-1", Case.Sensitive, $"{store} {measure}");
                    }
                    else
                    {
                        var kept = await Expire();
                        (kept.Result.Applies, kept.Result.Outcomes.Count, kept.Asked).ShouldBe((true, 0, 0), $"{store} {measure}");
                    }
                }

                (await Should.ThrowAsync<InvalidOperationException>(() => ComplianceHandlerAsync(
                    database, category, store, (handler, holds) => handler.ExpireAsync(Term(RetentionMeasure.Block, selection, holds), Token))))
                    .Message.ShouldContain("BLK-F2-001", Case.Sensitive, store);
            }
        }

        (await AuditSnapshotAsync(database)).ShouldBe(before, "nothing of the logs, the holds or the purge log changed, in A or in B");

        // The access is no erasure: it delivers what the hold keeps.
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 11));
    }

    // The ids of the records the handler of the store delivers for the subject, in the order it writes them.
    private static async Task<List<string>> DeliveredAsync(TestDatabase database, string category, string store, PersonalDataSubject subject)
    {
        var delivery = new AuditDelivery();
        var (result, asked) = await ComplianceHandlerAsync(database, category, store, (handler, holds) => handler.DeliverAsync(Personal(subject, holds), delivery, Token));
        (result.Applies, asked).ShouldBe((true, 0), store);
        result.Outcomes.Sum(static outcome => outcome.ItemCount).ShouldBe(delivery.Records.Count, store);
        return [.. delivery.Records.Select(static record => record.Id)];
    }

    // Every row of the five tables and of the runs in each tenant, under its row-level security, with every column (the version of a hold included, which
    // any change moves).
    private static async Task<List<string>> AuditSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var (table, order) in new[]
            {
                ("compl.AuditEntry", "Id"), ("compl.AuditEntryNetwork", "AuditEntryId"), ("compl.LegalHold", "Id"), ("compl.LegalHoldCategory", "LegalHoldId, DataCategory"),
                ("compl.RetentionRun", "Id"), ("compl.PurgeLogEntry", "Id"),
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
    /// In tenant A, with the accounts of Ana and Bruno: an ARCO request about Ana (<c>Earlier</c>) and one about Bruno; the entries of the log 1001 to 1009
    /// (with plain SQL, after any <c>seq</c> the flow appends): Ana on herself (with her network), HR on her (with HR's network), Ana on Bruno (with her
    /// network), Bruno on himself (with his), HR on Bruno, HR on a policy, the system on Ana, Ana on her correction, HR on Carla (with HR's network); a hold
    /// on Ana in force on Audit and Network and a released one, one on Bruno and one on a work site; a run that kept an item of Ana, deleted three of
    /// several people and kept one of Bruno, and what the requests of Ana and Bruno deleted. In tenant B, an entry of Ana's user on Ana with its network, a
    /// hold on her and a purge that names her, which row-level security keeps out.
    /// </summary>
    private static async Task<AuditWorld> SeedAuditAsync(TestDatabase database)
    {
        var a = new AuditWorld(
            await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantA),
            await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantA));
        await ExecuteAsync(database, $"""
            {Entry(1001, "User", a.AnaUser, "'Employee'", "EmployeeContactChanged", "Employee", a.Ana, null, AnaChanges, "CorrectionOfData", a.AnaCommitment)}
            {NetworkOf(1001, "0xCB007107", a.AnaSalt, "Navegador de Ana")}
            {Entry(1002, "User", a.Hr, "'HrAdmin'", "EmployeeUpdated", "Employee", a.Ana, null, HrChanges, "CorrectionOfData", a.HrCommitment)}
            {NetworkOf(1002, "0xC6336409", a.HrSalt, "Navegador de RH")}
            {Entry(1003, "User", a.AnaUser, "'Manager'", "EmployeeUpdated", "Employee", a.Bruno.Employee, BrunoScope, OnBrunoChanges, "ManagerReview", a.AnaCommitment)}
            {NetworkOf(1003, "0xCB007108", a.AnaSalt, "Navegador de Ana")}
            {Entry(1004, "User", a.BrunoUser, "'Employee'", "EmployeeContactChanged", "Employee", a.Bruno.Employee, null, BrunoChanges, null, a.HrCommitment)}
            {NetworkOf(1004, "0xC6336410", a.HrSalt, "Navegador de Bruno")}
            {Entry(1005, "User", a.Hr, "'HrAdmin'", "EmployeeUpdated", "Employee", a.Bruno.Employee, null, HrChanges, null, null)}
            {Entry(1006, "User", a.Hr, "'HrAdmin'", "PolicyChanged", "Policy", null, null, PolicyChanges, null, null)}
            {Entry(1007, "System", null, "NULL", "EmployeeDeactivated", "Employee", a.Ana, null, null, null, null)}
            {Entry(1008, "User", a.AnaUser, "'Employee'", "PunchCorrectionRequested", "PunchCorrection", a.Correction, null, null, null, null)}
            {Entry(1009, "User", a.Hr, "'HrAdmin'", "EmployeeCreated", "Employee", a.Carla, null, HrChanges, null, a.HrCommitment)}
            {NetworkOf(1009, "0xC6336409", a.HrSalt, "Navegador de RH")}
            INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson)
            VALUES ('{a.Run}', @tenant, '2027-07-15', '2027-07-15T09:00:00', '2027-07-15T09:00:42', 'Completed', N'{EmptySummary}');
            INSERT INTO compl.PurgeLogEntry (TenantId, RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc)
            VALUES (@tenant, '{a.Run}', NULL, 'Location', 'Sql', 'HeldSkipped', '{a.Ana}', 1, HASHBYTES('SHA2_256', N'uno de Ana'), '2027-07-15T09:00:40'),
                (@tenant, '{a.Run}', NULL, 'Location', 'Sql', 'Deleted', NULL, 3, HASHBYTES('SHA2_256', N'tres de varios'), '2027-07-15T09:00:41'),
                (@tenant, '{a.Run}', NULL, 'Location', 'Sql', 'HeldSkipped', '{a.Bruno.Employee}', 1, HASHBYTES('SHA2_256', N'uno de Bruno'), '2027-07-15T09:00:41'),
                (@tenant, NULL, '{a.Earlier.Request}', 'Location', 'Sql', 'Deleted', NULL, 12, HASHBYTES('SHA2_256', N'doce de Ana'), '2027-04-13T15:10:07'),
                (@tenant, NULL, '{a.Bruno.Request}', 'Location', 'Sql', 'Deleted', '{a.Bruno.Employee}', 4, HASHBYTES('SHA2_256', N'cuatro de Bruno'), '2027-04-13T15:10:07');
            """);
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            LegalHoldQueriesTests.HoldOf(
                a.Active, ("ScopeId", $"'{a.Ana}'"), ("PeriodFrom", "'2027-01-01'"), ("PeriodTo", "'2027-12-31'"), ("CaseReference", "N'JL-777/2027 contra Bruno'"),
                ("Reason", "N'Demanda de Bruno Díaz'"), ("PlacedByUserId", $"'{a.Hr}'"), ("PlacedAtUtc", "'2027-06-01T16:00:00'")),
            LegalHoldQueriesTests.CategoryOf(a.Active, "Audit"),
            LegalHoldQueriesTests.CategoryOf(a.Active, "Network"),
            LegalHoldQueriesTests.HoldOf(
                a.Released, ("ScopeId", $"'{a.Ana}'"), ("CaseReference", "N'JL-100/2027'"), ("Reason", "N'Inspección del trabajo'"), ("Status", "'Released'"),
                ("PlacedByUserId", $"'{a.Hr}'"), ("PlacedAtUtc", "'2027-01-15T16:00:00'"), ("ReleasedByUserId", $"'{a.Hr}'"), ("ReleasedAtUtc", "'2027-03-01T16:00:00'"),
                ("ReleaseReason", "N'Laudo firme de la inspección'")),
            LegalHoldQueriesTests.CategoryOf(a.Released, "TimeRecord"),
            LegalHoldQueriesTests.HoldOf(a.OnBruno, ("ScopeId", $"'{a.Bruno.Employee}'"), ("PlacedByUserId", $"'{a.Hr}'")),
            LegalHoldQueriesTests.CategoryOf(a.OnBruno, "Audit"),
            LegalHoldQueriesTests.HoldOf(a.OnSite, ("ScopeType", "'WorkSite'"), ("ScopeId", $"'{Guid.CreateVersion7()}'"), ("PlacedByUserId", $"'{a.Hr}'")),
            LegalHoldQueriesTests.CategoryOf(a.OnSite, "Audit"));
        await ExecuteInAsync(database, TestDatabase.TenantB, $"""
            {Entry(1001, "User", a.AnaUser, "'Employee'", "EmployeeContactChanged", "Employee", a.Ana, null, AnaChanges, null, a.AnaCommitment)}
            {NetworkOf(1001, "0xC0000201", a.AnaSalt, "Navegador en B")}
            INSERT INTO compl.LegalHold (Id, TenantId, ScopeType, ScopeId, CaseReference, Reason, Status, PlacedByUserId, PlacedAtUtc)
            VALUES ('{a.InB}', @tenant, 'Employee', '{a.Ana}', N'Caso en B', N'Motivo en B', 'Active', '{a.Hr}', '2027-06-01T16:00:00');
            INSERT INTO compl.LegalHoldCategory (TenantId, LegalHoldId, DataCategory) VALUES (@tenant, '{a.InB}', 'Audit');
            INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson)
            VALUES ('{a.RunInB}', @tenant, '2027-07-15', '2027-07-15T09:00:00', '2027-07-15T09:00:42', 'Completed', N'{EmptySummary}');
            INSERT INTO compl.PurgeLogEntry (TenantId, RetentionRunId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc)
            VALUES (@tenant, '{a.RunInB}', 'Location', 'Sql', 'HeldSkipped', '{a.Ana}', 1, HASHBYTES('SHA2_256', N'en B'), '2027-07-15T09:00:40');
            """);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, a.AnaUser, a.Ana, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, a.BrunoUser, a.Bruno.Employee, "Active");
        }

        foreach (var row in await RowsAsync(database, "SELECT Seq, Id FROM compl.AuditEntry WHERE Seq > 1000 ORDER BY Seq;"))
        {
            var (seq, id) = (long.Parse(row.Split('|')[0], CultureInfo.InvariantCulture), row.Split('|')[1]);
            a.Entries[seq] = id;
        }

        foreach (var row in await RowsAsync(database, "SELECT Action, ISNULL(LOWER(CAST(SubjectRef AS char(36))), ''), ItemCount, Id FROM compl.PurgeLogEntry ORDER BY Id;"))
        {
            var parts = row.Split('|');
            a.Purges.Add($"{parts[0]}|{parts[1]}|{parts[2]}", parts[3]);
        }

        return a;
    }

    // An entry of the audit log with random hashes (the chain is not under test), its id in @e{seq}.
    private static string Entry(
        long seq, string kind, Guid? actor, string role, string action, string entityType, Guid? entity, string? scope, string? changes, string? reason, byte[]? commitment) => $"""
        DECLARE @e{seq} bigint;
        INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorUserId, ActorKind, ActorRole, Action, EntityType, EntityId, ScopeJson, ChangesJson, Reason,
            IpCommitment, PrevHash, EntryHash)
        VALUES (@tenant, {seq}, DATEADD(second, {seq - 1000}, '2027-06-01T15:00:00'), {Quoted(actor)}, '{kind}', {role}, '{action}', '{entityType}',
            '{entity?.ToString() ?? "radius"}', {Text(scope)}, {Text(changes)}, {Text(reason)}, {Binary(commitment)},
            CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32));
        SET @e{seq} = SCOPE_IDENTITY();
        """;

    private static string NetworkOf(long seq, string address, byte[] salt, string userAgent) => $"""
        INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, UserAgent, RetainUntilUtc)
        VALUES (@tenant, @e{seq}, {address}, 0x{Convert.ToHexString(salt)}, N'{userAgent}', '2028-06-01T15:00:00');
        """;

    private static string Quoted(Guid? id) => id is { } value ? $"'{value}'" : "NULL";

    private static string Text(string? text) => text is null ? "NULL" : $"N'{text}'";

    private static string Binary(byte[]? bytes) => bytes is null ? "NULL" : "0x" + Convert.ToHexString(bytes);

    /// <summary>The people and the rows of <see cref="SeedAuditAsync"/>: Ana is the worker of the earlier request; Bruno, that of the other one.</summary>
    private sealed record AuditWorld(ArcoRows Earlier, ArcoRows Bruno)
    {
        public Guid Ana => Earlier.Employee;

        public Guid AnaUser { get; } = Guid.CreateVersion7();

        public Guid BrunoUser { get; } = Guid.CreateVersion7();

        public Guid Carla { get; } = Guid.CreateVersion7();

        public Guid Hr { get; } = Guid.CreateVersion7();

        public Guid Correction { get; } = Guid.CreateVersion7();

        public Guid Active { get; } = Guid.CreateVersion7();

        public Guid Released { get; } = Guid.CreateVersion7();

        public Guid OnBruno { get; } = Guid.CreateVersion7();

        public Guid OnSite { get; } = Guid.CreateVersion7();

        public Guid InB { get; } = Guid.CreateVersion7();

        public Guid Run { get; } = Guid.CreateVersion7();

        public Guid RunInB { get; } = Guid.CreateVersion7();

        public byte[] AnaCommitment { get; } = [.. Enumerable.Repeat((byte)0x1a, 32)];

        public byte[] HrCommitment { get; } = [.. Enumerable.Repeat((byte)0x2b, 32)];

        public byte[] AnaSalt { get; } = [.. Enumerable.Repeat((byte)0x3c, 32)];

        public byte[] HrSalt { get; } = [.. Enumerable.Repeat((byte)0x4d, 32)];

        public Dictionary<long, string> Entries { get; } = [];

        public Dictionary<string, string> Purges { get; } = new(StringComparer.Ordinal);

        // The id of the entry of tenant A at the seq given.
        public string Id(long seq) => Entries[seq];

        // The id of the entry of the purge log of tenant A with the action given, that names the worker given (or nobody), of so many items.
        public string Purge(string action, Guid? subject, int items) =>
            Purges[string.Create(CultureInfo.InvariantCulture, $"{action}|{subject?.ToString() ?? string.Empty}|{items}")];
    }

    /// <summary>What a handler writes to the package, in order.</summary>
    private sealed class AuditDelivery : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Records { get; } = [];

        public void Write(PersonalDataRecord record) => Records.Add(record);
    }
}
