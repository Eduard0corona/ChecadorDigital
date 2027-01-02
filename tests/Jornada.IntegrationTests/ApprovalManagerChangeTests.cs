using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// A change of the direct manager with pending steps (RN-205; BLK-F2-004 part 4d): Organization publishes <c>ManagerChangedV1</c> and Requests supersedes
/// each pending step of the worker whose approver comes from the chain of managers with a step of the same level for the new one, which keeps its date
/// of escalation and its level of escalation (<c>PA-F2-004-9</c>). The decided, cancelled and named steps stay; the superseded one leaves the inbox and
/// can no longer be decided.
/// </summary>
public sealed class ApprovalManagerChangeTests(SqlServerFixture sql)
{
    // 09:00 in Mexico City, when the worker clocks in; 20:00 of that day, when the correction is asked for; noon of the next day, when the manager changes.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Changed = Instant.FromUtc(2027, 1, 16, 18, 0);
    private static readonly LocalDate ChangeDay = new(2027, 1, 16);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_205_the_pending_steps_of_the_former_manager_go_to_the_new_one_with_their_due_date_and_the_others_stay()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (formerUser, former, formerClient) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);

        // Other steps of the worker, as later parts open them: one already escalated, one of a user the route names, one approved and one cancelled.
        var escalated = await CopyAsync(identity.Database, stepId, "EscalationLevel = 1, DueAtUtc = '2027-01-17T02:00:00'");
        var named = await CopyAsync(identity.Database, stepId, "AssigneeKind = 'SpecificUser', AssigneeEmployeeId = NULL, AssigneeUserId = @user", formerUser);
        var approved = await CopyAsync(identity.Database, stepId, "Status = 'Approved', DecidedByUserId = @user, DecidedAtUtc = '2027-01-16T03:00:00'", formerUser);
        var cancelled = await CopyAsync(identity.Database, stepId, "Status = 'Cancelled'");
        var before = await StepsAsync(identity.Database, correction);

        clock.Now = Changed;
        using var admin = await AdminAsync(identity, api);
        var (_, successor, successorClient) = await AssignAsync(identity, api, admin, employee, "2027-01-16");
        await DeliverAsync(identity.Database, clock);

        // The step of the former manager is superseded, nobody decided it, and a new one of the same level waits for the new manager with its card.
        var (old, replacement) = Pair(await StepsAsync(identity.Database, correction));
        Pick(old, "Id", "Status", "AssigneeKind", "AssigneeEmployeeId", "DecidedByUserId", "DecidedAtUtc", "DecisionPayloadJson")
            .ShouldBe([stepId, "Superseded", "DirectManager", former, null, null, null]);
        old["UpdatedAtUtc"].ShouldNotBeNull();
        Pick(replacement, "Status", "AssigneeKind", "AssigneeEmployeeId", "AssigneeUserId", "DelegatedFromEmployeeId", "DecidedByUserId")
            .ShouldBe(["Pending", "DirectManager", successor, null, null, null]);
        Pick(replacement, "SubjectModule", "SubjectType", "SubjectEmployeeId", "RequesterUserId", "Level", "DueAtUtc", "EscalationLevel", "SummaryJson")
            .ShouldBe(Pick(before.Single(), "SubjectModule", "SubjectType", "SubjectEmployeeId", "RequesterUserId", "Level", "DueAtUtc", "EscalationLevel", "SummaryJson"));

        // PA-F2-004-9 (conservative choice): the new step keeps the date of escalation and the level of escalation of the one it supersedes.
        var (_, moved) = Pair(await StepsAsync(identity.Database, escalated));
        Pick(moved, "Status", "AssigneeEmployeeId", "DueAtUtc", "EscalationLevel").ShouldBe(["Pending", successor, new DateTime(2027, 1, 17, 2, 0, 0), (byte)1]);

        // The step of a named user, the approved one and the cancelled one do not change (RN-205: "las resueltas no cambian").
        Pick((await StepsAsync(identity.Database, named)).ShouldHaveSingleItem(), "Status", "AssigneeKind", "AssigneeUserId").ShouldBe(["Pending", "SpecificUser", formerUser]);
        Pick((await StepsAsync(identity.Database, approved)).ShouldHaveSingleItem(), "Status", "AssigneeEmployeeId").ShouldBe(["Approved", former]);
        Pick((await StepsAsync(identity.Database, cancelled)).ShouldHaveSingleItem(), "Status", "AssigneeEmployeeId").ShouldBe(["Cancelled", former]);

        // Each move is audited by the system, with the subject, the new step and the cause; nothing but ids and codes.
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "ApprovalStepReassigned").ToList();
        audited.Select(static entry => (entry.EntityType, entry.ActorKind, entry.ActorUserId))
            .ShouldBe([("ApprovalStep", "System", (Guid?)null), ("ApprovalStep", "System", (Guid?)null)]);
        var entry = audited.Single(entry => entry.EntityId == stepId.ToString("D"));
        var scope = JsonNode.Parse(entry.ScopeJson!)!;
        ((string?)scope["subjectId"], (string?)scope["employeeId"], (string?)scope["replacementStepId"], (string?)scope["cause"], (string?)scope["effectiveDate"])
            .ShouldBe((correction.ToString("D"), employee.ToString("D"), ((Guid)replacement["Id"]!).ToString("D"), "ManagerChanged", "2027-01-16"));
        JsonNode.Parse(entry.ChangesJson!)!.AsArray().Select(static change => ((string?)change!["field"], (string?)change["before"], (string?)change["after"])).ShouldBe(
        [
            ("Status", "Pending", "Superseded"),
            ("AssigneeKind", "DirectManager", "DirectManager"),
            ("AssigneeEmployeeId", former.ToString("D"), successor.ToString("D")),
        ]);

        // The inbox: the new manager sees them; the former one manages nobody now. The superseded step is decided by nobody (not even HR of the
        // scope, A-4), the new one by the new manager.
        (await ApprovalInboxTests.ItemsAsync(successorClient)).ShouldBe([escalated, correction]);
        using (var inbox = await formerClient.GetAsync(new Uri("/api/v1/approvals/inbox", UriKind.Relative), Token))
        {
            inbox.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        (await ApprovalInboxTests.ItemsAsync(admin)).ShouldBe([escalated, correction, named], ignoreOrder: true);
        var (superseded, problem, _) = await ApprovalDecisionTests.DecideAsync(admin, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
        superseded.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("RequestAlreadyResolved");
        var (decided, view, _) = await ApprovalDecisionTests.DecideAsync(successorClient, (Guid)replacement["Id"]!, "approve", [], Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        ((string?)view["stepId"], (string?)view["subjectId"]).ShouldBe((((Guid)replacement["Id"]!).ToString(), correction.ToString()));
    }

    [Fact]
    public async Task RN_205_a_step_of_hr_because_the_worker_had_no_manager_goes_to_the_first_one_once_and_only_in_its_tenant()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        Pick((await StepsAsync(identity.Database, correction)).Single(), "AssigneeKind", "AssigneeEmployeeId").ShouldBe(["HrOfScope", null], "A-2: no manager");

        // A step of another tenant that names the same worker (a forged row: ids never repeat across tenants).
        var foreign = await ForeignStepAsync(identity.Database, employee);

        // The worker gets their first manager; its event waits while the same event of tenant B is delivered first: it changes nothing in either.
        clock.Now = Changed;
        using var admin = await AdminAsync(identity, api);
        var (_, first, firstClient) = await AssignAsync(identity, api, admin, employee, "2027-01-16");
        await SetAsideAsync(identity.Database);
        var change = new ManagerChangedV1(EmployeeId.From(employee), ChangeDay, [ManagerAssignmentField.ManagerEmployeeId]);
        await SendAsync(identity.Database, clock, change, TestDatabase.TenantB);
        await DeliverAsync(identity.Database, clock);
        Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Id", "Status", "AssigneeKind").ShouldBe([stepId, "Pending", "HrOfScope"]);
        (await ForeignStepsAsync(identity.Database, foreign)).ShouldBe([("Pending", "HrOfScope")]);

        // Delivered in its tenant: SUPUESTO 25, the level is the one of the direct manager, so the step of HR goes to the first manager.
        await SendAsync(identity.Database, clock, change, TestDatabase.TenantA);
        await DeliverAsync(identity.Database, clock);
        var (old, replacement) = Pair(await StepsAsync(identity.Database, correction));
        Pick(old, "Id", "Status", "AssigneeKind").ShouldBe([stepId, "Superseded", "HrOfScope"]);
        Pick(replacement, "Status", "AssigneeKind", "AssigneeEmployeeId", "DueAtUtc").ShouldBe(["Pending", "DirectManager", first, old["DueAtUtc"]]);
        (await ApprovalInboxTests.ItemsAsync(firstClient)).ShouldBe([correction]);
        (await ForeignStepsAsync(identity.Database, foreign)).ShouldBe([("Pending", "HrOfScope")], "the other tenant is never touched");

        // Delivered again (the outbox may repeat it, or another change may already be in force): nothing moves twice.
        await SendAsync(identity.Database, clock, change, TestDatabase.TenantA);
        await DeliverAsync(identity.Database, clock);
        (await StepsAsync(identity.Database, correction)).Count.ShouldBe(2);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static entry => entry.Action == "ApprovalStepReassigned").ShouldBe(1);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantB)).ShouldNotContain(static entry => entry.Action == "ApprovalStepReassigned");
    }

    [Fact]
    public async Task SUPUESTO_271_a_step_of_hr_of_a_worker_without_an_adscription_in_force_stays_with_hr_when_they_get_a_manager_and_the_valid_control_moves()
    {
        // GetDirectManagerAsync reads the manager over the adscription in force now (SUPUESTO 271): Ana's ended the day before the change (data the API does
        // not leave), so no manager is accredited and her step of HR stays; Bruno, placed that day, gets his first manager and his step moves (SUPUESTO 25).
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);
        clock.Now = Evening;
        var (anaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        var (brunoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));
        var (anaStep, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, anaCorrection);
        await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, brunoCorrection);

        clock.Now = Changed;
        using var admin = await AdminAsync(identity, api);
        await AssignAsync(identity, api, admin, ana, "2027-01-16");
        var (_, brunoBoss, _) = await AssignAsync(identity, api, admin, bruno, "2027-01-16");

        // After the API names the manager and before Requests reads the change: Ana's adscription ends on the 16th (the day of the change is out).
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-16' WHERE EmployeeId = '{ana:D}' AND ValidTo IS NULL;");
        }

        await DeliverAsync(identity.Database, clock);

        Pick((await StepsAsync(identity.Database, anaCorrection)).ShouldHaveSingleItem(), "Id", "Status", "AssigneeKind", "AssigneeEmployeeId")
            .ShouldBe([anaStep, "Pending", "HrOfScope", null], "no manager accredited without an adscription in force: A-2 stays");
        var (_, replacement) = Pair(await StepsAsync(identity.Database, brunoCorrection));
        Pick(replacement, "Status", "AssigneeKind", "AssigneeEmployeeId").ShouldBe(["Pending", "DirectManager", brunoBoss]);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static entry => entry.Action == "ApprovalStepReassigned").ShouldBe(1);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantB)).ShouldNotContain(static entry => entry.Action == "ApprovalStepReassigned");
    }

    // An administrator of tenant A, signed in to it.
    internal static async Task<HttpClient> AdminAsync(IdentityServer identity, ApiServer api)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, "TenantAdmin", "Tenant", null);
        return api.CreateClient(await TokenAsync(identity, user));
    }

    // A person hired and named the new direct manager of the worker from the day given (D38: the one in force ends the day before).
    internal static async Task<(Guid User, Guid Employee, HttpClient Client)> AssignAsync(IdentityServer identity, ApiServer api, HttpClient admin, Guid employee, string validFrom)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        var manager = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user);
        var (assigned, assignment) = await ReviewPunchTests.PostAsync(
            admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = manager.ToString(), ["validFrom"] = validFrom }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        return (user, manager, api.CreateClient(await TokenAsync(identity, user)));
    }

    // The worker delivers the outbox, and every change of manager reaches Requests without an error.
    internal static async Task DeliverAsync(TestDatabase database, FieldEncryptionTests.MutableClock clock)
    {
        await using var worker = ApprovalInboxTests.Worker(database, clock);
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await EventsAsync(database)).Where(static message => message.Type == nameof(ManagerChangedV1))
            .ShouldAllBe(static message => message.ProcessedAtUtc != null && message.LastError == null);
    }

    internal static async Task SendAsync(TestDatabase database, FieldEncryptionTests.MutableClock clock, ManagerChangedV1 change, TenantId tenant)
    {
        await using var worker = ApprovalInboxTests.Worker(database, clock);
        await ApprovalInboxTests.SendAsync(worker, change, tenant);
    }

    // The change Organization published, marked delivered without running, so the test decides when it reaches Requests.
    private static async Task SetAsideAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE outbox.OutboxMessage SET ProcessedAtUtc = SYSUTCDATETIME() WHERE Type = 'ManagerChangedV1' AND ProcessedAtUtc IS NULL;";
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1, "the change committed one event");
    }

    // A copy of the step for another subject of the same worker, changed by the assignments given (SQL), as a later part could open it.
    internal static async Task<Guid> CopyAsync(TestDatabase database, Guid step, string set, Guid? user = null)
    {
        var subject = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind,
                AssigneeEmployeeId, Status, DueAtUtc, EscalationLevel, SummaryJson)
            SELECT @id, TenantId, SubjectModule, SubjectType, @subject, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind, AssigneeEmployeeId, Status,
                DueAtUtc, EscalationLevel, SummaryJson
            FROM req.ApprovalStep WHERE Id = @step;
            UPDATE req.ApprovalStep SET {set} WHERE Id = @id;
            """;
        command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@subject", subject);
        command.Parameters.AddWithValue("@step", step);
        command.Parameters.AddWithValue("@user", (object?)user ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(Token);
        return subject;
    }

    // A pending step of HR in tenant B whose worker is the one of tenant A.
    internal static async Task<Guid> ForeignStepAsync(TestDatabase database, Guid employee)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind, Status,
                DueAtUtc, EscalationLevel, SummaryJson)
            VALUES (@id, @tenant, 'TimeTracking', 'PunchCorrection', @subject, @employee, @requester, 1, 'HrOfScope', 'Pending', '2027-01-18T02:00:00', 0, '{}');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantB.Value);
        command.Parameters.AddWithValue("@subject", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@requester", Guid.CreateVersion7());
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return id;
    }

    internal static async Task<List<(string Status, string AssigneeKind)>> ForeignStepsAsync(TestDatabase database, Guid step)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status, AssigneeKind FROM req.ApprovalStep WHERE SubjectId = (SELECT SubjectId FROM req.ApprovalStep WHERE Id = @id);";
        command.Parameters.AddWithValue("@id", step);
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, string)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        return rows;
    }

    // The steps of a subject in tenant A, the oldest first.
    internal static async Task<List<Dictionary<string, object?>>> StepsAsync(TestDatabase database, Guid subject)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM req.ApprovalStep WHERE SubjectId = @id ORDER BY CreatedAtUtc, Id;";
        command.Parameters.AddWithValue("@id", subject);
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<Dictionary<string, object?>> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, ordinal => reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal)));
        }

        return rows;
    }

    internal static (Dictionary<string, object?> Old, Dictionary<string, object?> New) Pair(List<Dictionary<string, object?>> rows)
    {
        rows.Count.ShouldBe(2, "the superseded step and the one that replaced it");
        return (rows[0], rows[1]);
    }

    internal static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];
}
