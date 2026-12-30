using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The backfill of the frozen routes of the flows of the port that 19h opened or reassigned (BLK-F2-004 part 4i-2b; 06 ENT-ApprovalStep, «Flujos en curso
/// al desplegar 4i», «Versiones mezcladas», «Reasignaciones de 19h» and «La ruta congelada se conserva»; 06 ENT-ApprovalRouteSnapshot) over SQL Server with
/// row-level security on: tenant by tenant, idempotent, never on its own, and failing closed on a shape it cannot resolve. The steps and the frozen routes
/// are given by SQL, as 19h and part 4i-1 leave them.
/// </summary>
public sealed class ApprovalRouteBackfillTests(SqlServerFixture sql)
{
    private const string Escalation = """{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""";

    private static readonly Guid Worker = Guid.Parse("0199c000-0000-7000-8000-0000000b0001");
    private static readonly Guid Boss = Guid.Parse("0199c000-0000-7000-8000-0000000b0002");
    private static readonly Guid Former = Guid.Parse("0199c000-0000-7000-8000-0000000b0003");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_205_the_backfill_opens_a_Backfilled_instance_and_reconstructs_a_reassignment_of_19h_per_tenant_and_a_second_run_changes_nothing()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true, withRequests: true);
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantB.Value, "Tenant B");
        var a = TestDatabase.TenantA;

        // Opened by 19h: a step reassigned by 19h (superseded, no instance) and its pending replacement for the boss.
        var opened19h = Guid.CreateVersion7();
        await StepAsync(database, a, opened19h, "Superseded", "DirectManager", Former);
        var pending19h = await StepAsync(database, a, opened19h, "Pending", "DirectManager", Boss);
        // A flow of 19h already decided, without a pending step: never touched.
        var decided = Guid.CreateVersion7();
        var decidedStep = await StepAsync(database, a, decided, "Approved", "DirectManager", Boss);
        // Opened by 4i with its revision 0, still pending: it has its instance.
        var opened4i = Guid.CreateVersion7();
        var flow4i = await OpeningAsync(database, a, opened4i, Route("DirectManager", Boss));
        var step4i = await StepAsync(database, a, opened4i, "Pending", "DirectManager", Boss, flow4i, 0);
        // Opened by 4i, then reassigned by 19h to HR: the superseded step keeps its revision 0, the replacement has no instance.
        var reassigned = Guid.CreateVersion7();
        var flowReassigned = await OpeningAsync(database, a, reassigned, Route("DirectManager", Former));
        await StepAsync(database, a, reassigned, "Superseded", "DirectManager", Former, flowReassigned, 0);
        var replacement = await StepAsync(database, a, reassigned, "Pending", "HrOfScope", null);
        // Tenant B: a pending step of 19h with the same subject id as the first one of A.
        var foreign = await StepAsync(database, TestDatabase.TenantB, opened19h, "Pending", "HrOfScope", null);

        // Off unless asked: the migrator without the flag writes nothing in any tenant.
        await Migration(enabled: false).ApplyAsync(database.ConnectionString, Token);
        (await SnapshotsAsync(database, a)).Count.ShouldBe(2, "only the two openings of 4i");
        (await SnapshotsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await StepAsync(database, a, pending19h))["FlowInstanceId"].ShouldBeNull();

        // Tenant A only.
        (await RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [a], Token)).ShouldBe((1, 1));
        var rows = await SnapshotsAsync(database, a);
        rows.Count.ShouldBe(4);

        // The flow of 19h: a new instance whose revision 0 is Backfilled, without a version of the route, built from its pending step alone.
        var backfilled = rows.Single(row => (Guid)row["SubjectId"]! == opened19h);
        Pick(backfilled, "Revision", "Cause", "ApprovalRouteId", "RouteVersion", "CauseMessageId", "CauseEffectiveDate", "SubjectModule", "SubjectType", "SubjectKind", "ActorKind", "ActorUserId")
            .ShouldBe([0, "Backfilled", null, null, null, null, "TimeTracking", "PunchCorrection", "PunchCorrection", "System", null]);
        backfilled["RouteJson"].ShouldBe($$"""{"levels":[{"level":1,"assignee":"DirectManager","employeeId":"{{Boss:D}}","userId":null}],"backfilled":true}""");
        var flow19h = (Guid)backfilled["FlowInstanceId"]!;
        Pick(await StepAsync(database, a, pending19h), "Status", "FlowInstanceId", "RouteRevision", "AssigneeEmployeeId").ShouldBe(["Pending", flow19h, 0, Boss]);
        var superseded19h = (await StepsAsync(database, a, opened19h)).Single(static step => (string)step["Status"]! == "Superseded");
        Pick(superseded19h, "FlowInstanceId", "RouteRevision").ShouldBe([null, null], "a step already superseded is never touched");

        // The reassignment of 19h: the next revision of its instance, BackfilledReassignment, with no cause, the same version of the route and the route
        // copied whole with only the approver of the level changed, marked as reconstructed.
        var opening = rows.Single(row => (Guid)row["FlowInstanceId"]! == flowReassigned && (int)row["Revision"]! == 0);
        var reconstructed = rows.Single(row => (Guid)row["FlowInstanceId"]! == flowReassigned && (int)row["Revision"]! == 1);
        Pick(reconstructed, "Cause", "CauseMessageId", "CauseEffectiveDate", "SubjectId", "ActorKind").ShouldBe(["BackfilledReassignment", null, null, reassigned, "System"]);
        Pick(reconstructed, "ApprovalRouteId", "RouteVersion").ShouldBe(Pick(opening, "ApprovalRouteId", "RouteVersion"));
        reconstructed["RouteJson"].ShouldBe(Route("HrOfScope", null, reconstructedMark: true));
        Pick(await StepAsync(database, a, replacement), "Status", "FlowInstanceId", "RouteRevision").ShouldBe(["Pending", flowReassigned, 1]);

        // What already had its instance, or has no pending step, is not touched; tenant B is not read.
        Pick(await StepAsync(database, a, step4i), "FlowInstanceId", "RouteRevision").ShouldBe([flow4i, 0]);
        Pick(await StepAsync(database, a, decidedStep), "Status", "FlowInstanceId", "RouteRevision").ShouldBe(["Approved", null, null]);
        rows.ShouldNotContain(row => (Guid)row["SubjectId"]! == decided);
        (await SnapshotsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await StepAsync(database, TestDatabase.TenantB, foreign))["FlowInstanceId"].ShouldBeNull();

        // 19h reassigns the backfilled step to HR meanwhile (versions still mixed): supersedes it and opens its replacement without an instance.
        await ExecuteAsync(database, a, $"UPDATE req.ApprovalStep SET Status = 'Superseded' WHERE Id = '{pending19h}';");
        var later = await StepAsync(database, a, opened19h, "Pending", "HrOfScope", null);
        var versions = await RowVersionsAsync(database, a);

        // The next run, both tenants, through the migrator with the flag: the revision 1 of the backfilled instance keeps no version of the route nor a rule
        // of escalation (its revision 0 had none), and tenant B gets its own instance.
        await Migration(enabled: true).ApplyAsync(database.ConnectionString, Token);
        rows = await SnapshotsAsync(database, a);
        rows.Count.ShouldBe(5);
        var next = rows.Single(row => (Guid)row["FlowInstanceId"]! == flow19h && (int)row["Revision"]! == 1);
        Pick(next, "Cause", "ApprovalRouteId", "RouteVersion", "CauseMessageId").ShouldBe(["BackfilledReassignment", null, null, null]);
        next["RouteJson"].ShouldBe("""{"levels":[{"level":1,"assignee":"HrOfScope","employeeId":null,"userId":null}],"backfilled":true,"reconstructed":true}""");
        Pick(await StepAsync(database, a, later), "FlowInstanceId", "RouteRevision").ShouldBe([flow19h, 1]);
        var other = (await SnapshotsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        Pick(other, "SubjectId", "Revision", "Cause").ShouldBe([opened19h, 0, "Backfilled"]);
        other["FlowInstanceId"].ShouldNotBe(flow19h);
        Pick(await StepAsync(database, TestDatabase.TenantB, foreign), "FlowInstanceId", "RouteRevision").ShouldBe([other["FlowInstanceId"], 0]);
        (await RowVersionsAsync(database, a)).Where(pair => pair.Key != later).ShouldBe(versions.Where(pair => pair.Key != later), "only the step it linked changed");

        // Again: nothing is pending, nothing is written, no step changes.
        versions = await RowVersionsAsync(database, a);
        (await RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [a, TestDatabase.TenantB], Token)).ShouldBe((0, 0));
        (await SnapshotsAsync(database, a)).Count.ShouldBe(5);
        (await SnapshotsAsync(database, TestDatabase.TenantB)).Count.ShouldBe(1);
        (await RowVersionsAsync(database, a)).ShouldBe(versions);
    }

    [Fact]
    public async Task RN_205_a_shape_the_backfill_cannot_resolve_fails_closed_without_writing_and_the_same_subject_resolves_once_it_fits()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true, withRequests: true);
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantB.Value, "Tenant B");

        // Tenant A: an opening without a version of the route that is not Backfilled (06: "4i valida que una fila con nulos pertenece a una instancia
        // Backfilled"), with a replacement of 19h to copy it into.
        var a = TestDatabase.TenantA;
        var forged = Guid.CreateVersion7();
        var forgedFlow = await OpeningAsync(database, a, forged, Route("DirectManager", Former), withRoute: false);
        await StepAsync(database, a, forged, "Superseded", "DirectManager", Former, forgedFlow, 0);
        var forgedStep = await StepAsync(database, a, forged, "Pending", "HrOfScope", null);
        var refused = await Should.ThrowAsync<InvalidOperationException>(() => RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [a], Token));
        refused.Message.ShouldNotContain(forgedFlow.ToString(), Case.Insensitive, "no id in the message");
        (await SnapshotsAsync(database, a)).Count.ShouldBe(1, "only the forged opening");
        (await StepAsync(database, a, forgedStep))["FlowInstanceId"].ShouldBeNull();

        // Tenant B: a replacement of 19h at a level its frozen route does not have.
        var b = TestDatabase.TenantB;
        var subject = Guid.CreateVersion7();
        var flow = await OpeningAsync(database, b, subject, Route("DirectManager", Former));
        await StepAsync(database, b, subject, "Superseded", "DirectManager", Former, flow, 0);
        var step = await StepAsync(database, b, subject, "Pending", "HrOfScope", null, level: 2);
        await Should.ThrowAsync<ArgumentException>(() => RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [b], Token));
        (await SnapshotsAsync(database, b)).Count.ShouldBe(1, "the transaction of the subject rolls back");
        Pick(await StepAsync(database, b, step), "FlowInstanceId", "RouteRevision").ShouldBe([null, null]);

        // Positive control of the same subject: at the level of its route, it resolves.
        await ExecuteAsync(database, b, $"UPDATE req.ApprovalStep SET Level = 1 WHERE Id = '{step}';");
        (await RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [b], Token)).ShouldBe((0, 1));
        Pick(await StepAsync(database, b, step), "FlowInstanceId", "RouteRevision").ShouldBe([flow, 1]);
    }

    [Fact]
    public async Task RN_205_a_subject_with_two_instances_fails_closed_without_choosing_one_and_writes_nothing()
    {
        // SUPUESTO 204 (review 5097134325): a reconstruction never picks one of two instances of a subject; the run stops before writing.
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true, withRequests: true);
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        var a = TestDatabase.TenantA;
        var subject = Guid.CreateVersion7();
        var first = await OpeningAsync(database, a, subject, Route("DirectManager", Former));
        var second = await OpeningAsync(database, a, subject, Route("DirectManager", Boss));
        await StepAsync(database, a, subject, "Superseded", "DirectManager", Former, first, 0);
        await StepAsync(database, a, subject, "Superseded", "DirectManager", Boss, second, 0);
        var step = await StepAsync(database, a, subject, "Pending", "HrOfScope", null);

        var refused = await Should.ThrowAsync<InvalidOperationException>(() => RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [a], Token));
        refused.Message.ShouldNotContain(subject.ToString(), Case.Insensitive, "no id in the message");
        (await SnapshotsAsync(database, a)).Count.ShouldBe(2, "only the two openings");
        Pick(await StepAsync(database, a, step), "FlowInstanceId", "RouteRevision").ShouldBe([null, null]);
    }

    [Fact]
    public async Task D56_a_reassignment_of_19h_whose_worker_is_not_the_holder_of_the_instance_fails_closed_and_the_same_worker_resolves()
    {
        // Recommendation 8219111722: the snapshot keeps no worker, so the backfill checks the steps that hang from the instance; a pending step of another
        // worker on the same subject and instance (an incoherent history) never gets a revision attributed.
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true, withRequests: true);
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        var a = TestDatabase.TenantA;
        var subject = Guid.CreateVersion7();
        var flow = await OpeningAsync(database, a, subject, Route("DirectManager", Former));
        await StepAsync(database, a, subject, "Superseded", "DirectManager", Former, flow, 0);
        var other = Guid.CreateVersion7();
        var step = await StepAsync(database, a, subject, "Pending", "HrOfScope", null, worker: other);

        var refused = await Should.ThrowAsync<InvalidOperationException>(() => RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [a], Token));
        refused.Message.ShouldNotContain(other.ToString(), Case.Insensitive, "no id in the message");
        (await SnapshotsAsync(database, a)).Count.ShouldBe(1, "only the opening");
        Pick(await StepAsync(database, a, step), "FlowInstanceId", "RouteRevision").ShouldBe([null, null]);

        // Positive control of the same shape: the pending step of the holder of the instance resolves to its revision 1.
        await ExecuteAsync(database, a, $"UPDATE req.ApprovalStep SET SubjectEmployeeId = '{Worker:D}' WHERE Id = '{step}';");
        (await RequestsModule.BackfillApprovalRoutesAsync(database.ConnectionString, [a], Token)).ShouldBe((0, 1));
        Pick(await StepAsync(database, a, step), "FlowInstanceId", "RouteRevision").ShouldBe([flow, 1]);
    }

    /// <summary>The canonical text of a frozen route of a correction of 4i-1 whose level 1 the key gives to the direct manager, resolved as given.</summary>
    private static string Route(string assignee, Guid? employee, bool reconstructedMark = false) =>
        $$$"""{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":null,"value":"direct_manager"},"assignee":"{{{assignee}}}","employeeId":{{{(employee is { } id ? $"\"{id:D}\"" : "null")}}},"userId":null}],"escalation":{{{Escalation}}},"optionalLevelsDeferred":true{{{(reconstructedMark ? ",\"reconstructed\":true" : "")}}}}""";

    private static ApprovalRouteBackfillMigration Migration(bool enabled) => new(
        new ConfigurationBuilder().AddInMemoryCollection([new KeyValuePair<string, string?>(ApprovalRouteBackfillMigration.Flag, enabled ? "true" : "false")]).Build(),
        NullLogger<ApprovalRouteBackfillMigration>.Instance);

    // A step of a correction of the worker, as 19h or part 4i-1 writes it; a decided one with who and when.
    private static async Task<Guid> StepAsync(
        TestDatabase database, TenantId tenant, Guid subject, string status, string kind, Guid? assignee, Guid? flow = null, int? revision = null, int level = 1,
        Guid? worker = null)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind,
                AssigneeEmployeeId, Status, DueAtUtc, EscalationLevel, DecidedByUserId, DecidedAtUtc, SummaryJson, FlowInstanceId, RouteRevision)
            VALUES (@id, @tenant, 'TimeTracking', 'PunchCorrection', @subject, @worker, @requester, @level, @kind, @assignee, @status, '2027-01-18T02:00:00', 0,
                CASE WHEN @status = 'Approved' THEN @requester END, CASE WHEN @status = 'Approved' THEN '2027-01-17T02:00:00' END, '{}', @flow, @revision);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@subject", subject);
        command.Parameters.AddWithValue("@worker", worker ?? Worker);
        command.Parameters.AddWithValue("@requester", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@level", (byte)level);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@assignee", (object?)assignee ?? DBNull.Value).SqlDbType = System.Data.SqlDbType.UniqueIdentifier;
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@flow", (object?)flow ?? DBNull.Value).SqlDbType = System.Data.SqlDbType.UniqueIdentifier;
        command.Parameters.AddWithValue("@revision", (object?)revision ?? DBNull.Value).SqlDbType = System.Data.SqlDbType.Int;
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return id;
    }

    // The revision 0 Opened of a new instance of the subject, as part 4i-1 writes it (without a version of the route: a forged shape).
    private static async Task<Guid> OpeningAsync(TestDatabase database, TenantId tenant, Guid subject, string routeJson, bool withRoute = true)
    {
        var flow = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRouteSnapshot (Id, TenantId, SubjectModule, SubjectType, SubjectId, FlowInstanceId, SubjectKind, ApprovalRouteId, RouteVersion,
                Revision, Cause, RouteJson, RecordedAtUtc, ActorKind)
            VALUES (NEWID(), @tenant, 'TimeTracking', 'PunchCorrection', @subject, @flow, 'PunchCorrection', @route, @version, 0, 'Opened', @json, SYSUTCDATETIME(), 'System');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@subject", subject);
        command.Parameters.AddWithValue("@flow", flow);
        command.Parameters.AddWithValue("@route", withRoute ? Guid.CreateVersion7() : DBNull.Value as object).SqlDbType = System.Data.SqlDbType.UniqueIdentifier;
        command.Parameters.AddWithValue("@version", withRoute ? 1 : DBNull.Value as object).SqlDbType = System.Data.SqlDbType.Int;
        command.Parameters.AddWithValue("@json", routeJson);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return flow;
    }

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string text)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task<Dictionary<string, object?>> StepAsync(TestDatabase database, TenantId tenant, Guid id) =>
        (await RowsAsync(database, tenant, "SELECT * FROM req.ApprovalStep WHERE Id = @id;", id)).ShouldHaveSingleItem();

    private static Task<List<Dictionary<string, object?>>> StepsAsync(TestDatabase database, TenantId tenant, Guid subject) =>
        RowsAsync(database, tenant, "SELECT * FROM req.ApprovalStep WHERE SubjectId = @id;", subject);

    private static Task<List<Dictionary<string, object?>>> SnapshotsAsync(TestDatabase database, TenantId tenant) =>
        RowsAsync(database, tenant, "SELECT * FROM req.ApprovalRouteSnapshot ORDER BY RecordedAtUtc, Revision;", null);

    private static async Task<Dictionary<Guid, string>> RowVersionsAsync(TestDatabase database, TenantId tenant) =>
        (await RowsAsync(database, tenant, "SELECT Id, RowVersion FROM req.ApprovalStep ORDER BY Id;", null))
            .ToDictionary(static row => (Guid)row["Id"]!, static row => Convert.ToHexString((byte[])row["RowVersion"]!));

    private static async Task<List<Dictionary<string, object?>>> RowsAsync(TestDatabase database, TenantId tenant, string text, Guid? id)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        if (id is { } value)
        {
            command.Parameters.AddWithValue("@id", value);
        }

        await using var reader = await command.ExecuteReaderAsync(Token);
        List<Dictionary<string, object?>> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, ordinal => reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal)));
        }

        return rows;
    }

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];
}
