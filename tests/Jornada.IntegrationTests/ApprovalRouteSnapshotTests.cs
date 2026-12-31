using System.Net;
using System.Text.Json.Nodes;
using Jornada.DbMigrator;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The frozen route of a subject of the port (BLK-F2-004 part 4i-1; 06 ENT-ApprovalRouteSnapshot, RN-200): the table takes only the shapes of 06, is
/// append-only and stays in its tenant; and with the switch of 4i-1 on, <c>OpenApprovalV1</c> waits while the routes of the tenant are not ready on the
/// date of creation of the subject ("aprovisionamiento pendiente", never another date nor an invented route), then freezes the route of that date once and
/// opens its step with the instance and the revision; off, it opens the step as 19h does.
/// </summary>
public sealed class ApprovalRouteSnapshotTests(SqlServerFixture sql)
{
    // 09:00 of 15 January 2027 in Mexico City (the punches); 20:00 of that day (a correction in the gap); and noon of the 17th (a correction once ready).
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Later = Instant.FromUtc(2027, 1, 17, 18, 0);
    private static readonly LocalDate Workday = new(2027, 1, 15);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_200_the_table_takes_an_opening_and_the_causes_of_06_refuses_any_other_shape_and_a_step_refers_only_to_a_route_of_its_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var flow = Guid.CreateVersion7();
        var subject = Guid.CreateVersion7();
        var ofFlow = ("SubjectId", $"'{subject}'");
        var taken = new (string What, (string Column, string Value)[] Change)[]
        {
            ("the opening of an instance with its route", [("FlowInstanceId", $"'{flow}'"), ofFlow]),
            ("a resolution again of RN-205 with its message and date", [("FlowInstanceId", $"'{flow}'"), ofFlow, ("Revision", "1"), ("Cause", "'ManagerChanged'"), ("CauseMessageId", "NEWID()"), ("CauseEffectiveDate", "'2027-01-20'")]),
            ("a revision 0 of the backfill, without a route", [("Cause", "'Backfilled'"), ("ApprovalRouteId", "NULL"), ("RouteVersion", "NULL")]),
        };
        foreach (var (what, change) in taken)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf(change))).ShouldBe(1, what);
        }

        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a version without its route", [("RouteVersion", "NULL")]),
            ("a cause outside 06", [("Cause", "'Reopened'")]),
            ("an opening with the columns of a cause", [("CauseMessageId", "NEWID()"), ("CauseEffectiveDate", "'2027-01-20'")]),
            ("a route that is not a JSON object", [("RouteJson", "N'[]'")]),
            ("a person freezes nothing", [("ActorKind", "'User'"), ("ActorUserId", "NEWID()")]),
            ("a kind outside 06", [("SubjectKind", "'Expense'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf(change)))).Number.ShouldBe(547, why);
        }

        // Against the opening of flow (taken above) and a free revision, so FK_ApprovalRouteSnapshot_Opening holds and only the CHECK can refuse: a
        // ManagerChanged without its message would escape UQ_ApprovalRouteSnapshot_CauseMessage, and the same message of RN-205 could write two revisions.
        foreach (var (why, constraint, change) in new (string, string, (string Column, string Value)[])[]
        {
            ("a change of manager without its message", "CK_ApprovalRouteSnapshot_CauseColumns", [("FlowInstanceId", $"'{flow}'"), ofFlow, ("Revision", "5"), ("Cause", "'ManagerChanged'")]),
            ("a negative revision", "CK_ApprovalRouteSnapshot_Revision", [("FlowInstanceId", $"'{flow}'"), ofFlow, ("Revision", "-1")]),
        })
        {
            var refusal = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf(change)));
            refusal.Number.ShouldBe(547, why);
            refusal.Message.ShouldContain(constraint, Case.Sensitive, why);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{flow}'"), ofFlow])))).Number
            .ShouldBe(2627, "one row per instance and revision (UQ_ApprovalRouteSnapshot_TenantId_FlowInstanceId_Revision)");

        // The same message of RN-205 never makes two revisions of one instance: a second revision with the message of the first is refused by the filtered
        // unique index, which is the idempotency of the change of manager (4i-2).
        var message = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{flow}'"), ofFlow, ("Revision", "2"), ("Cause", "'ManagerChanged'"),
            ("CauseMessageId", $"'{message}'"), ("CauseEffectiveDate", "'2027-01-21'")]))).ShouldBe(1, "control: a second change of manager with its own message");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{flow}'"), ofFlow, ("Revision", "3"),
            ("Cause", "'ManagerChanged'"), ("CauseMessageId", $"'{message}'"), ("CauseEffectiveDate", "'2027-01-21'")])))).Number
            .ShouldBe(2601, "one revision per instance and message (UQ_ApprovalRouteSnapshot_CauseMessage)");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{flow}'"), ofFlow, ("Revision", "3"),
            ("Cause", "'ManagerChanged'"), ("CauseMessageId", $"'{message}'"), ("CauseEffectiveDate", "'2027-01-28'")])))).Number
            .ShouldBe(2601, "nor with another effective date: the message is the key, not the date");

        // The same message is the change of manager of every instance it reaches: another instance (of its own subject) takes it once as well.
        var another = Guid.CreateVersion7();
        var anotherSubject = ("SubjectId", $"'{Guid.CreateVersion7()}'");
        (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{another}'"), anotherSubject]))).ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{another}'"), anotherSubject, ("Revision", "1"), ("Cause", "'ManagerChanged'"),
            ("CauseMessageId", $"'{message}'"), ("CauseEffectiveDate", "'2027-01-21'")]))).ShouldBe(1, "the message of the other instance, in this one");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{another}'"), anotherSubject, ("Revision", "2"),
            ("Cause", "'ManagerChanged'"), ("CauseMessageId", $"'{message}'"), ("CauseEffectiveDate", "'2027-01-21'")])))).Number
            .ShouldBe(2601, "and once only in it too");

        // A step refers to a revision of its own tenant and subject, with both columns or neither.
        var step = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, Guid.CreateVersion7(), subject);
        (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE req.ApprovalStep SET FlowInstanceId = '{flow}', RouteRevision = 1 WHERE Id = '{step}';")).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE req.ApprovalStep SET RouteRevision = 7 WHERE Id = '{step}';")))
            .Number.ShouldBe(547, "a revision the instance does not have");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE req.ApprovalStep SET RouteRevision = NULL WHERE Id = '{step}';")))
            .Number.ShouldBe(547, "CK_ApprovalStep_FlowInstance: both or neither");
        var ofB = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantB, Guid.CreateVersion7(), subject);
        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, $"UPDATE req.ApprovalStep SET FlowInstanceId = '{flow}', RouteRevision = 0 WHERE Id = '{ofB}';")))
                .Number.ShouldBe(547, "the foreign key carries the tenant: a step of B never hangs from a route of A, even with the same subject id");
        }

        using var design = new RequestsDesignTimeFactory().CreateDbContext([]);
        var declared = design.Model.FindEntityType(typeof(ApprovalRouteSnapshotRecord)).ShouldNotBeNull().GetDeclaredTriggers().Select(static trigger => trigger.GetDatabaseName()!).ToList();
        (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'req.ApprovalRouteSnapshot') AND is_disabled = 0;")).ShouldBe(declared);
        declared.ShouldBe(["TR_ApprovalRouteSnapshot_AppendOnly"]);
        TableClassification.Embedded.Rules["req.ApprovalRouteSnapshot"].ShouldBe(new TableRule("req.ApprovalRouteSnapshot", TableClass.AppendOnly), "06 §5.1");
        TestDatabase.Classification.Rules["req.ApprovalRouteSnapshot"].ShouldBe(TableClassification.Embedded.Rules["req.ApprovalRouteSnapshot"]);
    }

    [Fact]
    public async Task SEC_002_RN_200_a_step_hangs_only_from_an_instance_of_its_very_subject_and_every_revision_of_an_instance_keeps_the_subject_of_its_opening()
    {
        // Recommendation of the authorized assistant (comment 8205878449): the tenant, the instance and the revision are not enough; the subject is part of
        // both references (FK_ApprovalStep_ApprovalRouteSnapshot and FK_ApprovalRouteSnapshot_Opening).
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var (ana, bruno) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var (anaSubject, brunoSubject) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var (anaFlow, brunoFlow) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{anaFlow}'"), ("SubjectId", $"'{anaSubject}'")]))).ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{brunoFlow}'"), ("SubjectId", $"'{brunoSubject}'")]))).ShouldBe(1);

        // Another revision of Ana's instance with Bruno's subject (or any other) is refused; with hers it is taken.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{anaFlow}'"),
            ("SubjectId", $"'{brunoSubject}'"), ("Revision", "1"), ("Cause", "'BackfilledReassignment'"), ("ApprovalRouteId", "NULL"), ("RouteVersion", "NULL")])))).Number
            .ShouldBe(547, "a revision of an instance with the subject of another instance of the tenant");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{anaFlow}'"),
            ("SubjectId", "NEWID()"), ("Revision", "1"), ("Cause", "'BackfilledReassignment'"), ("ApprovalRouteId", "NULL"), ("RouteVersion", "NULL")])))).Number
            .ShouldBe(547, "nor with a subject nobody has");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", "NEWID()"),
            ("SubjectId", $"'{anaSubject}'"), ("Revision", "1"), ("Cause", "'BackfilledReassignment'"), ("ApprovalRouteId", "NULL"), ("RouteVersion", "NULL")])))).Number
            .ShouldBe(547, "a revision without the opening of its instance");
        (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("FlowInstanceId", $"'{anaFlow}'"), ("SubjectId", $"'{anaSubject}'"), ("Revision", "1"),
            ("Cause", "'BackfilledReassignment'"), ("ApprovalRouteId", "NULL"), ("RouteVersion", "NULL")]))).ShouldBe(1, "control: the revision of her own subject");

        // Two workers of the tenant: each step hangs from the revisions of its own instance and never from those of the other, of the same tenant.
        var anaStep = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, ana, anaSubject);
        var brunoStep = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, bruno, brunoSubject);
        foreach (var (step, flow, revision, why) in new[]
        {
            (brunoStep, anaFlow, 0, "Bruno's step with the instance and revision of Ana's subject"),
            (brunoStep, anaFlow, 1, "nor with another revision of it"),
            (anaStep, brunoFlow, 0, "Ana's step with the instance of Bruno's subject"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Link(step, flow, revision)))).Number.ShouldBe(547, why);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Link(anaStep, anaFlow, 1))).ShouldBe(1, "control: Ana's step with her instance");
        (await AppendOnlyTests.ExecuteAsync(connection, Link(brunoStep, brunoFlow, 0))).ShouldBe(1, "control: Bruno's step with his");

        // The step keeps its subject: moving it to another subject while it names the instance is refused as well. A fresh subject, so the one
        // refusing is the foreign key and not a unique index of the steps of Bruno's subject (2601).
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE req.ApprovalStep SET SubjectId = NEWID() WHERE Id = '{anaStep}';")))
            .Number.ShouldBe(547, "a step that names an instance cannot take another subject");

        // Across tenants: a step of B with Ana's very subject id never hangs from the instance of A.
        var ofB = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantB, ana, anaSubject);
        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, Link(ofB, anaFlow, 0)))).Number.ShouldBe(547, "a step of B, a route of A");
        }

        static string Link(Guid step, Guid flow, int revision) =>
            $"UPDATE req.ApprovalStep SET FlowInstanceId = '{flow}', RouteRevision = {revision} WHERE Id = '{step}';";
    }

    [Fact]
    public async Task SEC_005_SEC_002_a_frozen_route_is_never_updated_nor_deleted_and_another_tenant_neither_writes_nor_sees_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, SnapshotOf())).ShouldBe(1, $"control: {role} freezes a route");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE req.ApprovalRouteSnapshot SET RouteVersion = 9;")))
                    .Number.ShouldBe(229, $"{role}: UPDATE is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM req.ApprovalRouteSnapshot;")))
                    .Number.ShouldBe(229, $"{role}: DELETE is denied");
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE req.ApprovalRouteSnapshot SET RouteVersion = 9;"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM req.ApprovalRouteSnapshot;"))).Number.ShouldBe(51000);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SnapshotOf([("TenantId", $"'{TestDatabase.TenantB.Value}'")])))).Number
            .ShouldBe(33504, "A does not write a frozen route of B");
        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, "SELECT COUNT(*) FROM req.ApprovalRouteSnapshot;")).ShouldBe(0, "B does not see the routes of A");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM req.ApprovalRouteSnapshot;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalRouteSnapshot WHERE RouteVersion = 1;")).ShouldBe(2, "both as they were written");
    }

    [Fact]
    public async Task RN_200_with_the_switch_on_the_opening_waits_for_the_routes_of_the_date_of_creation_then_freezes_that_route_once_and_off_opens_as_19h()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);
        var boss = await ManagerAsync(identity, admin, ana);

        // Bruno asks on the 15th in Mexico City; Ana on the 17th. Each request commits its OpenApprovalV1 with that instant.
        clock.Now = Evening;
        var (inGap, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));
        clock.Now = Later;
        var (ready, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        var logger = new FakeLogger<OpenApprovalConsumer>();
        await using var worker = Worker(identity.Database, clock, freeze: true, logger);

        // Nothing seeded: both wait (transient, 1917), nothing is written, and the messages are not processed.
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBe([(1, "System.InvalidOperationException"), (1, "System.InvalidOperationException")]);
        (await ApprovalInboxTests.CountAsync(identity.Database), await SnapshotsAsync(identity.Database)).ShouldBe((0, 0));
        Signals(logger).ShouldBe([(1917, LogLevel.Warning), (1917, LogLevel.Warning)]);

        // The series of the tenant start on the 16th (a gap since its creation on 28 February 2026): Bruno's date is still not covered, however late the
        // retry (1918, a gap a retry does not close), and Ana's is: her route is frozen and her step opened.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = worker.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<ApprovalRouteCatalog>().SeedDefaultsAsync(new LocalDate(2027, 1, 16), Token)).ShouldBe(12);
        }

        var route = (Guid)(await RowAsync(identity.Database, "SELECT Id FROM req.ApprovalRoute WHERE SubjectKind = @id;", "PunchCorrection"))["Id"]!;
        clock.Now = clock.Now.Plus(Duration.FromHours(1));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBe([(2, "System.InvalidOperationException")], "Bruno's, with the date of its creation");
        Signals(logger).Skip(2).ShouldBe([(1918, LogLevel.Error)]);
        logger.Collector.GetSnapshot().ShouldAllBe(static record => record.StructuredState!.All(static pair => pair.Key == "{OriginalFormat}"), "no subject, worker nor tenant (D26)");

        var snapshot = await RowAsync(identity.Database, "SELECT * FROM req.ApprovalRouteSnapshot WHERE SubjectId = @id;", ready);
        var flow = (Guid)snapshot["FlowInstanceId"]!;
        Pick(snapshot, "SubjectModule", "SubjectType", "SubjectKind", "ApprovalRouteId", "RouteVersion", "Revision", "Cause", "CauseMessageId", "CauseEffectiveDate", "ActorKind", "ActorUserId")
            .ShouldBe(["TimeTracking", "PunchCorrection", "PunchCorrection", route, 1, 0, "Opened", null, null, "System", null]);
        ((string)snapshot["RouteJson"]!).ShouldBe(
            $$$"""{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":null,"value":"direct_manager"},"assignee":"DirectManager","employeeId":"{{{boss:D}}}","userId":null}],"escalation":{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null},"optionalLevelsDeferred":true,"distinctApprovers":{"key":"Approval.require_distinct_approvers","valueId":null,"value":true,"provisional":false}}""",
            "part 4i-3a: require_distinct_approvers of Ana, placed that day, with its provenance (the default of the catalogue)");
        var step = await ApprovalInboxTests.StepAsync(identity.Database, ready);
        Pick(step, "SubjectEmployeeId", "Level", "AssigneeKind", "AssigneeEmployeeId", "Status", "DueAtUtc", "FlowInstanceId", "RouteRevision")
            .ShouldBe([ana, (byte)1, "DirectManager", boss, "Pending", new DateTime(2027, 1, 19, 18, 0, 0), flow, 0], "48 calendar hours, as 19h, until 4j");

        // The same command again, and once more in the outbox of tenant B, whose correction it is not: nothing more in A, nothing in B.
        await ApprovalInboxTests.SendAsync(worker, Open(ready, ana));
        await ApprovalInboxTests.SendAsync(worker, Open(ready, ana), TestDatabase.TenantB);
        await DispatchAsync(worker);
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((1, 1));
        var stillPending = await PendingAsync(identity.Database);
        stillPending.Count.ShouldBe(1, "the repeated commands of Ana (in A and in B) were processed, not failed: only Bruno's waits");
        stillPending.ShouldAllBe(static pending => pending.LastError == "System.InvalidOperationException");
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB), await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((0, 0));

        // The access of Ana delivers her frozen route, without the route; Bruno has none.
        (await AccessAsync(worker, ana)).ShouldBe([((Guid)snapshot["Id"]!).ToString("D")]);
        (await AccessAsync(worker, bruno)).ShouldBeEmpty();

        // Off (the default), Bruno's command opens his step as 19h does: HR of the scope (no manager), without an instance nor a frozen route.
        await using var nineteen = Worker(identity.Database, clock, freeze: false, new FakeLogger<OpenApprovalConsumer>());
        clock.Now = clock.Now.Plus(Duration.FromHours(1));
        await DispatchAsync(nineteen);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, inGap), "AssigneeKind", "DueAtUtc", "FlowInstanceId", "RouteRevision")
            .ShouldBe(["HrOfScope", new DateTime(2027, 1, 18, 2, 0, 0), null, null], "the date of the envelope, not of the delivery");
        (await SnapshotsAsync(identity.Database)).ShouldBe(1);

        // If a step of another worker ever named Ana's instance (her subject, so the keys take it), the access fails closed for both instead of delivering
        // Ana's frozen route to Bruno or leaving it out as if complete; and it says no id (recommendation of the authorized assistant, comment 8205878449).
        await StrayStepAsync(identity.Database, bruno, ready, flow);
        foreach (var titular in new[] { ana, bruno })
        {
            var refused = await Should.ThrowAsync<InvalidOperationException>(() => AccessAsync(worker, titular));
            refused.Message.ShouldContain("nothing of req.ApprovalRouteSnapshot is delivered");
            foreach (var id in new[] { flow, ready, ana, bruno, (Guid)snapshot["Id"]! })
            {
                refused.Message.ShouldNotContain(id.ToString("D"), Case.Insensitive);
            }
        }
    }

    internal static ServiceProvider Worker(TestDatabase database, FieldEncryptionTests.MutableClock clock, bool freeze, FakeLogger<OpenApprovalConsumer> logger) =>
        RiskSignalAdditionTests.Worker(database, clock, services =>
        {
            services.AddRequestsModule();
            services.AddRequestsWorker();
            services.Configure<ApprovalFlowOptions>(options => options.FreezeRoutes = freeze);
            services.AddSingleton<ILogger<OpenApprovalConsumer>>(logger);
        });

    internal static OpenApprovalV1 Open(Guid correction, Guid employee) => new(
        ApprovalSubjectModule.TimeTracking, ApprovalSubjectType.PunchCorrection, correction, EmployeeId.From(employee), ApprovalSubjectKind.PunchCorrection,
        UserId.From(Guid.CreateVersion7()), Workday, EffectiveTo: null);

    // A person hired and named direct manager of the worker from 2026 (D38).
    internal static async Task<Guid> ManagerAsync(IdentityServer identity, HttpClient admin, Guid employee)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        var manager = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user);
        var (assigned, body) = await ReviewPunchTests.PostAsync(
            admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = manager.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return manager;
    }

    // Every message that is due, whatever its outcome (a pending opening fails and waits for its next attempt).
    internal static async Task DispatchAsync(ServiceProvider worker)
    {
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }
    }

    // The OpenApprovalV1 not processed yet: their attempts and the type of their last error.
    internal static async Task<List<(int Attempts, string? LastError)>> PendingAsync(TestDatabase database) =>
        [.. (await EventsAsync(database)).Where(static message => message.Type == nameof(OpenApprovalV1) && message.ProcessedAtUtc is null)
            .Select(static message => ((int)message.Attempts, message.LastError))];

    private static List<(int Id, LogLevel Level)> Signals(FakeLogger<OpenApprovalConsumer> logger) =>
        [.. logger.Collector.GetSnapshot().Where(static record => record.Id.Id is 1917 or 1918).Select(static record => (record.Id.Id, record.Level))];

    internal static async Task<int> SnapshotsAsync(TestDatabase database, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        return await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalRouteSnapshot;");
    }

    // The ids the handler of req.ApprovalRouteSnapshot delivers for the worker, in tenant A, as the pipeline calls it.
    private static async Task<List<string>> AccessAsync(ServiceProvider worker, Guid employee)
    {
        await using var scope = worker.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Single(static handler => handler.Store.Name == "req.ApprovalRouteSnapshot");
        var records = new Records();
        await handler.DeliverAsync(new PersonalDataContext(TestDatabase.TenantA, Guid.CreateVersion7(), PersonalDataSubject.Of(EmployeeId.From(employee)), false, new NoHolds()), records, Token);
        return [.. records.Written.Select(static record => record.Id)];
    }

    // A cancelled step of another worker with the subject and the instance of someone else, written as the owner (a shape no writer makes).
    private static async Task StrayStepAsync(TestDatabase database, Guid employee, Guid subject, Guid flow)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind, Status,
                DueAtUtc, EscalationLevel, SummaryJson, FlowInstanceId, RouteRevision)
            VALUES (NEWID(), @tenant, 'TimeTracking', 'PunchCorrection', @subject, @employee, NEWID(), 1, 'HrOfScope', 'Cancelled', SYSUTCDATETIME(), 0, N'{}',
                @flow, 0);
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@subject", subject);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@flow", flow);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    internal static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    /// <summary>An insert of a frozen route of tenant A (from <c>@tenant</c>): the opening of a new instance, changed by <paramref name="overrides"/>.</summary>
    private static string SnapshotOf(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["SubjectModule"] = "'TimeTracking'",
            ["SubjectType"] = "'PunchCorrection'",
            ["SubjectId"] = "NEWID()",
            ["FlowInstanceId"] = "NEWID()",
            ["SubjectKind"] = "'PunchCorrection'",
            ["ApprovalRouteId"] = "NEWID()",
            ["RouteVersion"] = "1",
            ["Revision"] = "0",
            ["Cause"] = "'Opened'",
            ["CauseMessageId"] = "NULL",
            ["CauseEffectiveDate"] = "NULL",
            ["RouteJson"] = "N'{\"levels\":[]}'",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorUserId"] = "NULL",
            ["ActorKind"] = "'System'",
            ["OnBehalfOfUserId"] = "NULL",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO req.ApprovalRouteSnapshot ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<List<string>> NamesAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    /// <summary>What a handler writes to the package.</summary>
    private sealed class Records : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Written { get; } = [];

        public void Write(PersonalDataRecord record) => Written.Add(record);
    }

    /// <summary>No legal hold covers anyone.</summary>
    private sealed class NoHolds : ILegalHoldFilter
    {
        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken) =>
            ValueTask.FromResult(LegalHoldVerdict.NotHeld);
    }
}
