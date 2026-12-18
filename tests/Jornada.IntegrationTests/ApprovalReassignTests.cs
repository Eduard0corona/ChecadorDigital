using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Contracts.Approvals;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reassignment of a pending step (BLK-F2-004 part 4d-2; 07 API-Approvals <c>POST /approvals/{stepId}/reassign</c>, A-4, RN-205): HR of the scope or
/// an administrator gives it to HR of the scope or to one user whose scope for deciding approvals reaches its worker (SEC-028), with a code of the reason.
/// The step is superseded and a new one of the same level waits for the new approver with its date of escalation; nobody decides it (D14), the module of
/// the subject hears nothing, and the audit log keeps ids and the code. The user named sees the step in their inbox as theirs and decides it.
/// </summary>
public sealed class ApprovalReassignTests(SqlServerFixture sql)
{
    // 09:00 in Mexico City, when the worker clocks in; 20:00 of that day, when the correction is asked for; noon of the next day, when it is reassigned.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Reassigned = Instant.FromUtc(2027, 1, 16, 18, 0);
    private static readonly Instant Decided = Instant.FromUtc(2027, 1, 16, 19, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_205_HR_gives_the_step_to_HR_of_the_scope_and_an_administrator_to_one_user_who_sees_it_in_their_inbox_and_decides_it()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (bossUser, boss, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        var (hrUser, _, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var (adminUser, _, admin) = await PersonAsync(identity, api, "TenantAdmin", "Tenant", scopeId: null);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, tag) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        var opened = await ApprovalInboxTests.StepAsync(identity.Database, correction);
        clock.Now = Reassigned;
        var events = (await EventsAsync(identity.Database)).Count;

        // HR of the scope gives the step of the manager to HR of the scope, with the etag of the inbox.
        var key = Guid.NewGuid();
        var (status, view, etag, replayed) = await ReassignAsync(hr, stepId, Hr("ApproverUnavailable"), key, tag);
        status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        replayed.ShouldBeNull();
        var steps = await ApprovalManagerChangeTests.StepsAsync(identity.Database, correction);
        steps.Count.ShouldBe(2, "the superseded step and the one that replaced it");
        var (old, first) = (steps[0], steps[1]);
        Pick(old, "Id", "Status", "AssigneeKind", "AssigneeEmployeeId", "UpdatedByUserId", "DecidedByUserId", "DecidedAtUtc", "DecisionPayloadJson")
            .ShouldBe([stepId, "Superseded", "DirectManager", boss, hrUser, null, null, null]);
        Pick(first, "Status", "AssigneeKind", "AssigneeEmployeeId", "AssigneeUserId", "DelegatedFromEmployeeId", "CreatedByUserId", "DecidedByUserId")
            .ShouldBe(["Pending", "HrOfScope", null, null, null, hrUser, null]);
        Pick(first, "SubjectModule", "SubjectType", "SubjectEmployeeId", "RequesterUserId", "Level", "DueAtUtc", "EscalationLevel", "SummaryJson")
            .ShouldBe(Pick(opened, "SubjectModule", "SubjectType", "SubjectEmployeeId", "RequesterUserId", "Level", "DueAtUtc", "EscalationLevel", "SummaryJson"));
        var firstId = (Guid)first["Id"]!;
        var firstTag = ApprovalDecisionTests.EntityTag((byte[])first["RowVersion"]!);
        JsonNode.DeepEquals(view, new JsonObject
        {
            ["stepId"] = firstId.ToString(),
            ["supersededStepId"] = stepId.ToString(),
            ["subjectType"] = "PunchCorrection",
            ["subjectId"] = correction.ToString(),
            ["level"] = 1,
            ["assignee"] = "HrOfScope",
            ["userId"] = null,
            ["status"] = "Pending",
            ["dueAt"] = Text((DateTime)opened["DueAtUtc"]!),
            ["reassignedAt"] = "2027-01-16T18:00:00.000Z",
            ["etag"] = firstTag,
        }).ShouldBeTrue(view.ToJsonString());
        etag.ShouldBe(firstTag);

        // The same key gives the same answer and nothing more (07 §1.4).
        var (again, repeated, _, replay) = await ReassignAsync(hr, stepId, Hr("ApproverUnavailable"), key, tag);
        again.ShouldBe(HttpStatusCode.OK, repeated.ToJsonString());
        replay.ShouldBe("true");
        JsonNode.DeepEquals(repeated, view).ShouldBeTrue(repeated.ToJsonString());
        (await ApprovalManagerChangeTests.StepsAsync(identity.Database, correction)).Count.ShouldBe(2);

        // D14: reassigning decides nothing; the correction still waits and its module hears nothing. The manager no longer has it; HR of the scope does.
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("PendingApproval");
        (await ApprovalInboxTests.ItemsAsync(manager)).ShouldBeEmpty();
        (await ApprovalInboxTests.ItemsAsync(hr)).ShouldBe([correction]);
        (await ApprovalDecisionTests.DecideAsync(manager, firstId, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.NotFound);

        // Audited by HR with the subject, the new step and the code of the reason; ids and codes only.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "ApprovalStepReassigned").ShouldHaveSingleItem();
        (entry.EntityType, entry.EntityId, entry.ActorKind, entry.ActorUserId, entry.Reason)
            .ShouldBe(("ApprovalStep", stepId.ToString("D"), "User", (Guid?)hrUser, "ApproverUnavailable"));
        var scope = JsonNode.Parse(entry.ScopeJson!)!.AsObject();
        scope.Select(static field => (field.Key, (string?)field.Value)).ShouldBe(
        [
            ("subjectType", "PunchCorrection"),
            ("subjectId", correction.ToString("D")),
            ("employeeId", employee.ToString("D")),
            ("replacementStepId", firstId.ToString("D")),
            ("cause", "Reassign"),
        ], ignoreOrder: true);
        Changes(entry).ShouldBe(
        [
            ("Status", "Pending", "Superseded"),
            ("AssigneeKind", "DirectManager", "HrOfScope"),
            ("AssigneeEmployeeId", boss.ToString("D"), null),
            ("AssigneeUserId", null, null),
        ]);

        // An administrator (whole tenant) gives it back to the manager by name, without If-Match: a step of one user (SpecificUser), whose team reaches the
        // worker (SEC-028), which waits for their user and their employee record and no longer for a manager of the worker.
        var (named200, namedView, namedTag, _) = await ReassignAsync(admin, firstId, User(bossUser, "WrongApprover"), Guid.NewGuid(), ifMatch: null);
        named200.ShouldBe(HttpStatusCode.OK, namedView.ToJsonString());
        steps = await ApprovalManagerChangeTests.StepsAsync(identity.Database, correction);
        steps.Count.ShouldBe(3);
        Pick(steps[1], "Id", "Status", "UpdatedByUserId").ShouldBe([firstId, "Superseded", adminUser]);
        var second = steps[2];
        var secondId = (Guid)second["Id"]!;
        Pick(second, "Status", "AssigneeKind", "AssigneeUserId", "AssigneeEmployeeId", "CreatedByUserId", "DueAtUtc")
            .ShouldBe(["Pending", "SpecificUser", bossUser, boss, adminUser, opened["DueAtUtc"]]);
        ((string?)namedView["stepId"], (string?)namedView["supersededStepId"], (string?)namedView["assignee"], (string?)namedView["userId"])
            .ShouldBe((secondId.ToString(), firstId.ToString(), "SpecificUser", bossUser.ToString()));
        namedTag.ShouldBe(ApprovalDecisionTests.EntityTag((byte[])second["RowVersion"]!));

        // Their inbox has it now, as theirs by name, and HR of the scope still sees it (A-4); they decide it with its etag.
        (await ApprovalInboxTests.ItemsAsync(manager)).ShouldBe([correction]);
        (await ApprovalInboxTests.ItemsAsync(hr)).ShouldBe([correction]);
        clock.Now = Decided;
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(manager, secondId, "approve", [], Guid.NewGuid(), namedTag);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        Pick((await ApprovalManagerChangeTests.StepsAsync(identity.Database, correction))[2], "Status", "DecidedByUserId").ShouldBe(["Approved", bossUser]);
        var published = (await EventsAsync(identity.Database)).Skip(events).ShouldHaveSingleItem();
        var approved = Read<ApprovalDecidedV1>(published);
        (approved.StepId, approved.Decision, approved.DecidedByUserId.Value).ShouldBe((secondId, ApprovalDecision.Approved, bossUser));

        var reassigned = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "ApprovalStepReassigned").ToList();
        reassigned.Select(static entry => (entry.EntityId, entry.ActorUserId, entry.Reason))
            .ShouldBe([(stepId.ToString("D"), (Guid?)hrUser, "ApproverUnavailable"), (firstId.ToString("D"), (Guid?)adminUser, "WrongApprover")]);
        Changes(reassigned[1]).ShouldBe(
        [
            ("Status", "Pending", "Superseded"),
            ("AssigneeKind", "HrOfScope", "SpecificUser"),
            ("AssigneeEmployeeId", null, boss.ToString("D")),
            ("AssigneeUserId", null, bossUser.ToString("D")),
        ]);
    }

    [Fact]
    public async Task RN_201_a_step_never_goes_to_its_worker_and_nobody_reassigns_a_step_about_themselves()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);

