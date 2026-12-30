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
using static Jornada.IntegrationTests.ApprovalManagerChangeTests;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The revisions <c>ManagerChanged</c> of RN-205 over a step of an instance of a frozen route (BLK-F2-004 part 4i-2a; 06 ENT-ApprovalRouteSnapshot,
/// «Resolución otra vez por RN-205»; resolution of the owner on <c>PA-F2-004-46</c>): a change of manager and a reassignment append the next revision in
/// the transaction that replaces the step, the same message never appends two, and only a step of the greatest revision decides. A step without an
/// instance (19h) is moved and decided as before. The instance is given by SQL, as part 4i-1 opens it with the switch on.
/// </summary>
public sealed class ApprovalRouteRevisionTests(SqlServerFixture sql)
{
    // 09:00 in Mexico City, when the worker clocks in; 20:00 of that day, when the correction is asked for; noon of the next day, when the manager changes;
    // 23:00 of that day in Mexico City (05:00 of the next one in UTC), when an administrator reassigns.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Changed = Instant.FromUtc(2027, 1, 16, 18, 0);
    // The 17th at 19:00 in Mexico City: a local day that is neither the effective date of the change before (the 16th) nor the day in UTC (the 18th), and
    // before the step is due (comment 8212077361).
    private static readonly Instant Late = Instant.FromUtc(2027, 1, 18, 1, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_205_a_change_of_manager_and_a_reassignment_append_the_next_revision_and_the_same_message_never_appends_two()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        // The tenant in Mexico City: a reassignment of a step of an instance reads its zone (TenantCalendar fails closed with 1911 without it).
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, former, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);

        // A step of 19h of another subject of the same worker, without an instance; the step of the correction with its revision 0.
        var plain = await CopyAsync(identity.Database, stepId, "Level = 1");
        var flow = await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, Route("DirectManager", former));

        // Tenant B has an instance with the same id and a greater revision (a forged shape): neither the filter nor RLS ever let A read it.
        var foreign = await ForeignStepAsync(identity.Database, employee);
        await FreezeAsync(identity.Database, TestDatabase.TenantB, foreign, Route("HrOfScope", null), flow);
        await RevisionAsync(identity.Database, TestDatabase.TenantB, flow, 5);

        clock.Now = Changed;
        using var admin = await AdminAsync(identity, api);
        var (_, successor, _) = await AssignAsync(identity, api, admin, employee, "2027-01-16");
        await DeliverAsync(identity.Database, clock);

        // The assignment of the first manager published a ManagerChangedV1 too: the one of this change is the latest.
        var message = (await EventsAsync(identity.Database)).Last(static message => message.Type == nameof(ManagerChangedV1)).MessageId;

        // The step of the instance: superseded, and its replacement belongs to the revision 1 that the same transaction appended with the message.
        var (old, replacement) = Pair(await StepsAsync(identity.Database, correction));
        Pick(old, "Id", "Status", "FlowInstanceId", "RouteRevision").ShouldBe([stepId, "Superseded", flow, 0]);
        Pick(replacement, "Status", "AssigneeKind", "AssigneeEmployeeId", "FlowInstanceId", "RouteRevision").ShouldBe(["Pending", "DirectManager", successor, flow, 1]);
        var revisions = await SnapshotsAsync(identity.Database, TestDatabase.TenantA, flow);
        revisions.Count.ShouldBe(2);
        Pick(revisions[1], "Revision", "Cause", "CauseMessageId", "CauseEffectiveDate", "ActorKind", "ActorUserId", "SubjectId", "SubjectKind")
            .ShouldBe([1, "ManagerChanged", message, new DateTime(2027, 1, 16), "System", null, correction, "PunchCorrection"]);
        Pick(revisions[1], "ApprovalRouteId", "RouteVersion").ShouldBe(Pick(revisions[0], "ApprovalRouteId", "RouteVersion"), "the same version of the route");
        revisions[1]["RouteJson"].ShouldBe(Route("DirectManager", successor), "only the approver of the level changes");

        // The step of 19h moves as before: no instance, no revision.
        var (_, moved) = Pair(await StepsAsync(identity.Database, plain));
        Pick(moved, "Status", "AssigneeEmployeeId", "FlowInstanceId", "RouteRevision").ShouldBe(["Pending", successor, null, null]);
        (await CountAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(2, "the opening and its revision 1, nothing for the step of 19h");
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB, flow)).Select(static row => row["Revision"]).ShouldBe([0, 5], "tenant B is never touched");
        (await ForeignStepsAsync(identity.Database, foreign)).ShouldBe([("Pending", "HrOfScope")]);

        // The superseded step decides for nobody; a reassignment of the current one appends the revision 2, with the id of the step it supersedes and the
        // date of the reassignment in the zone of the tenant (the 17th, though it is the 18th in UTC and the change before took effect on the 16th).
        (await ApprovalDecisionTests.DecideAsync(admin, stepId, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.Conflict);
        clock.Now = Late;
        var replacementId = (Guid)replacement["Id"]!;
        var (reassigned, view, _, _) = await ApprovalReassignTests.ReassignAsync(
            admin, replacementId, new JsonObject { ["assignee"] = "HrOfScope", ["reasonCode"] = "ApproverUnavailable" }, Guid.NewGuid(), ifMatch: null);
        reassigned.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        var steps = await StepsAsync(identity.Database, correction);
        Pick(steps[^1], "Status", "AssigneeKind", "FlowInstanceId", "RouteRevision").ShouldBe(["Pending", "HrOfScope", flow, 2]);
        revisions = await SnapshotsAsync(identity.Database, TestDatabase.TenantA, flow);
        Pick(revisions[^1], "Revision", "Cause", "CauseMessageId", "CauseEffectiveDate", "ActorKind", "ActorUserId")
            .ShouldBe([2, "ManagerChanged", replacementId, new DateTime(2027, 1, 17), "System", null]);
        revisions[^1]["RouteJson"].ShouldBe(Route("HrOfScope", null));

        // The same ManagerChangedV1 again, after its inbox forgot it (7 days): the state alone would give the step to the manager again; its revision says
        // it is a repetition, so nothing moves and nothing fails.
        await ForgetAsync(identity.Database, message);
        await DeliverAsync(identity.Database, clock);
        (await StepsAsync(identity.Database, correction)).Count.ShouldBe(3);
        Pick((await StepsAsync(identity.Database, correction))[^1], "Status", "AssigneeKind", "RouteRevision").ShouldBe(["Pending", "HrOfScope", 2]);
        (await CountAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(3);

        // The step of the current revision decides.
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(admin, (Guid)steps[^1]["Id"]!, "approve", [], Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
    }

    [Fact]
    public async Task PA_F2_004_46_a_pending_step_of_an_earlier_revision_never_decides_and_one_of_the_current_revision_does()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, boss, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        var flow = await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, Route("DirectManager", boss));
        var events = (await EventsAsync(identity.Database)).Count;

        // A revision 1 committed while the step of the revision 0 still waits (a shape no writer leaves: the revision supersedes it in its transaction).
        await RevisionAsync(identity.Database, TestDatabase.TenantA, flow, 1);
        var (stale, problem, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
        stale.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("RequestAlreadyResolved");
        problem.ToJsonString().ShouldNotContain(flow.ToString(), Case.Insensitive, "the answer never names the instance");
        (await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem()["Status"].ShouldBe("Pending");
        (await EventsAsync(identity.Database)).Count.ShouldBe(events, "no ApprovalDecidedV1");
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).ShouldNotContain(static entry => entry.Action == "ApprovalApproved");

        // The same request once the step belongs to the greatest revision, while tenant B has a greater one on the same id (never read): 200.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE req.ApprovalStep SET RouteRevision = 1 WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", stepId);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        var foreign = await ForeignStepAsync(identity.Database, employee);
        await FreezeAsync(identity.Database, TestDatabase.TenantB, foreign, Route("HrOfScope", null), flow);
        await RevisionAsync(identity.Database, TestDatabase.TenantB, flow, 2);
        var (current, view, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
        current.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        ((string?)view["status"]).ShouldBe("Approved");

        // A step of 19h, without an instance, decides without comparing revisions: ApprovalDecisionTests, unchanged.
    }

    [Fact]
    public async Task PA_F2_004_65_a_reassignment_whose_step_already_names_a_revision_of_its_instance_fails_closed_without_writing()
    {
        // Recommendation of the authorized assistant (comment 8211473331): the id of the step a reassignment supersedes is not a MessageId, and an evidence
        // that already names it (a collision of origins, a forged shape) fails closed instead of making a second revision or moving the step.
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        // The tenant in Mexico City: a reassignment of a step of an instance reads its zone (TenantCalendar fails closed with 1911 without it).
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, boss, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        var flow = await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, Route("DirectManager", boss));
        await RevisionAsync(identity.Database, TestDatabase.TenantA, flow, 1, cause: stepId);
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE req.ApprovalStep SET RouteRevision = 1 WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", stepId);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        using var admin = await AdminAsync(identity, api);
        var (status, view, _, _) = await ApprovalReassignTests.ReassignAsync(
            admin, stepId, new JsonObject { ["assignee"] = "HrOfScope", ["reasonCode"] = "ApproverUnavailable" }, Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.InternalServerError, view.ToJsonString());
        ((string?)view["code"]).ShouldBe("InternalError");
        view.ToJsonString().ShouldNotContain(flow.ToString(), Case.Insensitive, "the answer never names the instance (its instance is the path of the request)");

        // Nothing written: the step still waits for the manager in the revision 1, and the instance keeps its two rows.
        var step = (await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem();
        Pick(step, "Status", "AssigneeKind", "AssigneeEmployeeId", "RouteRevision").ShouldBe(["Pending", "DirectManager", boss, 1]);
        (await CountAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(2);
    }

    [Fact]
    public async Task PA_F2_004_65_a_first_ManagerChangedV1_whose_id_is_the_id_of_a_step_of_the_tenant_fails_closed_and_the_id_of_a_step_of_another_tenant_does_not()
    {
        // Recommendation of the authorized assistant (comment 8212077361): the origin is checked before a first cause of an event is taken, not only on a
        // repetition. A message whose id is the id of a step of the tenant moves nothing and writes nothing; the same event under an id that only tenant B
        // gives a step is authentic for A (B is never read) and is delivered.
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, former, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        var plain = await CopyAsync(identity.Database, stepId, "Level = 1");
        var plainStep = (Guid)(await StepsAsync(identity.Database, plain)).ShouldHaveSingleItem()["Id"]!;
        var flow = await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, Route("DirectManager", former));
        var foreign = await ForeignStepAsync(identity.Database, employee);

        clock.Now = Changed;
        using var admin = await AdminAsync(identity, api);
        var (_, successor, _) = await AssignAsync(identity, api, admin, employee, "2027-01-16");
        // The one of this change, still pending (the one of the first manager was delivered when the step opened).
        var message = (await EventsAsync(identity.Database))
            .Single(static message => message.Type == nameof(ManagerChangedV1) && message.ProcessedAtUtc is null).MessageId;
        await RenameAsync(identity.Database, message, plainStep);
        var audit = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count;

        await DispatchAsync(identity.Database, clock);
        var failed = (await EventsAsync(identity.Database)).Single(message => message.MessageId == plainStep);
        (failed.ProcessedAtUtc, failed.LastError is null).ShouldBe((null, false), "the delivery fails and is retried");
        Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Status", "AssigneeEmployeeId", "RouteRevision").ShouldBe(["Pending", former, 0]);
        Pick((await StepsAsync(identity.Database, plain)).ShouldHaveSingleItem(), "Status", "AssigneeEmployeeId").ShouldBe(["Pending", former], "its transaction rolls back");
        (await CountAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1, "only the opening");
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count.ShouldBe(audit);

        // The same event under the id of the step of tenant B: an authentic first cause for A, delivered with its revision 1.
        await RenameAsync(identity.Database, plainStep, foreign);
        await DeliverAsync(identity.Database, clock);
        var revisions = await SnapshotsAsync(identity.Database, TestDatabase.TenantA, flow);
        Pick(revisions.Single(static row => (int)row["Revision"]! == 1), "Cause", "CauseMessageId").ShouldBe(["ManagerChanged", foreign]);
        Pick((await StepsAsync(identity.Database, correction))[^1], "Status", "AssigneeEmployeeId", "RouteRevision").ShouldBe(["Pending", successor, 1]);
    }

    /// <summary>
    /// The canonical text of a frozen route of a correction whose level 1 the key gives to the direct manager, resolved as given, with
    /// <c>require_distinct_approvers</c> frozen with its default (part 4i-3a: a revision 0 <c>Opened</c> without it fails closed when decided).
    /// </summary>
    private static string Route(string assignee, Guid? employee) =>
        $$$"""{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":null,"value":"direct_manager"},"assignee":"{{{assignee}}}","employeeId":{{{(employee is { } id ? $"\"{id:D}\"" : "null")}}},"userId":null}],"escalation":{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null},"optionalLevelsDeferred":true,"distinctApprovers":{"key":"Approval.require_distinct_approvers","valueId":null,"value":true,"provisional":false}}""";

    // The revision 0 of a new instance of the subject of the step, and the step in it, as part 4i-1 opens them with the switch on.
    internal static async Task<Guid> FreezeAsync(TestDatabase database, TenantId tenant, Guid step, string routeJson, Guid? flow = null)
    {
        var instance = flow ?? Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRouteSnapshot (Id, TenantId, SubjectModule, SubjectType, SubjectId, FlowInstanceId, SubjectKind, ApprovalRouteId, RouteVersion,
                Revision, Cause, RouteJson, RecordedAtUtc, ActorKind)
            SELECT @id, TenantId, SubjectModule, SubjectType, SubjectId, @flow, 'PunchCorrection', @route, 1, 0, 'Opened', @json, SYSUTCDATETIME(), 'System'
            FROM req.ApprovalStep WHERE Id = @step;
            UPDATE req.ApprovalStep SET FlowInstanceId = @flow, RouteRevision = 0 WHERE Id = @step;
            """;
        command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@flow", instance);
        command.Parameters.AddWithValue("@route", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@json", routeJson);
        command.Parameters.AddWithValue("@step", step);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(2);
        return instance;
    }

    // A revision ManagerChanged of the instance, copied from its opening, with a message of its own (or the cause given).
    private static async Task RevisionAsync(TestDatabase database, TenantId tenant, Guid flow, int revision, Guid? cause = null)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRouteSnapshot (Id, TenantId, SubjectModule, SubjectType, SubjectId, FlowInstanceId, SubjectKind, ApprovalRouteId, RouteVersion,
                Revision, Cause, CauseMessageId, CauseEffectiveDate, RouteJson, RecordedAtUtc, ActorKind)
            SELECT NEWID(), TenantId, SubjectModule, SubjectType, SubjectId, FlowInstanceId, SubjectKind, ApprovalRouteId, RouteVersion, @revision, 'ManagerChanged',
                COALESCE(@cause, NEWID()), '2027-01-16', RouteJson, SYSUTCDATETIME(), 'System'
            FROM req.ApprovalRouteSnapshot WHERE FlowInstanceId = @flow AND Revision = 0;
            """;
        command.Parameters.AddWithValue("@cause", (object?)cause ?? DBNull.Value).SqlDbType = System.Data.SqlDbType.UniqueIdentifier;
        command.Parameters.AddWithValue("@flow", flow);
        command.Parameters.AddWithValue("@revision", revision);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    internal static async Task<List<Dictionary<string, object?>>> SnapshotsAsync(TestDatabase database, TenantId tenant, Guid flow)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM req.ApprovalRouteSnapshot WHERE FlowInstanceId = @flow ORDER BY Revision;";
        command.Parameters.AddWithValue("@flow", flow);
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<Dictionary<string, object?>> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, ordinal => reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal)));
        }

        return rows;
    }

    private static async Task<int> CountAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM req.ApprovalRouteSnapshot;";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    // The pending event under another id, available again (as the owner): the id a producer could have given it.
    private static async Task RenameAsync(TestDatabase database, Guid message, Guid id)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE outbox.OutboxMessage SET MessageId = @id, Attempts = 0, AvailableAtUtc = SYSUTCDATETIME(), LastError = NULL
            WHERE MessageId = @message AND ProcessedAtUtc IS NULL;
            """;
        command.Parameters.AddWithValue("@message", message);
        command.Parameters.AddWithValue("@id", id);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    // The outbox dispatched once over every message available, without asserting how each delivery ended.
    private static async Task DispatchAsync(TestDatabase database, FieldEncryptionTests.MutableClock clock)
    {
        await using var worker = ApprovalInboxTests.Worker(database, clock);
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }
    }

    // The message delivered again, as the outbox may after its inbox forgot it: its rows of outbox.InboxMessage go and it waits again (as the owner).
    private static async Task ForgetAsync(TestDatabase database, Guid message)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM outbox.InboxMessage WHERE MessageId = @message;
            UPDATE outbox.OutboxMessage SET ProcessedAtUtc = NULL WHERE MessageId = @message;
            """;
        command.Parameters.AddWithValue("@message", message);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBeGreaterThanOrEqualTo(2);
    }
}
