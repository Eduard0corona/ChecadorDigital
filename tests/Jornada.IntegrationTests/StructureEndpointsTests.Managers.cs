using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The direct manager of a worker through the API (BLK-F1-002 part 2e-1; RF-ADM-009, O-5, D38): one at a time with history, never in a cycle, its
/// closure follows the open assignments, and a termination ends the managers of the worker and of their reports.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    // Today for these tests: 3-dec-2026 at noon in Mexico City, so "today or before" never depends on the day the suite runs.
    private protected static readonly Instant ManagersToday = Instant.FromUtc(2026, 12, 3, 18, 0);
}

public sealed partial class StructureEndpointsManagersTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_009_CA1_a_manager_below_the_worker_in_the_chain_is_refused_as_a_cycle()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        var dario = await WorkerIdAsync(hr, Named(Worker("E-004", alfa, centro, kioskOnly: true), "Darío", "Luna"));

        // The shape: a manager and a first day.
        var (invalid, problem, _) = await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), new JsonObject { ["validFrom"] = "1-mar" });
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["managerEmployeeId", "validFrom"], ignoreOrder: true);

        var (assigned, view, _) = await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-03-01"));
        assigned.ShouldBe(HttpStatusCode.Created, view.ToJsonString());
        ((string?)view["managerEmployeeId"]).ShouldBe(bruno);
        ((string?)view["managerDisplayName"]).ShouldBe("Bruno Arias");
        ((string?)view["validFrom"]).ShouldBe("2026-03-01");
        view["validTo"].ShouldBeNull();

        // CA1: B is the manager of A, so A is never the manager of B; nor of whom is above B, at any depth; nor of themselves.
        await ShouldBeCycleAsync(hr, bruno, ana, "2026-04-01");
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(bruno), Manager(carla, "2026-04-01"))).Status.ShouldBe(HttpStatusCode.Created);
        await ShouldBeCycleAsync(hr, carla, ana, "2026-05-01");
        await ShouldBeCycleAsync(hr, ana, ana, "2026-05-01");
        (await ClosureAsync(identity.Database)).ShouldBe([(bruno, ana, 1), (carla, ana, 2), (carla, bruno, 1)], ignoreOrder: true);

        // A worker who moves takes their branch with them, and leaves the chain they were in: the cycle that was one is not one any more.
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(dario), Manager(ana, "2026-05-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(carla, "2026-06-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await ClosureAsync(identity.Database)).ShouldBe(
            [(carla, ana, 1), (carla, bruno, 1), (ana, dario, 1), (carla, dario, 2)], ignoreOrder: true);
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-07-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await ClosureAsync(identity.Database)).ShouldBe(
            [(carla, ana, 1), (ana, bruno, 1), (carla, bruno, 2), (ana, dario, 1), (carla, dario, 2)], ignoreOrder: true);
        await ShouldBeCycleAsync(hr, ana, bruno, "2026-08-01");
    }

    [Fact]
    public async Task TST_085_D38_a_worker_has_one_direct_manager_at_a_time_and_a_change_keeps_the_history()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        var dario = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));
        var elena = await WorkerIdAsync(hr, HiredOn(Worker("E-005", alfa, centro, kioskOnly: true), "2026-09-01"));
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);

        // A second manager whose validity overlaps the one in force is refused: before or on its first day, or the same manager again.
        await ShouldConflictAsync(hr, ana, dario, "2026-02-15", "EffectiveDateConflict");
        await ShouldConflictAsync(hr, ana, dario, "2026-03-01", "EffectiveDateConflict");
        await ShouldConflictAsync(hr, ana, bruno, "2026-06-01", "InvalidStateTransition");

        // The day: today or before (a later one would give the closure to the new manager before their day), and a day both work.
        await ShouldConflictAsync(hr, ana, carla, "2026-12-04", "EffectiveDateConflict");
        await ShouldConflictAsync(hr, dario, carla, "2026-01-04", "EffectiveDateConflict");
        await ShouldConflictAsync(hr, ana, elena, "2026-08-31", "EffectiveDateConflict");

        // A change closes the one in force the day before its first day and keeps it in the history.
        var (changed, view, _) = await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(carla, "2026-12-03"));
        changed.ShouldBe(HttpStatusCode.Created, view.ToJsonString());
        var (read, history, _) = await SendAsync(hr, HttpMethod.Get, ManagerOf(ana));
        read.ShouldBe(HttpStatusCode.OK, history.ToJsonString());
        Managers(history).ShouldBe([(bruno, "Bruno Arias", "2026-03-01", "2026-12-03"), (carla, "Carla Mena", "2026-12-03", null)]);
        (await ClosureAsync(identity.Database)).ShouldBe([(carla, ana, 1)]);
        (await SendAsync(hr, HttpMethod.Get, ManagerOf(bruno))).Body["items"]!.AsArray().ShouldBeEmpty("whom nobody assigned a manager goes to human resources");

        // The filtered unique key is the second barrier: the database itself refuses a second open assignment of the worker.
        var duplicate = await Should.ThrowAsync<SqlException>(() => InsertOpenManagerAsync(identity.Database, ana, dario, "2026-12-03"));
        duplicate.Number.ShouldBeOneOf(2601, 2627);

        // What does not exist is 404; reading the managers needs Organization.Manage, as the workers.
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(Guid.CreateVersion7().ToString()), Manager(carla, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(dario), Manager(Guid.CreateVersion7().ToString(), "2026-12-01"))).Status
            .ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Get, ManagerOf(Guid.CreateVersion7().ToString()))).Status.ShouldBe(HttpStatusCode.NotFound);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        (await SendAsync(auditor, HttpMethod.Get, ManagerOf(ana))).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RN_205_a_change_of_manager_publishes_the_worker_and_its_first_day_and_a_refused_one_publishes_nothing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);

        // The same manager, a day before the one in force and a later day are refused, and publish nothing.
        await ShouldConflictAsync(hr, ana, bruno, "2026-06-01", "InvalidStateTransition");
        await ShouldConflictAsync(hr, ana, carla, "2026-02-15", "EffectiveDateConflict");
        await ShouldConflictAsync(hr, ana, carla, "2026-12-04", "EffectiveDateConflict");
        await ShouldBeCycleAsync(hr, ana, ana, "2026-12-01");
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(carla, "2026-12-03"))).Status.ShouldBe(HttpStatusCode.Created);

        // Each change, in its transaction: the worker, the first day and the name of the field, never the manager or a name (07 §5.2, 05 §3.5).
        var events = await ManagerEventsAsync(identity.Database);
        events.Select(static message => message.TenantId).ShouldBe([TenantA, TenantA]);
        var payloads = events.Select(static message => JsonNode.Parse(message.PayloadJson)!.AsObject()).ToList();
        payloads.Select(static payload => ((string?)payload["employeeId"], (string?)payload["effectiveDate"])).ShouldBe([(ana, "2026-03-01"), (ana, "2026-12-03")]);
        payloads.Select(static payload => string.Join(",", payload.Select(static field => field.Key))).ShouldAllBe(static keys => keys == "employeeId,effectiveDate,changedFields");
        payloads.Select(static payload => payload["changedFields"]!.ToJsonString()).ShouldAllBe(static fields => fields == "[0]", "ManagerEmployeeId");
        string.Concat(events.Select(static message => message.PayloadJson)).ShouldNotContain(bruno);
        string.Concat(events.Select(static message => message.PayloadJson)).ShouldNotContain(carla);
    }

    [Fact]
    public async Task RF_ADM_009_two_changes_at_once_never_close_a_cycle()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));

        // A under B and B under A, each checked before the other committed, would close a cycle: the lock of the chain puts one after the other.
        var answers = await Task.WhenAll(
            SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-06-01")),
            SendAsync(hr, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-06-01")));
        answers.Select(static answer => answer.Status).ShouldBe([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity], ignoreOrder: true);
        answers.Single(static answer => answer.Status == HttpStatusCode.UnprocessableEntity).Body["code"]!.GetValue<string>().ShouldBe("ManagerCycleDetected");
        (await ClosureAsync(identity.Database)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_015_D38_a_termination_ends_the_managers_of_the_worker_and_of_their_reports()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, centro, kioskOnly: true));
        var dario = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));
        var elena = await WorkerIdAsync(hr, Worker("E-005", alfa, centro, kioskOnly: true));
        var fausto = await WorkerIdAsync(hr, Worker("E-006", alfa, centro, kioskOnly: true));
        foreach (var (worker, manager, from) in new[]
        {
            (ana, bruno, "2026-03-01"), (dario, ana, "2026-04-01"), (carla, ana, "2026-05-01"), (carla, bruno, "2026-11-20"),
            (elena, ana, "2026-11-15"), (fausto, ana, "2026-11-16"),
        })
        {
            (await SendAsync(hr, HttpMethod.Post, ManagerOf(worker), Manager(manager, from))).Status.ShouldBe(HttpStatusCode.Created);
        }

        // Ana's last day is 15-nov: her manager, and her reports with her, end on the 16th; one that starts on her last day keeps it, one that starts
        // the day after never applied; an assignment that already ended later is cut to the 16th too. Her reports go to human resources.
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/terminate", Termination("2026-11-15"))).Status.ShouldBe(HttpStatusCode.OK);
        (await AssignmentsAsync(identity.Database)).ShouldBe(
            [
                (ana, bruno, "2026-03-01", "2026-11-16"), (dario, ana, "2026-04-01", "2026-11-16"), (carla, ana, "2026-05-01", "2026-11-16"),
                (elena, ana, "2026-11-15", "2026-11-16"), (carla, bruno, "2026-11-20", null),
            ],
            ignoreOrder: true);
        (await ClosureAsync(identity.Database)).ShouldBe([(bruno, carla, 1)]);

        // Whom left changes no manager and is nobody's manager; a rehire brings none back, and the days without relation are no days under a manager.
        await ShouldConflictAsync(hr, ana, carla, "2026-11-20", "InvalidStateTransition");
        await ShouldConflictAsync(hr, dario, ana, "2026-11-20", "InvalidStateTransition");
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/rehire", Rehire(alfa, centro, "E-101", "2026-12-01"))).Status.ShouldBe(HttpStatusCode.OK);
        Managers((await SendAsync(hr, HttpMethod.Get, ManagerOf(ana))).Body).Single().ValidTo.ShouldBe("2026-11-16");
        await ShouldConflictAsync(hr, ana, bruno, "2026-11-30", "EffectiveDateConflict");
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await ClosureAsync(identity.Database)).ShouldBe([(bruno, carla, 1), (bruno, ana, 1)], ignoreOrder: true);
    }

    [Fact]
    public async Task RF_ADM_009_D38_the_reports_of_a_manager_who_leaves_on_a_later_day_get_another_manager_from_today()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var dario = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));
        var elena = await WorkerIdAsync(hr, Worker("E-005", alfa, centro, kioskOnly: true));
        foreach (var (worker, manager, from) in new[] { (ana, bruno, "2026-03-01"), (dario, ana, "2026-04-01"), (elena, dario, "2026-06-01") })
        {
            (await SendAsync(hr, HttpMethod.Post, ManagerOf(worker), Manager(manager, from))).Status.ShouldBe(HttpStatusCode.Created);
        }

        // Today is 3-dec and Ana's last day is 20-dec: her rows end on the 21st, and she leaves the chain with the termination (the closure follows the
        // open rows), so Darío and his report Elena are under nobody.
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/terminate", Termination("2026-12-20"))).Status.ShouldBe(HttpStatusCode.OK);
        (await AssignmentsAsync(identity.Database)).ShouldBe(
            [(ana, bruno, "2026-03-01", "2026-12-21"), (dario, ana, "2026-04-01", "2026-12-21"), (elena, dario, "2026-06-01", null)],
            ignoreOrder: true);
        (await ClosureAsync(identity.Database)).ShouldBe([(dario, elena, 1)]);

        // Human resources gives Darío another manager from today: the row with Ana is cut at the change, like an open one, and never before its start.
        await ShouldConflictAsync(hr, dario, bruno, "2026-04-01", "EffectiveDateConflict");
        await ShouldConflictAsync(hr, dario, bruno, "2026-12-21", "EffectiveDateConflict");
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(dario), Manager(bruno, "2026-12-03"))).Status.ShouldBe(HttpStatusCode.Created);
        Managers((await SendAsync(hr, HttpMethod.Get, ManagerOf(dario))).Body).Select(static row => (row.ManagerEmployeeId, row.ValidFrom, row.ValidTo))
            .ShouldBe([(ana, "2026-04-01", "2026-12-03"), (bruno, "2026-12-03", null)]);
        (await ClosureAsync(identity.Database)).ShouldBe([(dario, elena, 1), (bruno, dario, 1), (bruno, elena, 2)], ignoreOrder: true);
    }

    [Fact]
    public async Task RF_ADM_009_CA1_a_change_for_a_past_day_never_leaves_a_cycle_in_the_history()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, centro, kioskOnly: true));
        var dario = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));
        foreach (var (worker, manager, from) in new[] { (ana, bruno, "2026-01-10"), (ana, carla, "2026-03-01"), (bruno, dario, "2026-01-10") })
        {
            (await SendAsync(hr, HttpMethod.Post, ManagerOf(worker), Manager(manager, from))).Status.ShouldBe(HttpStatusCode.Created);
        }

        // Bruno was Ana's manager until 28-feb: the closure no longer puts him above her, the history does. Ana as Bruno's manager from 1-feb would make
        // each the manager of the other in February; from 1-mar, when Bruno no longer manages her, it closes nothing.
        await ShouldBeCycleAsync(hr, bruno, ana, "2026-02-01");
        await ShouldBeCycleAsync(hr, bruno, ana, "2026-02-28");
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await ClosureAsync(identity.Database)).ShouldBe([(carla, ana, 1), (ana, bruno, 1), (carla, bruno, 2)], ignoreOrder: true);
    }

    [Fact]
    public async Task RF_ADM_009_CA1_a_termination_programmed_for_a_later_day_never_lets_a_cycle_into_the_days_before_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, centro, kioskOnly: true));
        var dario = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));
        foreach (var (worker, manager, from) in new[] { (bruno, ana, "2026-03-01"), (carla, bruno, "2026-04-01") })
        {
            (await SendAsync(hr, HttpMethod.Post, ManagerOf(worker), Manager(manager, from))).Status.ShouldBe(HttpStatusCode.Created);
        }

        // Bruno leaves on 20-dec: his rows stay in force until then and the closure already dropped them. Carla as Ana's manager from today would make
        // the chain Carla → Bruno → Ana → Carla until the 20th.
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{bruno}/terminate", Termination("2026-12-20"))).Status.ShouldBe(HttpStatusCode.OK);
        (await ClosureAsync(identity.Database)).ShouldBeEmpty();
        await ShouldBeCycleAsync(hr, ana, carla, "2026-12-03");

        // Once Carla reports to someone else from today, nothing closes.
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(carla), Manager(dario, "2026-12-03"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(carla, "2026-12-03"))).Status.ShouldBe(HttpStatusCode.Created);
        (await ClosureAsync(identity.Database)).ShouldBe([(dario, carla, 1), (carla, ana, 1), (dario, ana, 2)], ignoreOrder: true);
    }

    [Fact]
    public async Task A_change_of_managers_that_waits_too_long_for_another_one_is_told_to_try_again()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));

        // Another change holds the lock of the chain of managers of the tenant past the wait of the API.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = await holder.BeginTransactionAsync(Token);
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = (SqlTransaction)transaction;
            take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
            take.Parameters.AddWithValue("@resource", $"org.ManagerTree/{TestDatabase.TenantA.Value:N}");
            ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        }

        var (busy, busyBody, _) = await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-03-01"));
        busy.ShouldBe(HttpStatusCode.Conflict, busyBody.ToJsonString());
        ((string?)busyBody["code"]).ShouldBe("ManagerTreeBusy");
        (await AssignmentsAsync(identity.Database)).ShouldBeEmpty();
        (await ClosureAsync(identity.Database)).ShouldBeEmpty();
        await transaction.RollbackAsync(Token);

        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-03-01"))).Status
            .ShouldBe(HttpStatusCode.Created, "the same command, once the other change ends");
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<List<OutboxMessageRow>> ManagerEventsAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        return await context.Messages.AsNoTracking().Where(static message => message.Type == "ManagerChangedV1").OrderBy(static message => message.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private protected static string ManagerOf(string employeeId) => $"{Employees}/{employeeId}/manager";

    private protected static JsonObject Manager(string managerEmployeeId, string validFrom) => new() { ["managerEmployeeId"] = managerEmployeeId, ["validFrom"] = validFrom };

    private protected static Task<ApiServer> StartWithManagersTodayAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, static services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(ManagersToday))));

    private protected static async Task ShouldBeCycleAsync(HttpClient hr, string employeeId, string managerEmployeeId, string validFrom)
    {
        var (status, problem, _) = await SendAsync(hr, HttpMethod.Post, ManagerOf(employeeId), Manager(managerEmployeeId, validFrom));
        status.ShouldBe(HttpStatusCode.UnprocessableEntity, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ManagerCycleDetected");
    }

    private protected static async Task ShouldConflictAsync(HttpClient hr, string employeeId, string managerEmployeeId, string validFrom, string code)
    {
        var (status, problem, _) = await SendAsync(hr, HttpMethod.Post, ManagerOf(employeeId), Manager(managerEmployeeId, validFrom));
        status.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe(code);
    }

    private protected static List<(string ManagerEmployeeId, string? ManagerDisplayName, string ValidFrom, string? ValidTo)> Managers(JsonObject history) =>
        [.. history["items"]!.AsArray().Select(static item =>
            ((string)item!["managerEmployeeId"]!, (string?)item["managerDisplayName"], (string)item["validFrom"]!, (string?)item["validTo"]))];

    /// <summary>The closure of the chain of managers of the tenant as the database holds it: ancestor, descendant and depth.</summary>
    private protected static async Task<List<(string Ancestor, string Descendant, int Depth)>> ClosureAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT AncestorEmployeeId, DescendantEmployeeId, Depth FROM org.ManagerClosure;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, string, int)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0).ToString(), reader.GetGuid(1).ToString(), reader.GetInt16(2)));
        }

        return rows;
    }

    /// <summary>The assignments of managers of the tenant as the database holds them: worker, manager, first day and first day after.</summary>
    private protected static async Task<List<(string Employee, string Manager, string From, string? To)>> AssignmentsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EmployeeId, ManagerEmployeeId, ValidFrom, ValidTo FROM org.ManagerAssignment;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, string, string, string?)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0).ToString(), reader.GetGuid(1).ToString(), Day(reader.GetDateTime(2)), reader.IsDBNull(3) ? null : Day(reader.GetDateTime(3))));
        }

        return rows;

        static string Day(DateTime value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    private protected static async Task InsertOpenManagerAsync(TestDatabase database, string employeeId, string managerEmployeeId, string validFrom)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom)
            VALUES (NEWID(), @tenant, @employee, @manager, DATEADD(day, 1, @from));
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        command.Parameters.AddWithValue("@manager", Guid.Parse(managerEmployeeId));
        command.Parameters.AddWithValue("@from", DateTime.Parse(validFrom, System.Globalization.CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(Token);
    }
}
