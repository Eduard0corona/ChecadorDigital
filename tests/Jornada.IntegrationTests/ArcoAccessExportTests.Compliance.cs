using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of what Compliance holds of a worker (BLK-F1-033 part 33i-1e-1; D56; 08 §4.10): the acts before the agreement, the standing and the consents
/// of <c>TimeRecord</c>, the ARCO requests about her with their events, resolutions and runs of <c>Requests</c>, and the DPA her user accepted of
/// <c>Account</c>, in the package <c>jornada-arco-access/v1</c>, each with the records of its titular and nothing else: nothing of a colleague, of the person
/// of HR who registered or answered (their user, the commitment of their address, their free text) or of tenant B; nothing personal in a log. Under a legal
/// hold the access still delivers, and no operation changes a row of the eight tables, nor asks a hold.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private const string ComplianceResolution =
        """{"admissibility":"Admissible","category":"Account","grounds":[],"measure":"Deliver"},{"admissibility":"Admissible","category":"Requests","grounds":[],"measure":"Deliver"},{"admissibility":"Admissible","category":"TimeRecord","grounds":[],"measure":"Deliver"}""";

    private const string HrReference = "Firmado ante Bruno Díaz, archivo 7";

    private static readonly (string Category, string Store)[] ComplianceStores =
    [
        ("Account", "Sql:compl.DpaAcceptance"), ("Requests", "Sql:compl.ArcoCommandRun"), ("Requests", "Sql:compl.ArcoRequest"),
        ("Requests", "Sql:compl.ArcoRequestEvent"), ("Requests", "Sql:compl.ArcoResolution"), ("TimeRecord", "Sql:compl.AgreementAcceptance"),
        ("TimeRecord", "Sql:compl.ConsentEvent"), ("TimeRecord", "Sql:compl.EmployeeAgreementStatus"),
    ];

    [Fact]
    public async Task PRV_018_the_access_delivers_the_agreements_consents_DPA_and_ARCO_requests_of_the_worker_and_nothing_of_a_colleague_HR_or_tenant_B()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var c = await SeedComplianceAsync(database);
        var (request, sha) = await AnsweredRequestAsync(database, c.Ana, 3, ComplianceResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 17));
        var bytes = world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var package = JsonNode.Parse(bytes)!.AsObject();
        ((bool?)package["complete"], (int?)package["items"]).ShouldBe((false, 17), "the stores of later parts and blocks are still to be written");
        Categories(package).ShouldBe(["Account", "Requests", "TimeRecord"]);
        ComplianceStores.Select(pair => $"{pair.Store}|{(string?)Store(Category(package, pair.Category)["stores"]!.AsArray(), pair.Store)["status"]}|"
            + $"{(int?)Store(Category(package, pair.Category)["stores"]!.AsArray(), pair.Store)["items"]}").ShouldBe(
            [
                "Sql:compl.DpaAcceptance|Delivered|1", "Sql:compl.ArcoCommandRun|Delivered|2", "Sql:compl.ArcoRequest|Delivered|2",
                "Sql:compl.ArcoRequestEvent|Delivered|5", "Sql:compl.ArcoResolution|Delivered|2", "Sql:compl.AgreementAcceptance|Delivered|2",
                "Sql:compl.ConsentEvent|Delivered|2", "Sql:compl.EmployeeAgreementStatus|Delivered|1",
            ]);
        var requests = Category(package, "Requests")["stores"]!.AsArray();
        foreach (var none in new[] { "Sql:req.ApprovalStep", "Sql:req.RequestNote", "Sql:req.ApprovalDelegation", "Sql:req.ApprovalEscalation" })
        {
            ((string?)Store(requests, none)["status"], (int?)Store(requests, none)["items"])
                .ShouldBe(("Delivered", 0), "she asked for no approval and holds no delegation (parts 33i-1e-2b and 33i-1e-3)");
        }

        // TimeRecord: her own act on the web with the commitment of her address; the one HR registered on paper without theirs nor their reference.
        var timeRecord = Category(package, "TimeRecord")["stores"]!.AsArray();
        var acts = Store(timeRecord, "Sql:compl.AgreementAcceptance");
        ((string?)acts["itemsSha256"]).ShouldBe(Digest($"{c.Declined:D}", $"{c.Accepted:D}"));
        var declined = Record(acts, c.Declined);
        ((string?)declined["action"], (string?)declined["channel"], (string?)declined["ipCommitment"], (bool?)declined["ipCommitmentWithheld"])
            .ShouldBe(("Declined", "Web", Convert.ToHexStringLower(c.AnaCommitment), false));
        var paper = Record(acts, c.Accepted);
        ((string?)paper["channel"], (string?)paper["ipCommitment"], (bool?)paper["ipCommitmentWithheld"], (bool?)paper["externalReferenceWithheld"])
            .ShouldBe(("Paper", null, true, true));
        ((string?)Record(Store(timeRecord, "Sql:compl.EmployeeAgreementStatus"), c.Agreements.Employer)["acceptedVersionId"]).ShouldBe(c.Agreements.Version.ToString());
        ((string?)Store(timeRecord, "Sql:compl.ConsentEvent")["itemsSha256"]).ShouldBe(Digest($"{c.Shown:D}", $"{c.Granted:D}"));

        // Requests: her earlier request (received by HR, with its note and the reason of its extension withheld) and this one, with their lives.
        var arco = Store(requests, "Sql:compl.ArcoRequest");
        ((string?)arco["itemsSha256"]).ShouldBe(Digest($"{c.Earlier.Request:D}", $"{request:D}"));
        var earlier = Record(arco, c.Earlier.Request);
        ((string?)earlier["folio"], (string?)earlier["intake"], (string?)earlier["requestNote"], (bool?)earlier["requestNoteWithheld"], (bool?)earlier["extensionReasonWithheld"])
            .ShouldBe(("A-0001", "HumanResources", null, true, true));
        ((string?)Record(arco, request)["responseExportJobId"]).ShouldBe(job.Id.ToString(), "the export that delivers this very access");
        var resolution = Record(Store(requests, "Sql:compl.ArcoResolution"), c.Earlier.Request);
        ((string?)resolution["decisions"], (bool?)resolution["decidedByWithheld"]).ShouldBe(
            ("""[{"admissibility":"Admissible","category":"Location","grounds":[],"measure":"Suppress"}]""", true));
        (await RowsAsync(database, $"SELECT ResolutionSha256 FROM compl.ArcoResolution WHERE ArcoRequestId = '{c.Earlier.Request}';"))
            .ShouldBe([(string)resolution["resolutionSha256"]!]);
        ((string?)Record(Store(requests, "Sql:compl.ArcoCommandRun"), c.Earlier.Run)["measure"]).ShouldBe("Suppress", "the runs of her request, not this delivery");

        // Account: the DPA her user accepted, never that of the person who signed for the tenant before.
        var dpa = Store(Category(package, "Account")["stores"]!.AsArray(), "Sql:compl.DpaAcceptance");
        ((string?)Record(dpa, c.Dpa)["signatoryName"], (string?)Record(dpa, c.Dpa)["dpaVersion"]).ShouldBe(("Ana Pérez Lara", "2027-01"));

        foreach (var other in new[]
        {
            c.Earlier.User, c.Bruno.Employee, c.Bruno.Request, c.Agreements.Employee, c.Agreements.User, c.InB.Employee, c.ArcoInB.Request, c.RequestInB, c.Hr,
        })
        {
            text.ShouldNotContain(other.ToString(), Case.Insensitive);
        }

        foreach (var withheld in new[]
        {
            "Bruno", "Pido que se cancelen", "Revisión de los expedientes", "Persona firmante", "Firma en B", "Nota en B", Convert.ToHexStringLower(c.HrCommitment),
        })
        {
            text.ShouldNotContain(withheld, Case.Insensitive);
        }

        (await RowsAsync(database, $"SELECT DataCategory, ItemCount FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{request}' ORDER BY DataCategory;"))
            .ShouldBe(["Account|1", "Requests|11", "TimeRecord|5"]);

        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { c.Ana.ToString(), c.AnaUser.ToString(), "Ana Pérez", "A-0001", "A-0003", HrReference })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_anything_in_compl_gets_each_of_its_stores_delivered_empty()
    {
        // Carla has an account but no act, consent, DPA or earlier request: each store says so, with the digest of no item; only her request is hers.
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        await SeedComplianceAsync(database);
        var (carla, carlaUser) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, carlaUser, carla, "Active");
        }

        var (request, sha) = await AnsweredRequestAsync(database, carla, 3, ComplianceResolution);
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 2), "her request and its resolution");
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"))!.AsObject();
        foreach (var (category, name) in ComplianceStores.Where(static pair => pair.Store is not "Sql:compl.ArcoRequest" and not "Sql:compl.ArcoResolution"))
        {
            Store(Category(package, category)["stores"]!.AsArray(), name).ToJsonString()
                .ShouldBe($$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{name}}"}""", name);
        }
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_still_delivers_and_no_operation_changes_a_row_of_compl_nor_asks_a_hold()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var c = await SeedComplianceAsync(database);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{c.Ana}'")),
            LegalHoldQueriesTests.CategoryOf(hold, "TimeRecord"),
            LegalHoldQueriesTests.CategoryOf(hold, "Requests"),
            LegalHoldQueriesTests.CategoryOf(hold, "Account"));
        var (request, sha) = await AnsweredRequestAsync(database, c.Ana, 3, ComplianceResolution);
        var before = await ComplianceSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of its category: the suppression does not apply, the block of a resolution records only
        // the resolution, the dissociation keeps the pseudonymous rows (the note and the reason of a request wait for the privileged path, and the DPA goes
        // with the tenant), the block by term is of BLK-F2-001 and nothing is deleted. Nothing is erased, so the filter is never asked, for Ana (held) or Bruno.
        foreach (var (category, name) in ComplianceStores)
        {
            var store = name["Sql:".Length..];
            foreach (var worker in new[] { c.Ana, c.Bruno.Employee })
            {
                var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
                var selection = new RetentionSelection.OfSubjects(subject);
                var suppressed = await ComplianceHandlerAsync(database, category, store, (handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token));
                (suppressed.Result.NotApplicableGround, suppressed.Asked).ShouldBe((PersonalDataGround.LegalObligation, 0), store);
                var blocked = await ComplianceHandlerAsync(database, category, store, (handler, holds) => handler.BlockAsync(Personal(subject, holds), Token));
                (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0), store);
                foreach (var measure in new[] { RetentionMeasure.Dissociate, RetentionMeasure.Delete })
                {
                    Task<(PersonalDataResult Result, int Asked)> Expire() =>
                        ComplianceHandlerAsync(database, category, store, (handler, holds) => handler.ExpireAsync(Term(measure, selection, holds), Token));
                    if (store == "compl.DpaAcceptance")
                    {
                        (await Expire()).Result.NotApplicableGround.ShouldBe(PersonalDataGround.LegalObligation, $"{store} {measure}");
                    }
                    else if (measure == RetentionMeasure.Delete || store == "compl.ArcoRequest")
                    {
                        (await Should.ThrowAsync<InvalidOperationException>(Expire)).Message
                            .ShouldContain(measure == RetentionMeasure.Delete ? "never deletes" : "33g-1", Case.Sensitive, $"{store} {measure}");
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

        (await ComplianceSnapshotAsync(database)).ShouldBe(before, "nothing of compl changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);

        // The access is no erasure: it delivers what the hold keeps.
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 17));
    }

    /// <summary>
    /// One call of the handler of <paramref name="store"/> as the pipeline makes it: in the tenant of A, in the transaction of the unit of work of its scope,
    /// with the real filter of the legal holds of its category; what it answered and how many times it asked.
    /// </summary>
    private static async Task<(PersonalDataResult Result, int Asked)> ComplianceHandlerAsync(
        TestDatabase database, string category, string store, Func<IPersonalDataHandler, ILegalHoldFilter, Task<PersonalDataResult>> call)
    {
        var of = Enum.Parse<DataCategory>(category);
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Single(handler => handler.Category == of && handler.Store.Name == store);
        var filter = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, of, NullLogger.Instance);
        var result = await scope.ServiceProvider.GetRequiredService<Jornada.Application.IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
            async _ => await call(handler, filter),
            Token);
        return (result.Value, filter.Asked);
    }

    // Every row of the eight tables in each tenant, under its row-level security, with every column (the version of a request included, which any change
    // moves).
    private static async Task<List<string>> ComplianceSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var (table, order) in new[]
            {
                ("compl.AgreementAcceptance", "Id"), ("compl.EmployeeAgreementStatus", "EmployeeId, EmployerId"), ("compl.ConsentEvent", "Id"),
                ("compl.DpaAcceptance", "Id"), ("compl.ArcoRequest", "FolioNumber"), ("compl.ArcoRequestEvent", "Id"), ("compl.ArcoResolution", "ArcoRequestId"),
                ("compl.ArcoCommandRun", "Id"),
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
    /// In tenant A: an agreement and a notice of an employer with the acts, the standing, the notice shown and the DPA of a colleague (<c>Agreements</c>); an
    /// ARCO request about Ana received by HR, answered, with its five acts, its resolution and two runs (<c>Earlier</c>), and one about Bruno; Ana's acts
    /// (declined on the web, then accepted on paper registered by HR), her standing, the notice shown to her and her consent to the location, and the DPA
    /// her user accepted; and her account. In tenant B, the rows of another employer and a request, and a standing, a consent, a DPA and a request with
    /// Ana's ids, which row-level security keeps out.
    /// </summary>
    private static async Task<ComplianceWorld> SeedComplianceAsync(TestDatabase database)
    {
        var agreements = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        var earlier = await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        var c = new ComplianceWorld(
            agreements, earlier, await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantA),
            await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantB, "2027-02"),
            await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantB));
        await ExecuteAsync(database, $"""
            INSERT INTO compl.AgreementAcceptance (Id, TenantId, EmployeeId, AgreementVersionId, Action, Channel, ContentSha256, IpCommitment, ExternalReference,
                LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            SELECT '{c.Declined}', @tenant, '{c.Ana}', v.Id, 'Declined', 'Web', v.ContentSha256, 0x{Convert.ToHexString(c.AnaCommitment)}, NULL, 3,
                   '2027-02-01T15:00:00', '{c.AnaUser}', 'User' FROM compl.TimeRecordingAgreementVersion AS v WHERE v.Id = '{agreements.Version}'
            UNION ALL
            SELECT '{c.Accepted}', @tenant, '{c.Ana}', v.Id, 'Accepted', 'Paper', v.ContentSha256, 0x{Convert.ToHexString(c.HrCommitment)}, N'{HrReference}', 4,
                   '2027-02-03T15:00:00', '{c.Hr}', 'User' FROM compl.TimeRecordingAgreementVersion AS v WHERE v.Id = '{agreements.Version}';
            INSERT INTO compl.EmployeeAgreementStatus (TenantId, EmployeeId, EmployerId, Status, AcceptedVersionId, UpdatedAtUtc)
            VALUES (@tenant, '{c.Ana}', '{agreements.Employer}', 'Accepted', '{agreements.Version}', '2027-02-03T15:00:00');
            INSERT INTO compl.ConsentEvent (Id, TenantId, EmployeeId, Purpose, Action, PrivacyNoticeVersionId, ContentSha256, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES ('{c.Shown}', @tenant, '{c.Ana}', 'PrivacyNoticeShown', 'Shown', '{agreements.NoticeVersion}', HASHBYTES('SHA2_256', N'Convenio v1'), 5,
                    '2027-02-01T14:55:00', '{c.AnaUser}', 'User'),
                   ('{c.Granted}', @tenant, '{c.Ana}', 'Location', 'Granted', NULL, HASHBYTES('SHA2_256', N'Convenio v1'), 6, '2027-02-01T14:56:00', '{c.AnaUser}', 'User');
            INSERT INTO compl.DpaAcceptance (Id, TenantId, DpaVersion, ContentSha256, AcceptedByUserId, SignatoryName, SignatoryRole, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES ('{c.Dpa}', @tenant, '2027-01', HASHBYTES('SHA2_256', N'Contrato de encargo'), '{c.AnaUser}', N'Ana Pérez Lara', N'Dirección general',
                    '2027-01-10T16:00:00', '{c.AnaUser}', 'User');
            """);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, c.AnaUser, c.Ana, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, c.Agreements.User, c.Agreements.Employee, "Active");
        }

        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            "INSERT INTO compl.EmployeeAgreementStatus (TenantId, EmployeeId, EmployerId, Status, AcceptedVersionId, UpdatedAtUtc) "
            + $"VALUES (@tenant, '{c.Ana}', '{c.InB.Employer}', 'Accepted', '{c.InB.Version}', '2027-02-03T15:00:00');",
            "INSERT INTO compl.ConsentEvent (Id, TenantId, EmployeeId, Purpose, Action, ContentSha256, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind) "
            + $"VALUES (NEWID(), @tenant, '{c.Ana}', 'Location', 'Granted', HASHBYTES('SHA2_256', N'B'), 9, '2027-02-01T14:56:00', '{c.AnaUser}', 'User');",
            "INSERT INTO compl.DpaAcceptance (Id, TenantId, DpaVersion, ContentSha256, AcceptedByUserId, SignatoryName, SignatoryRole, RecordedAtUtc, ActorUserId, ActorKind) "
            + $"VALUES (NEWID(), @tenant, '2027-01', HASHBYTES('SHA2_256', N'B'), '{c.AnaUser}', N'Firma en B', N'Firma en B', '2027-01-10T16:00:00', '{c.AnaUser}', 'User');",
            "INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject, ReceivedAtUtc, "
            + "ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, RequestNoteText) "
            + $"VALUES ('{c.RequestInB}', @tenant, 2, 'A-0002', 'Access', 'Employer', 'HumanResources', 'Email', '{c.Ana}', 1, '2027-03-01T16:00:00', '2027-03-01', "
            + "'Received', '2027-03-22', '2027-03-29', N'Nota en B');");
        return c;
    }

    /// <summary>The people and the rows of <see cref="SeedComplianceAsync"/>: Ana is the worker of the earlier request; Bruno, that of the other one.</summary>
    private sealed record ComplianceWorld(AgreementRows Agreements, ArcoRows Earlier, ArcoRows Bruno, AgreementRows InB, ArcoRows ArcoInB)
    {
        public Guid Ana => Earlier.Employee;

        public Guid AnaUser { get; } = Guid.CreateVersion7();

        public Guid Hr { get; } = Guid.CreateVersion7();

        public Guid Declined { get; } = Guid.CreateVersion7();

        public Guid Accepted { get; } = Guid.CreateVersion7();

        public Guid Shown { get; } = Guid.CreateVersion7();

        public Guid Granted { get; } = Guid.CreateVersion7();

        public Guid Dpa { get; } = Guid.CreateVersion7();

        public Guid RequestInB { get; } = Guid.CreateVersion7();

        public byte[] AnaCommitment { get; } = [.. Enumerable.Repeat((byte)0x1a, 32)];

        public byte[] HrCommitment { get; } = [.. Enumerable.Repeat((byte)0x2b, 32)];
    }
}
