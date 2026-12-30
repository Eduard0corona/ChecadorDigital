using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of what Organization holds of a worker (BLK-F1-033 part 33i-1c-1; D56; 08 §4.10: the access to the record of the workday and to the account
/// "Procede"): the stores of <c>org</c> of <c>TimeRecord</c> and <c>Account</c> in the package <c>jornada-arco-access/v1</c>, each with the records of its
/// titular and nothing else: not the rows of their subordinates, the names of their teams or work sites, who granted their roles, the activation code of
/// their invitation, the reason someone wrote for a value of a policy, nor anything of tenant B; CURP and NSS in the clear; the stores of the other modules
/// still named as pending; nothing personal in a log.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private const string OrganizationResolution =
        """{"admissibility":"Admissible","category":"Account","grounds":[],"measure":"Deliver"},{"admissibility":"Admissible","category":"TimeRecord","grounds":[],"measure":"Deliver"}""";

    private const string Curp = "PELA900101MYNRNN09";
    private const string Nss = "12345678901";

    private static readonly string[] OrganizationTimeRecordStores =
    [
        "Sql:org.Employee", "Sql:org.EmployeeAssignment", "Sql:org.Employment", "Sql:org.ManagerAssignment", "Sql:org.ManagerClosure", "Sql:org.PolicyGroupMembership",
        "Sql:org.PolicyValue", "Sql:org.RoleAssignment", "Sql:org.Team", "Sql:org.TeamMembership", "Sql:org.WorkSite",
    ];

    private static readonly string[] OrganizationAccountStores = ["Sql:org.Employee", "Sql:org.Invitation"];

    [Fact]
    public async Task PRV_018_the_access_delivers_what_org_holds_of_the_worker_and_nothing_of_their_managers_subordinates_teams_or_tenant_B()
    {
        var org = new OrganizationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, OrganizationResolution);
        var operatorUser = UserId.From(Guid.CreateVersion7());

        var exportId = (await RequestAsync(database, request, sha, operatorUser)).Value.ExportId;
        await DispatchAsync(database);
        await GenerateAsync(database, exportId);
        await DispatchAsync(database);
        var job = await ExportAsync(database, exportId);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 16));
        var bytes = world.Blobs.Read((await FilesAsync(database, exportId)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var package = JsonNode.Parse(bytes)!.AsObject();
        ((bool?)package["complete"], (int?)package["items"]).ShouldBe((false, 16), "the stores of the other modules are still to be written");
        Categories(package).ShouldBe(["Account", "TimeRecord"]);

        // TimeRecord: every store of org delivered with the records of Ana, and those of sched, time, att, rep and compl (parts 33i-1c-2, 33i-1b-1, 33i-1d-1
        // and 33i-1e-1; the weekly summary of att, BLK-F1-028 part 28c, and the events and notes of its cases, part 28f-1b-1),
        // empty here; the stores of the other modules named, never "no data".
        var timeRecord = Category(package, "TimeRecord")["stores"]!.AsArray();
        foreach (var store in timeRecord)
        {
            var name = (string)store!["store"]!;
            if (name.StartsWith("Sql:org.", StringComparison.Ordinal) || name.StartsWith("Sql:sched.", StringComparison.Ordinal) || DerivedStores.Contains(name)
                || TimesheetStores.Contains(name) || AttendanceEventStores.Contains(name) || OperationStores.Contains(name) || PunchStores.Contains(name)
                || name.StartsWith("Sql:compl.", StringComparison.Ordinal))
            {
                ((string?)store["status"]).ShouldBe("Delivered", name);
            }
            else
            {
                ((string?)store["status"]).ShouldBeOneOf("HandlerPending", "StorePending");
            }
        }

        timeRecord.Select(static store => (string?)store!["store"]).Where(static name => name!.StartsWith("Sql:org.", StringComparison.Ordinal))
            .ShouldBe(OrganizationTimeRecordStores);
        Items(timeRecord).ShouldBe(
        [
            "Sql:org.Employee|1", "Sql:org.EmployeeAssignment|1", "Sql:org.Employment|1", "Sql:org.ManagerAssignment|2", "Sql:org.ManagerClosure|1",
            "Sql:org.PolicyGroupMembership|1", "Sql:org.PolicyValue|1", "Sql:org.RoleAssignment|2", "Sql:org.Team|1", "Sql:org.TeamMembership|2",
            "Sql:org.WorkSite|1",
        ]);

        // Her identification, with CURP and NSS in the clear and nothing of their ciphers or blind indexes.
        var identification = Record(Store(timeRecord, "Sql:org.Employee"), org.Ana);
        identification.Select(static field => field.Key).ShouldBe(
        [
            "age16Date", "blockedAt", "createdAt", "curp", "dataLifecycleState", "displayName", "dissociatedAt", "familyName", "givenNames", "majorityDate", "nss",
            "overtimeRestricted", "rfc", "secondFamilyName", "updatedAt",
        ]);
        ((string?)identification["givenNames"], (string?)identification["familyName"], (string?)identification["secondFamilyName"])
            .ShouldBe(("Ana María", "Pérez", "Luna"));
        ((string?)identification["curp"], (string?)identification["nss"], (string?)identification["rfc"]).ShouldBe((Curp, Nss, null));
        ((string?)identification["dataLifecycleState"], (string?)identification["createdAt"]).ShouldBe(("Active", "2026-01-02T15:00:00.000Z"));
        Values(Store(timeRecord, "Sql:org.Employment"), "employeeNumber").ShouldBe(["E-001"]);
        Values(Store(timeRecord, "Sql:org.EmployeeAssignment"), "workSiteId").ShouldBe([org.Merida.ToString()]);

        // Her boss changed: both of her managers, by id, with their validity; the assignment of the worker she manages is not hers.
        var managers = Store(timeRecord, "Sql:org.ManagerAssignment");
        Ids(managers).ShouldBe([.. new[] { org.OldBoss, org.NewBoss }.Select(static id => id.ToString()).Order(StringComparer.Ordinal)]);
        var newBoss = Record(managers, org.NewBoss);
        ((string?)newBoss["managerEmployeeId"], (string?)newBoss["validFrom"], (string?)newBoss["validTo"]).ShouldBe((org.Diana.ToString(), "2026-06-01", null));
        Record(managers, org.OldBoss).Select(static field => field.Key).ShouldBe(["createdAt", "managerEmployeeId", "updatedAt", "validFrom", "validTo"]);
        var closure = Store(timeRecord, "Sql:org.ManagerClosure");
        Ids(closure).ShouldBe([org.Diana.ToString()], "the chain above her, never below");
        ((int?)Record(closure, org.Diana)["depth"]).ShouldBe(1);

        // Her team changed too: both memberships; the team she leads and the work site she is responsible for, by id and status, never their names.
        Ids(Store(timeRecord, "Sql:org.TeamMembership")).ShouldBe([.. new[] { $"{org.North}/2026-06-01", $"{org.South}/2026-01-01" }.Order(StringComparer.Ordinal)]);
        Store(timeRecord, "Sql:org.Team")["records"]!.ToJsonString().ShouldBe($$"""[{"fields":{"role":"Leader","status":"Active"},"id":"{{org.North}}"}]""");
        Store(timeRecord, "Sql:org.WorkSite")["records"]!.ToJsonString().ShouldBe($$"""[{"fields":{"role":"Responsible","status":"Active"},"id":"{{org.Merida}}"}]""");

        // The roles of her user in tenant A, the revoked one with when; never who granted or revoked them.
        var roles = Store(timeRecord, "Sql:org.RoleAssignment");
        Ids(roles).ShouldBe([.. new[] { org.SelfRole, org.SiteRole }.Select(static id => id.ToString()).Order(StringComparer.Ordinal)]);
        var site = Record(roles, org.SiteRole);
        ((string?)site["role"], (string?)site["scopeType"], (string?)site["scopeId"], (string?)site["revokedAt"])
            .ShouldBe(("HrGeneralist", "WorkSite", org.Merida.ToString(), "2026-07-01T15:00:00.000Z"));
        site.Select(static field => field.Key).ShouldBe(["createdAt", "revokedAt", "role", "scopeId", "scopeType", "updatedAt", "validFrom", "validTo"]);

        // Her group of policies and the value set for her alone, without the reason someone wrote for it.
        Ids(Store(timeRecord, "Sql:org.PolicyGroupMembership")).ShouldBe([$"{org.NightShift}/2026-02-01"]);
        var value = Record(Store(timeRecord, "Sql:org.PolicyValue"), org.AnaValue);
        ((string?)value["policy"], (string?)value["key"], (string?)value["value"], (bool?)value["changeReasonWithheld"])
            .ShouldBe(("Overtime", "weeklyLimitMinutes", "540", true));

        // Account: her contact and her invitation, never its activation code.
        var account = Category(package, "Account")["stores"]!.AsArray();
        account.Where(static store => (string?)store!["status"] == "Delivered").Select(static store => (string?)store!["store"])
            .ShouldBe(["Sql:compl.DpaAcceptance", .. OrganizationAccountStores], "the DPA her user accepted, none here (part 33i-1e-1)");
        ((string?)Store(account, "Sql:org.KioskCredential")["status"]).ShouldBe("StorePending", "the credential of a kiosk comes with BLK-F2-002");
        var contact = Record(Store(account, "Sql:org.Employee"), org.Ana);
        ((string?)contact["email"], (string?)contact["phone"], (bool?)contact["usesKioskOnly"]).ShouldBe(("ana.perez@example.com", "+529991234567", false));
        var invitation = Record(Store(account, "Sql:org.Invitation"), org.AnaInvitation);
        invitation.Select(static field => field.Key).ShouldBe(["activatedAt", "channel", "createdAt", "expiresAt", "reminderCount", "sentAt", "status", "updatedAt"]);
        ((string?)invitation["status"], (int?)invitation["reminderCount"], (string?)invitation["activatedAt"]).ShouldBe(("Activated", 1, "2026-01-04T17:00:00.000Z"));

        // Nothing of anyone else, of the structure around her, of who acted on her rows, or of tenant B; no cipher, no blind index, no code.
        foreach (var other in new[]
        {
            org.Eva, org.Bruno, org.BrunoUser, org.Hr, org.ActivationCode, org.Subordinate, org.BrunoRole, org.BrunoValue, org.TenantValue, org.BrunoInvitation,
            org.RoleInB, org.ValueInB, org.Cancun,
        })
        {
            text.ShouldNotContain(other.ToString(), Case.Insensitive);
        }

        foreach (var withheld in new[] { "Equipo Norte", "Equipo Sur", "Mérida", "Turno nocturno", "Acuerdo firmado", "Bruno", "Cipher", "BlindIndex", "activationCodeId" })
        {
            text.ShouldNotContain(withheld, Case.Insensitive);
        }

        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun ORDER BY DataCategory;"))
            .ShouldBe(["Account|False|2", "TimeRecord|False|14"]);

        // Nothing of Ana reaches a log: not her ids, her identifiers, her contact nor her names.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { org.Ana.ToString(), org.AnaUser.ToString(), Curp, Nss, "ana.perez", "9991234567", "Pérez", "Ana María", "E-001" })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_anything_in_org_gets_each_of_its_stores_delivered_empty()
    {
        var org = new OrganizationWorld();
        var carla = EmployeeId.From(Guid.CreateVersion7());
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        var (request, sha) = await AnsweredRequestAsync(database, carla.Value, 1, OrganizationResolution);

        var exportId = (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()))).Value.ExportId;
        await DispatchAsync(database);
        await GenerateAsync(database, exportId);
        var job = await ExportAsync(database, exportId);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 0));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, exportId)).Single().BlobPath, "application/json"))!.AsObject();
        ((bool?)package["complete"], (int?)package["items"]).ShouldBe((false, 0));
        foreach (var (category, stores) in new[] { ("TimeRecord", OrganizationTimeRecordStores), ("Account", OrganizationAccountStores) })
        {
            var written = Category(package, category)["stores"]!.AsArray();
            foreach (var name in stores)
            {
                Store(written, name).ToJsonString().ShouldBe(
                    $$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{name}}"}""", $"{category} {name}");
            }
        }

        (await RowsAsync(database, "SELECT DataCategory, ItemCount FROM compl.ArcoCommandRun ORDER BY DataCategory;")).ShouldBe(["Account|0", "TimeRecord|0"]);
    }

    private static List<string> Items(JsonArray stores) =>
    [
        .. stores.Where(static store => ((string)store!["store"]!).StartsWith("Sql:org.", StringComparison.Ordinal))
            .Select(static store => $"{(string?)store!["store"]}|{(int?)store["items"]}"),
    ];

    private static List<string?> Ids(JsonObject store) => [.. store["records"]!.AsArray().Select(static record => (string?)record!["id"])];

    private static JsonObject Record(JsonObject store, string id) =>
        store["records"]!.AsArray().Single(record => (string?)record!["id"] == id)!["fields"]!.AsObject();

    // The value of one field in each record of the store.
    private static List<string?> Values(JsonObject store, string field) => [.. store["records"]!.AsArray().Select(record => (string?)record!["fields"]![field])];

    /// <summary>
    /// In tenant A: Ana at Mérida (Alfa) with her identification (CURP and NSS encrypted as Organization writes them), her contact, her account, the boss
    /// she had and the one she has, the team she was in and the one she is in (which she leads), the work site she is responsible for, two roles of her user
    /// (one revoked), her group of policies, a value set for her alone and her invitation; around her, Bruno at Cancún, Carlos and Diana (her managers), Eva
    /// (whom she manages) and what is theirs. In tenant B, a role of her user and a value set for her id, which row-level security keeps out.
    /// </summary>
    private static async Task SeedOrganizationAsync(TestDatabase database, OrganizationWorld org)
    {
        var structure = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, org.Ana, org.Bruno);
        org.Merida = structure.Merida;
        org.Cancun = structure.Cancun;
        byte[] curp;
        byte[] nss;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var encryptor = scope.ServiceProvider.GetRequiredService<IFieldEncryptor>();
            curp = await encryptor.EncryptAsync(EmployeeVocabulary.CurpColumn, org.Ana, Curp, Token);
            nss = await encryptor.EncryptAsync(EmployeeVocabulary.NssColumn, org.Ana, Nss, Token);
        }

        await ExecuteAsync(database, $"""
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES ('{org.Carlos}', @tenant, N'Carlos', N'Uno', N'Carlos', 1, 0, 'Active'), ('{org.Diana}', @tenant, N'Diana', N'Dos', N'Diana', 1, 0, 'Active'),
                   ('{org.Eva}', @tenant, N'Eva', N'Tres', N'Eva', 1, 0, 'Active');
            UPDATE org.Employee SET GivenNames = N'Ana María', FamilyName = N'Pérez', SecondFamilyName = N'Luna', DisplayName = N'Ana', Email = N'ana.perez@example.com',
                Phone = '+529991234567', UsesKioskOnly = 0, CurpCipher = 0x{Convert.ToHexString(curp)}, CurpBlindIndex = 0x{Convert.ToHexString(new byte[32])},
                NssCipher = 0x{Convert.ToHexString(nss)}, NssBlindIndex = 0x{Convert.ToHexString(Enumerable.Repeat((byte)1, 32).ToArray())},
                CreatedAtUtc = '2026-01-02T15:00:00', CreatedByUserId = '{org.Hr}', UpdatedByUserId = '{org.Hr}'
            WHERE Id = '{org.Ana}';
            UPDATE org.WorkSite SET ResponsibleEmployeeId = CASE Id WHEN '{org.Merida}' THEN '{org.Ana}' ELSE '{org.Bruno}' END;
            INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom, ValidTo, CreatedByUserId)
            VALUES ('{org.OldBoss}', @tenant, '{org.Ana}', '{org.Carlos}', '2026-01-01', '2026-06-01', '{org.Hr}'),
                   ('{org.NewBoss}', @tenant, '{org.Ana}', '{org.Diana}', '2026-06-01', NULL, '{org.Hr}'),
                   ('{org.Subordinate}', @tenant, '{org.Eva}', '{org.Ana}', '2026-06-01', NULL, '{org.Hr}');
            INSERT INTO org.ManagerClosure (TenantId, AncestorEmployeeId, DescendantEmployeeId, Depth)
            VALUES (@tenant, '{org.Diana}', '{org.Ana}', 1), (@tenant, '{org.Ana}', '{org.Eva}', 1), (@tenant, '{org.Diana}', '{org.Eva}', 2);
            INSERT INTO org.Team (Id, TenantId, Name, LeaderEmployeeId, Status)
            VALUES ('{org.North}', @tenant, N'Equipo Norte', '{org.Ana}', 'Active'), ('{org.South}', @tenant, N'Equipo Sur', '{org.Diana}', 'Active');
            INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom, ValidTo)
            VALUES (@tenant, '{org.South}', '{org.Ana}', '2026-01-01', '2026-06-01'), (@tenant, '{org.North}', '{org.Ana}', '2026-06-01', NULL),
                   (@tenant, '{org.North}', '{org.Eva}', '2026-06-01', NULL);
            INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, RevokedAtUtc, RevokedByUserId, CreatedAtUtc)
            VALUES ('{org.SelfRole}', @tenant, '{org.AnaUser}', 'Employee', 'Self', NULL, '2026-01-02', NULL, '{org.Hr}', NULL, NULL, '2026-01-02T15:00:00'),
                   ('{org.SiteRole}', @tenant, '{org.AnaUser}', 'HrGeneralist', 'WorkSite', '{org.Merida}', '2026-03-01', NULL, '{org.Hr}', '2026-07-01T15:00:00', '{org.Hr}',
                    '2026-03-01T15:00:00'),
                   ('{org.BrunoRole}', @tenant, '{org.BrunoUser}', 'Employee', 'Self', NULL, '2026-01-02', NULL, '{org.Hr}', NULL, NULL, '2026-01-02T15:00:00');
            INSERT INTO org.PolicyGroup (Id, TenantId, Name, Priority) VALUES ('{org.NightShift}', @tenant, N'Turno nocturno', 10);
            INSERT INTO org.PolicyGroupMembership (TenantId, PolicyGroupId, EmployeeId, ValidFrom, ValidTo, CreatedByUserId)
            VALUES (@tenant, '{org.NightShift}', '{org.Ana}', '2026-02-01', NULL, '{org.Hr}'), (@tenant, '{org.NightShift}', '{org.Bruno}', '2026-02-01', NULL, '{org.Hr}');
            INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ValidTo, ChangeReason, LegalWarningAcceptedByUserId, CreatedByUserId)
            VALUES ('{org.AnaValue}', @tenant, 'Overtime', 'weeklyLimitMinutes', N'540', 'Employee', '{org.Ana}', '2026-02-01', NULL, N'Acuerdo firmado con Bruno', '{org.Hr}', '{org.Hr}'),
                   ('{org.TenantValue}', @tenant, 'Overtime', 'weeklyLimitMinutes', N'600', 'Tenant', NULL, '2026-01-01', NULL, N'General', NULL, '{org.Hr}'),
                   ('{org.BrunoValue}', @tenant, 'Overtime', 'weeklyLimitMinutes', N'480', 'Employee', '{org.Bruno}', '2026-02-01', NULL, N'General', NULL, '{org.Hr}');
            INSERT INTO org.Invitation (Id, TenantId, EmployeeId, Channel, Status, SentAtUtc, ExpiresAtUtc, ActivatedAtUtc, ActivationCodeId, ReminderCount, CreatedByUserId)
            VALUES ('{org.AnaInvitation}', @tenant, '{org.Ana}', 'Email', 'Activated', '2026-01-03T15:00:00', '2026-01-10T15:00:00', '2026-01-04T17:00:00',
                    '{org.ActivationCode}', 1, '{org.Hr}'),
                   ('{org.BrunoInvitation}', @tenant, '{org.Bruno}', 'Sms', 'Sent', '2026-01-03T15:00:00', '2026-01-10T15:00:00', NULL, '{Guid.CreateVersion7()}', 0,
                    '{org.Hr}');
            """);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, org.AnaUser, org.Ana, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, org.BrunoUser, org.Bruno, "Active");
        }

        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            "INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc) "
            + $"VALUES ('{org.RoleInB}', @tenant, '{org.AnaUser}', 'TenantAdmin', 'Tenant', NULL, '2026-01-02', NULL, '{org.Hr}', '2026-01-02T15:00:00');",
            "INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ValidTo, ChangeReason, CreatedByUserId) "
            + $"VALUES ('{org.ValueInB}', @tenant, 'Overtime', 'weeklyLimitMinutes', N'300', 'Employee', '{org.Ana}', '2026-02-01', NULL, N'General', '{org.Hr}');");
    }

    /// <summary>The people and the rows of <see cref="SeedOrganizationAsync"/>.</summary>
    private sealed class OrganizationWorld
    {
        public Guid Ana { get; } = Guid.CreateVersion7();

        public Guid AnaUser { get; } = Guid.CreateVersion7();

        public Guid Bruno { get; } = Guid.CreateVersion7();

        public Guid BrunoUser { get; } = Guid.CreateVersion7();

        public Guid Carlos { get; } = Guid.CreateVersion7();

        public Guid Diana { get; } = Guid.CreateVersion7();

        public Guid Eva { get; } = Guid.CreateVersion7();

        public Guid Hr { get; } = Guid.CreateVersion7();

        public Guid Merida { get; set; }

        public Guid Cancun { get; set; }

        public Guid OldBoss { get; } = Guid.CreateVersion7();

        public Guid NewBoss { get; } = Guid.CreateVersion7();

        public Guid Subordinate { get; } = Guid.CreateVersion7();

        public Guid North { get; } = Guid.CreateVersion7();

        public Guid South { get; } = Guid.CreateVersion7();

        public Guid SelfRole { get; } = Guid.CreateVersion7();

        public Guid SiteRole { get; } = Guid.CreateVersion7();

        public Guid BrunoRole { get; } = Guid.CreateVersion7();

        public Guid RoleInB { get; } = Guid.CreateVersion7();

        public Guid NightShift { get; } = Guid.CreateVersion7();

        public Guid AnaValue { get; } = Guid.CreateVersion7();

        public Guid TenantValue { get; } = Guid.CreateVersion7();

        public Guid BrunoValue { get; } = Guid.CreateVersion7();

        public Guid ValueInB { get; } = Guid.CreateVersion7();

        public Guid AnaInvitation { get; } = Guid.CreateVersion7();

        public Guid BrunoInvitation { get; } = Guid.CreateVersion7();

        public Guid ActivationCode { get; } = Guid.CreateVersion7();
    }
}