        // A person of HR who is also a worker of the tenant, with a step about their own record in their scope, and another person of HR of that site.
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        var own = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, person);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, own);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "HrGeneralist", "WorkSite", site);
        using var self = api.CreateClient(await TokenAsync(identity, person));
        var (colleague, _, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var subject = Guid.CreateVersion7();
        var mine = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, own, subject);

        // Nobody reassigns a step about themselves, also to a colleague who may decide it.
        var (status, problem, _, _) = await ReassignAsync(self, mine, User(colleague, "ApproverConflict"), Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.Forbidden, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ConflictOfInterest");

        // And it never goes to the worker it is about, although they decide approvals as HR of the site.
        (status, problem, _, _) = await ReassignAsync(hr, mine, User(person, "Other"), Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.Forbidden, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ConflictOfInterest");

        Pick((await ApprovalManagerChangeTests.StepsAsync(identity.Database, subject)).ShouldHaveSingleItem(), "Id", "Status", "AssigneeKind")
            .ShouldBe([mine, "Pending", "HrOfScope"]);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).ShouldNotContain(static entry => entry.Action == "ApprovalStepReassigned");
    }

    [Fact]
    public async Task RN_205_a_step_that_no_longer_waits_the_same_approver_and_a_person_who_does_not_decide_are_refused()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (employee, _) = await WorkerAsync(identity, api);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        var (_, _, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var (decider, _, _) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var subject = Guid.CreateVersion7();
        var step = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, employee, subject);

        // The body: HR of the scope or one user, and a code of the catalog; never free text, nor a member 07 does not have.
        foreach (var (body, field) in new (JsonObject, string)[]
        {
            (new JsonObject { ["assignee"] = "SpecificUser", ["reasonCode"] = "Other" }, "userId"),
            (new JsonObject { ["assignee"] = "HrOfScope", ["userId"] = decider.ToString(), ["reasonCode"] = "Other" }, "userId"),
            (new JsonObject { ["assignee"] = "DirectManager", ["reasonCode"] = "Other" }, "assignee"),
            (new JsonObject { ["assignee"] = "HrOfScope" }, "reasonCode"),
            (new JsonObject { ["assignee"] = "HrOfScope", ["reasonCode"] = "El jefe está de vacaciones" }, "reasonCode"),
        })
        {
            var (refused, problem, _, _) = await ReassignAsync(hr, step, body, Guid.NewGuid(), ifMatch: null);
            refused.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
        }

        var withReason = new JsonObject { ["assignee"] = "HrOfScope", ["reasonCode"] = "Other", ["reason"] = "Texto libre" };
        (await ReassignAsync(hr, step, withReason, Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.BadRequest, "an unknown member is refused");
        (await ReassignAsync(hr, step, User(decider, "Other"), key: null, ifMatch: null)).Status.ShouldBe((HttpStatusCode)428);

        // HR of the scope to HR of the scope moves nothing; a user who is not an active member of the tenant does not exist here; a member without
        // Approval.Decide (the worker of another record, or a member without roles) would never see it, and HR of another work site decides approvals,
        // but not of this worker (SEC-028: their scope does not reach them).
        await RefusedAsync(hr, step, Hr("WrongApprover"), HttpStatusCode.Conflict, "InvalidStateTransition");
        await RefusedAsync(hr, step, User(Guid.NewGuid(), "Other"), HttpStatusCode.NotFound, "NotFound");
        var foreigner = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(foreigner, TestDatabase.TenantB.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantB.Value, foreigner, "HrGeneralist", "Tenant", null);
        await RefusedAsync(hr, step, User(foreigner, "Other"), HttpStatusCode.NotFound, "NotFound");
        var otherWorker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(otherWorker, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, otherWorker, "Employee", "Self");
        await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, otherWorker);
        await RefusedAsync(hr, step, User(otherWorker, "Other"), HttpStatusCode.Conflict, "InvalidStateTransition");
        var bare = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(bare, TestDatabase.TenantA.Value);
        await RefusedAsync(hr, step, User(bare, "Other"), HttpStatusCode.Conflict, "InvalidStateTransition");
        var (outsider, _, _) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid(), hired: true);
        await RefusedAsync(hr, step, User(outsider, "Other"), HttpStatusCode.Conflict, "InvalidStateTransition");

        // An etag that is no longer the version of the step: 412.
        await RefusedAsync(hr, step, User(decider, "Other"), HttpStatusCode.PreconditionFailed, "ConcurrencyConflict", "\"AAAAAAAAAAA\"");
        (await ApprovalManagerChangeTests.StepsAsync(identity.Database, subject)).ShouldHaveSingleItem()["Status"].ShouldBe("Pending");

        // Reassigned once: the superseded step no longer waits, and the new one already waits for that user; a step decided or cancelled no longer
        // waits either (D14: reassigning never decides, and only a pending step moves).
        var (moved, view, _, _) = await ReassignAsync(hr, step, User(decider, "Other"), Guid.NewGuid(), ifMatch: null);
        moved.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        await RefusedAsync(hr, step, Hr("Other"), HttpStatusCode.Conflict, "InvalidStateTransition");
        await RefusedAsync(hr, Guid.Parse((string)view["stepId"]!), User(decider, "Other"), HttpStatusCode.Conflict, "InvalidStateTransition");
        foreach (var (set, closedStatus) in new[]
        {
            ("Status = 'Approved', DecidedByUserId = @user, DecidedAtUtc = SYSUTCDATETIME()", "Approved"),
            ("Status = 'Cancelled'", "Cancelled"),
        })
        {
            var other = Guid.CreateVersion7();
            var closed = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, employee, other);
            await CloseAsync(identity.Database, closed, set, decider);
            await RefusedAsync(hr, closed, User(decider, "Other"), HttpStatusCode.Conflict, "InvalidStateTransition");
            (await ApprovalManagerChangeTests.StepsAsync(identity.Database, other)).ShouldHaveSingleItem()["Status"].ShouldBe(closedStatus);
        }

        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static entry => entry.Action == "ApprovalStepReassigned").ShouldBe(1);
    }

    [Fact]
    public async Task RN_203_a_decision_that_lands_while_a_reassignment_waits_to_save_wins_and_the_reassignment_answers_409_and_writes_nothing()
    {
        // With row versions for READ COMMITTED, as in Azure SQL Database (05 §11.3): the read of the step does not wait for the uncommitted decision.
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var (employee, _) = await WorkerAsync(identity, api);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        var (_, _, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var (decider, _, _) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var subject = Guid.CreateVersion7();
        var step = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, employee, subject);
        var tag = ApprovalDecisionTests.EntityTag((byte[])(await ApprovalManagerChangeTests.StepsAsync(identity.Database, subject)).ShouldHaveSingleItem()["RowVersion"]!);

        // SUPUESTO 95: a decision, which does not take the lock of the subject, holds the row of the step, uncommitted. The reassignment reads the pending
        // version (RCSI), passes its checks and If-Match, and waits to supersede it. The decision commits: the reassignment finds no row of the version it
        // read, and the first one wins (RN-203). Nothing of the reassignment stays: no superseded step, no new one, no entry in the audit log.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        var transaction = (SqlTransaction)await holder.BeginTransactionAsync(Token);
        await using (transaction)
        {
            await using (var decide = holder.CreateCommand())
            {
                decide.Transaction = transaction;
                decide.CommandText = "UPDATE req.ApprovalStep SET Status = 'Approved', DecidedByUserId = @user, DecidedAtUtc = SYSUTCDATETIME() WHERE Id = @id;";
                decide.Parameters.AddWithValue("@id", step);
                decide.Parameters.AddWithValue("@user", decider);
                (await decide.ExecuteNonQueryAsync(Token)).ShouldBe(1);
            }

            var reassigning = ReassignAsync(hr, step, User(decider, "Other"), Guid.NewGuid(), tag);
            await RequestEndpointsTests.WaitUntilBlockedAsync(identity.Database, holder, reassigning);
            await transaction.CommitAsync(Token);
            var (status, problem, _, _) = await reassigning;
            (status, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"), problem.ToJsonString());
        }

        var steps = await ApprovalManagerChangeTests.StepsAsync(identity.Database, subject);
        Pick(steps.ShouldHaveSingleItem(), "Id", "Status", "DecidedByUserId").ShouldBe([step, "Approved", decider], "the decision stands and nothing replaces it");
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).ShouldNotContain(static entry => entry.Action == "ApprovalStepReassigned");
    }

    [Fact]
    public async Task SEC_028_a_step_out_of_the_scope_or_of_another_tenant_is_not_found_and_without_the_permission_it_is_forbidden()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (employee, worker) = await WorkerAsync(identity, api);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        var (_, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        var (_, _, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var (_, _, elsewhere) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        var (_, _, admin) = await PersonAsync(identity, api, "TenantAdmin", "Tenant", scopeId: null);
        var subject = Guid.CreateVersion7();
        var step = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, employee, subject);

        // SEC-028: HR of another work site, a step that does not exist and a step of tenant B (a forged row about the same worker): 404, the same answer.
        await RefusedAsync(elsewhere, step, Hr("Other"), HttpStatusCode.NotFound, "NotFound");
        await RefusedAsync(hr, Guid.NewGuid(), Hr("Other"), HttpStatusCode.NotFound, "NotFound");
        var foreign = await ApprovalManagerChangeTests.ForeignStepAsync(identity.Database, employee);
        var (target, _, _) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        await RefusedAsync(hr, foreign, User(target, "Other"), HttpStatusCode.NotFound, "NotFound");
        await RefusedAsync(admin, foreign, User(target, "Other"), HttpStatusCode.NotFound, "NotFound");
        (await ApprovalManagerChangeTests.ForeignStepsAsync(identity.Database, foreign)).ShouldBe([("Pending", "HrOfScope")], "the other tenant is never touched");

        // Without Approval.Reassign (the manager decides, never reassigns; the worker): 403.
        await RefusedAsync(manager, step, Hr("Other"), HttpStatusCode.Forbidden, "Forbidden");
        await RefusedAsync(worker, step, Hr("Other"), HttpStatusCode.Forbidden, "Forbidden");
        (await ApprovalManagerChangeTests.StepsAsync(identity.Database, subject)).ShouldHaveSingleItem()["Status"].ShouldBe("Pending");

        // The administrator reaches the whole tenant (A).
        var (status, view, _, _) = await ReassignAsync(admin, step, User(target, "ApproverUnavailable"), Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantB)).ShouldNotContain(static entry => entry.Action == "ApprovalStepReassigned");
    }

    private static JsonObject Hr(string reasonCode) => new() { ["assignee"] = "HrOfScope", ["reasonCode"] = reasonCode };

    private static JsonObject User(Guid user, string reasonCode) => new() { ["assignee"] = "SpecificUser", ["userId"] = user.ToString(), ["reasonCode"] = reasonCode };

    private static string Text(DateTime utc) => utc.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'", CultureInfo.InvariantCulture);

    private static List<(string? Field, string? Before, string? After)> Changes(AuditLogRows.AuditRow entry) =>
        [.. JsonNode.Parse(entry.ChangesJson!)!.AsArray().Select(static change => ((string?)change!["field"], (string?)change["before"], (string?)change["after"]))];

    // A person of tenant A with a role, their employee record when hired, and a client with their token.
    private static async Task<(Guid User, Guid? Employee, HttpClient Client)> PersonAsync(
        IdentityServer identity, ApiServer api, string role, string scope, Guid? scopeId, bool hired = false)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        Guid? employee = hired ? await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user) : null;
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, role, scope, scopeId);
        return (user, employee, api.CreateClient(await TokenAsync(identity, user)));
    }

    private static async Task CloseAsync(TestDatabase database, Guid step, string set, Guid user)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = $"UPDATE req.ApprovalStep SET {set} WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", step);
        command.Parameters.AddWithValue("@user", user);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task RefusedAsync(HttpClient client, Guid step, JsonObject body, HttpStatusCode expected, string code, string? ifMatch = null)
    {
        var (status, problem, _, _) = await ReassignAsync(client, step, body, Guid.NewGuid(), ifMatch);
        status.ShouldBe(expected, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe(code, problem.ToJsonString());
    }

    internal static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Replayed)> ReassignAsync(
        HttpClient client, Guid step, JsonObject body, Guid? key, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/approvals/{step}/reassign", UriKind.Relative))
        {
            Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        };
        if (key is { } idempotency)
        {
            request.Headers.Add("Idempotency-Key", idempotency.ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (
            response.StatusCode,
            text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(),
            response.Headers.ETag?.ToString(),
            response.Headers.TryGetValues("Idempotent-Replayed", out var replayed) ? string.Join(',', replayed) : null);
    }

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];
}
