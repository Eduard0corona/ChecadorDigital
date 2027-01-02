using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.ApprovalRouteSnapshotTests;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// After the mark, every link of the chain is the reading of Organization (<c>SUPUESTO</c> 271; recommendation of the authorized assistant on #600, comment
/// 8251795516): the adscription in force at the instant of the subject and its local date, as the context of a punch reads them, and the manager of that
/// date. Across a change of work site toward the west the old adscription goes on, on its last day, until the new one starts in its zone; toward the east
/// the new one counts once started. A real gap or a cycle fails closed without a snapshot, a step or an event; a person placed without a manager is A-2.
/// </summary>
public sealed partial class ApprovalsCutoverTests
{
    // The change of work site and of manager is on 17 January 2027 for the managers below. 04:59:59 UTC is still the 16th in Cancún (UTC−5); 05:00 is
    // 00:00 of the 17th there; 05:30 is 00:30 of the 17th in Cancún and 21:30 of the 16th in Tijuana (UTC−8); 08:00 is 00:00 of the 17th in Tijuana.
    private const string Change = "2027-01-17";

    [Fact]
    public async Task SUPUESTO_271_after_the_mark_the_chain_reads_the_adscription_in_force_across_a_change_of_zone_and_the_manager_of_its_day()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);

        // West: Cancún until the 17th, Tijuana from it; East: Tijuana until the 17th, Cancún from it. Each answers to one person until the 17th and to
        // another from it, so the level 2 (ManagerOfManager) says which day was read. One worker of theirs per case, each with one punch on the 15th.
        var cases = new (Instant At, bool West, bool After, string Why)[]
        {
            (Instant.FromUtc(2027, 1, 17, 4, 59, 59), false, false, "east, 23:59:59 of the 16th in Cancún: the old one in Tijuana"),
            (Instant.FromUtc(2027, 1, 17, 5, 0), false, true, "east, exactly 00:00 of the 17th in Cancún: the new one counts"),
            (Instant.FromUtc(2027, 1, 17, 5, 30), true, false, "west, between the two midnights: the old one on its last day"),
            (Instant.FromUtc(2027, 1, 17, 5, 30), false, true, "east, between the two midnights: the new one"),
            (Instant.FromUtc(2027, 1, 17, 7, 59, 59), true, false, "west, one second before 00:00 of the 17th in Tijuana"),
            (Instant.FromUtc(2027, 1, 17, 8, 0), true, true, "west, exactly 00:00 of the 17th in Tijuana: the new one"),
        };
        var workers = new List<(Guid Employee, HttpClient Client, Guid Punch)>();
        foreach (var _ in cases)
        {
            var (employee, client) = await WorkerAsync(identity, api);
            workers.Add((employee, client, await RiskSignalAdditionTests.PunchAsync(client, Nine)));
        }

        var west = await PlacedManagerAsync(identity, admin, workers[2].Employee, "America/Cancun");
        var east = await PlacedManagerAsync(identity, admin, workers[0].Employee, "America/Tijuana");
        foreach (var index in new[] { 1, 3, 4, 5 })
        {
            await AssignAsync(admin, workers[index].Employee, cases[index].West ? west : east);
        }

        var (westBefore, westAfter, eastBefore, eastAfter) = (await HireAsync(identity), await HireAsync(identity), await HireAsync(identity), await HireAsync(identity));
        await ManagerFromAsync(identity.Database, west, westBefore, "2026-01-01");
        await ManagerFromAsync(identity.Database, west, westAfter, Change);
        await ManagerFromAsync(identity.Database, east, eastBefore, "2026-01-01");
        await ManagerFromAsync(identity.Database, east, eastAfter, Change);
        await MoveAsync(identity.Database, west, "America/Tijuana");
        await MoveAsync(identity.Database, east, "America/Cancun");

        await using var worker = Worker(identity.Database, clock, freeze: true, new FakeLogger<OpenApprovalConsumer>());
        await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, LevelAssignee.ManagerOfManager));
        await ExecuteAsync(identity.Database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-15T00:00:00Z\"', SYSUTCDATETIME());");

        foreach (var (index, (at, isWest, after, why)) in cases.Index())
        {
            var (employee, client, punch) = workers[index];
            var manager = isWest ? west : east;
            var above = (isWest, after) switch { (true, false) => westBefore, (true, true) => westAfter, (false, false) => eastBefore, _ => eastAfter };
            clock.Now = at;
            var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
            await DispatchAsync(worker);
            (await PendingAsync(identity.Database)).ShouldBeEmpty(why);
            var levels = JsonNode.Parse(await RouteJsonAsync(identity.Database, correction))!["levels"]!.AsArray();
            levels.Select(static level => ((string?)level!["assignee"], (string?)level["employeeId"]))
                .ShouldBe([("DirectManager", manager.ToString("D")), ("ManagerOfManager", above.ToString("D"))], why);
        }

        (await SnapshotsAsync(identity.Database), await SnapshotsAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((6, 0));
    }

    [Fact]
    public async Task SUPUESTO_271_after_the_mark_a_real_gap_or_a_cycle_fails_closed_without_writing_and_a_manager_placed_without_one_is_A_2()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);

        // Ana → M, whose adscription in Cancún ends on the 17th without a successor (a real gap) and who has no manager: nothing accredits M that day.
        var m = await PlacedManagerAsync(identity, admin, ana, "America/Cancun");
        await ExecuteInTenantAsync(identity.Database, $"UPDATE org.EmployeeAssignment SET ValidTo = '{Change}' WHERE EmployeeId = '{m:D}' AND ValidTo IS NULL;");

        // Bruno → N → O → N: a cycle, which only a write outside the API can leave (ManagerCycleDetected refuses it).
        var n = await PlacedManagerAsync(identity, admin, bruno, "America/Mexico_City");
        var o = await HireAsync(identity);
        await ManagerFromAsync(identity.Database, n, o, "2026-01-01");
        await ManagerFromAsync(identity.Database, o, n, "2026-01-01");

        await using var worker = Worker(identity.Database, clock, freeze: true, new FakeLogger<OpenApprovalConsumer>());
        await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, LevelAssignee.ManagerOfManager));
        await ExecuteAsync(identity.Database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-15T00:00:00Z\"', SYSUTCDATETIME());");

        // The gap: not read as "M without a manager" (A-2), never HR for want of data. Nothing is written and the delivery waits for its retry.
        clock.Now = Later;
        var (anaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBe([(1, "System.InvalidOperationException")]);
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((0, 0));
        (await EventsAsync(identity.Database)).ShouldNotContain(static message => message.Type == nameof(ApprovalStepOpenedV1));

        // The authentic A-2 control of the same shape: M placed again from the 17th (a successor in Tijuana), still without a manager. The retry opens, the
        // level 1 is M and the level 2, with nobody above M, goes to HR of the scope.
        await MoveAsync(identity.Database, m, "America/Tijuana", endOld: false);
        clock.Now = clock.Now.Plus(Duration.FromHours(1));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        JsonNode.Parse(await RouteJsonAsync(identity.Database, anaCorrection))!["levels"]!.AsArray()
            .Select(static level => ((string?)level!["assignee"], (string?)level["employeeId"]))
            .ShouldBe([("DirectManager", m.ToString("D")), ("HrOfScope", null)]);

        // The cycle fails closed the same way, and writes nothing of Bruno.
        var (brunoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBe([(1, "System.InvalidOperationException")]);
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((1, 1), "only Ana's");
        (await CountOfAsync(identity.Database, "SELECT COUNT(*) FROM req.ApprovalRouteSnapshot WHERE SubjectId = @id;", brunoCorrection)).ShouldBe(0);

        // Tenant B sees and gets nothing (SEC-002).
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB), await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task SUPUESTO_271_in_19h_a_worker_without_an_adscription_in_force_on_the_day_of_the_subject_opens_with_HR_and_the_valid_control_with_the_manager()
    {
        // FreezeRoutes off (19h, the legacy null of GetDirectManagerAsync): the level 1 of direct_manager goes to HR when the worker has no adscription in
        // force at the instant of the subject, even with the assignment of the manager still open; the same worker placed that day opens with the manager.
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);
        var anaBoss = await ManagerAsync(identity, admin, ana);
        var brunoBoss = await ManagerAsync(identity, admin, bruno);
        await using var worker = Worker(identity.Database, clock, freeze: false, new FakeLogger<OpenApprovalConsumer>());

        clock.Now = Later;
        var (anaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        var (brunoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));

        // Before the delivery, a seed the API does not offer: Ana's adscription ends on the 17th (the day of the subject is out: ValidTo exclusive) and
        // Bruno's, the control of the same shape, on the 18th. Both assignments of a manager stay open.
        await ExecuteInTenantAsync(identity.Database, $"""
            UPDATE org.EmployeeAssignment SET ValidTo = '{Change}' WHERE EmployeeId = '{ana:D}' AND ValidTo IS NULL;
            UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-18' WHERE EmployeeId = '{bruno:D}' AND ValidTo IS NULL;
            """);
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();

        Pick(await ApprovalInboxTests.StepAsync(identity.Database, anaCorrection), "AssigneeKind", "AssigneeEmployeeId").ShouldBe(["HrOfScope", null], "A-2: HR, never the manager of a stale adscription");
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, brunoCorrection), "AssigneeKind", "AssigneeEmployeeId").ShouldBe(["DirectManager", brunoBoss]);
        anaBoss.ShouldNotBe(brunoBoss);
        (await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe(0);
    }

    // A person hired at a work site in the zone given, named direct manager of the worker from 2026 (D38) through the API.
    private static async Task<Guid> PlacedManagerAsync(IdentityServer identity, HttpClient admin, Guid employee, string zone)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        var manager = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user, zone: zone);
        await AssignAsync(admin, employee, manager);
        return manager;
    }

    private static async Task<Guid> HireAsync(IdentityServer identity)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        return await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user);
    }

    // The manager of the person from the date given: the open row, if any, ends that day (a seed the API gives only from today on).
    private static Task ManagerFromAsync(TestDatabase database, Guid employee, Guid manager, string from) =>
        ExecuteInTenantAsync(database, $"""
            UPDATE org.ManagerAssignment SET ValidTo = '{from}' WHERE EmployeeId = '{employee:D}' AND ValidTo IS NULL AND ValidFrom < '{from}';
            INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom) VALUES (NEWID(), '{TestDatabase.TenantA.Value:D}', '{employee:D}', '{manager:D}', '{from}');
            """);

    // From the change, the person is adscribed to a new work site in the zone given; the open adscription ends that day unless it already ended.
    private static Task MoveAsync(TestDatabase database, Guid employee, string zone, bool endOld = true)
    {
        var end = endOld ? $"UPDATE org.EmployeeAssignment SET ValidTo = '{Change}' WHERE EmployeeId = '{employee:D}' AND ValidTo IS NULL;" : string.Empty;
        return ExecuteInTenantAsync(database, $"""
            DECLARE @site uniqueidentifier = NEWID();
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status, CreatedAtUtc)
            VALUES (@site, '{TestDatabase.TenantA.Value:D}', 'S-' + LEFT(CONVERT(nvarchar(36), @site), 8), N'Centro nuevo', 'Office', NCHAR(123) + NCHAR(125), '{zone}', 'Active', SYSUTCDATETIME());
            {end}
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom) VALUES (NEWID(), '{TestDatabase.TenantA.Value:D}', '{employee:D}', @site, '{Change}');
            """);
    }

    private static async Task<int> CountOfAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return Convert.ToInt32(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
    }
}
