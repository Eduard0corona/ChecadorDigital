using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The assignments of schedule through the API (BLK-F1-004 part 4d-1; RF-TUR-010, 07 <c>/schedule-assignments</c>): real tokens of Jornada.Identity,
/// the endpoints of the Scheduling module in Jornada.Api, the workers, teams, work sites and employers of Organization, the row-level security of
/// <c>sched</c>, the lock of a target, the outbox of the integration events and the audit log.
/// </summary>
public sealed class ScheduleAssignmentEndpointsTests(SqlServerFixture sql)
{
    private const string Assignments = "/api/v1/schedule-assignments";

    private const string AddressJson =
        """{"street":"Calle 60","exteriorNumber":"1","neighborhood":"Centro","postalCode":"97000","municipality":"Merida","stateCode":"31"}""";

    private const string DefinitionJson = """{"days":{"Mon":{"segments":[{"start":"09:00","end":"17:00"}]}}}""";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_TUR_010_a_template_is_assigned_to_each_level_listed_by_its_filters_read_and_ended_with_an_event_each_time()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var database = identity.Database;
        var schedule = await TemplateAsync(database, TestDatabase.TenantA, "2026-01-05");
        var employer = await EmployerAsync(database, TestDatabase.TenantA);
        var site = await WorkSiteAsync(database, TestDatabase.TenantA);
        var team = await TeamAsync(database, TestDatabase.TenantA);
        var employee = await EmployeeAsync(database, TestDatabase.TenantA);
        var group = await PolicyGroupAsync(database, TestDatabase.TenantA);

        // One per level, from the most specific one; the whole tenant names no target.
        var key = Guid.NewGuid().ToString();
        var (status, toEmployee, location) = await PostAsync(admin, Assignments, Draft("Employee", employee, schedule, "2027-01-04", "2027-07-01"), key);
        status.ShouldBe(HttpStatusCode.Created, toEmployee.ToJsonString());
        location.ShouldBe($"{Assignments}/{(string)toEmployee["id"]!}");
        ((string?)toEmployee["targetType"]).ShouldBe("Employee");
        ((string?)toEmployee["targetId"]).ShouldBe(employee.ToString());
        ((string?)toEmployee["workScheduleId"]).ShouldBe(schedule.ToString());
        ((string?)toEmployee["validFrom"]).ShouldBe("2027-01-04");
        ((string?)toEmployee["validTo"]).ShouldBe("2027-07-01");
        var toGroup = await CreatedAsync(admin, Draft("PolicyGroup", group, schedule, "2027-03-15"));
        ((string?)toGroup["targetType"], (string?)toGroup["targetId"]).ShouldBe(("PolicyGroup", group.ToString()), "BLK-F1-005: a group of policies is a level");
        var toTeam = await CreatedAsync(admin, Draft("Team", team, schedule, "2027-02-01"));
        var toSite = await CreatedAsync(admin, Draft("WorkSite", site, schedule, "2026-01-05"));
        var toEmployer = await CreatedAsync(admin, Draft("Employer", employer, schedule, "2027-03-01"));
        var toTenant = await CreatedAsync(admin, Draft("Tenant", null, schedule, "2026-06-01", "2027-01-01"));
        ((string?)toTenant["targetId"]).ShouldBeNull();

        // The same Idempotency-Key gives back the same assignment: one row and one event (07 §1.4).
        var (replayed, replay, _) = await PostAsync(admin, Assignments, Draft("Employee", employee, schedule, "2027-01-04", "2027-07-01"), key);
        replayed.ShouldBe(HttpStatusCode.Created);
        ((string?)replay["id"]).ShouldBe((string?)toEmployee["id"]);

        // By first day and id, by pages of a cursor; each filter alone and together.
        var first = await PageAsync(admin, $"{Assignments}?limit=2");
        Ids(first).ShouldBe([Id(toSite), Id(toTenant)]);
        var second = await PageAsync(admin, $"{Assignments}?limit=2&cursor={Uri.EscapeDataString((string)first["nextCursor"]!)}");
        Ids(second).ShouldBe([Id(toEmployee), Id(toTeam)]);
        var third = await PageAsync(admin, $"{Assignments}?limit=2&cursor={Uri.EscapeDataString((string)second["nextCursor"]!)}");
        Ids(third).ShouldBe([Id(toEmployer), Id(toGroup)]);
        ((string?)third["nextCursor"]).ShouldBeNull();
        Ids(await PageAsync(admin, $"{Assignments}?targetType=Team")).ShouldBe([Id(toTeam)]);
        Ids(await PageAsync(admin, $"{Assignments}?targetType=PolicyGroup")).ShouldBe([Id(toGroup)]);
        Ids(await PageAsync(admin, $"{Assignments}?targetId={employee}")).ShouldBe([Id(toEmployee)], "an id without its level");
        Ids(await PageAsync(admin, $"{Assignments}?targetId={group}")).ShouldBe([Id(toGroup)], "the id of a group without its level");
        Ids(await PageAsync(admin, $"{Assignments}?targetType=Tenant")).ShouldBe([Id(toTenant)]);
        Ids(await PageAsync(admin, $"{Assignments}?workScheduleId={schedule}&activeOn=2027-01-04")).ShouldBe([Id(toSite), Id(toEmployee)]);
        Ids(await PageAsync(admin, $"{Assignments}?activeOn=2026-12-31")).ShouldBe([Id(toSite), Id(toTenant)]);
        Ids(await PageAsync(admin, $"{Assignments}?activeOn=2027-01-01")).ShouldBe([Id(toSite)], "the end is the first day it no longer covers");
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?targetType=WorkSite&targetId={team}")).Status.ShouldBe(HttpStatusCode.NotFound, "a team is not a work site");
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?targetType=PolicyGroup&targetId={team}")).Status.ShouldBe(HttpStatusCode.NotFound, "a team is not a group");
        var (stale, staleBody, _) = await SendAsync(admin, HttpMethod.Get, $"{Assignments}?targetType=Team&cursor={Uri.EscapeDataString((string)first["nextCursor"]!)}");
        stale.ShouldBe(HttpStatusCode.BadRequest, "a cursor of other filters (07 §1.5)");
        staleBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["cursor"]);

        var (read, readBody, _) = await SendAsync(admin, HttpMethod.Get, $"{Assignments}/{Id(toTeam)}");
        read.ShouldBe(HttpStatusCode.OK);
        readBody.ToJsonString().ShouldBe(toTeam.ToJsonString());

        // Ending an assignment, then bringing its end forward; never a later end nor one on or before its first day.
        var end = $"{Assignments}/{Id(toTeam)}/end";
        var (ended, endedBody, _) = await PostAsync(admin, end, End("2027-04-01"));
        ended.ShouldBe(HttpStatusCode.OK, endedBody.ToJsonString());
        ((string?)endedBody["validTo"]).ShouldBe("2027-04-01");
        await ExpectConflictAsync(admin, end, End("2027-04-01"), "EffectiveDateConflict");
        await ExpectConflictAsync(admin, end, End("2027-05-01"), "EffectiveDateConflict");
        await ExpectConflictAsync(admin, end, End("2027-02-01"), "EffectiveDateConflict");
        (await PostAsync(admin, end, End("2027-03-01"))).Body["validTo"]!.GetValue<string>().ShouldBe("2027-03-01");
        ((string?)(await SendAsync(admin, HttpMethod.Get, $"{Assignments}/{Id(toTeam)}")).Body["validTo"]).ShouldBe("2027-03-01");

        // One event per change, in its transaction, of the tenant: from the first day of a new assignment and from the new end of an ended one.
        var events = await EventsAsync(database);
        events.ShouldAllBe(static message => message.TenantId == TestDatabase.TenantA.Value && message.Type == nameof(ScheduleAssignmentChangedV1));
        events.Select(static message => Read(message.PayloadJson)).ShouldBe(
        [
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toEmployee)), new LocalDate(2027, 1, 4), ScheduleAssignmentTarget.Employee, employee),
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toGroup)), new LocalDate(2027, 3, 15), ScheduleAssignmentTarget.PolicyGroup, group),
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toTeam)), new LocalDate(2027, 2, 1), ScheduleAssignmentTarget.Team, team),
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toSite)), new LocalDate(2026, 1, 5), ScheduleAssignmentTarget.WorkSite, site),
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toEmployer)), new LocalDate(2027, 3, 1), ScheduleAssignmentTarget.Employer, employer),
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toTenant)), new LocalDate(2026, 6, 1), ScheduleAssignmentTarget.Tenant, null),
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toTeam)), new LocalDate(2027, 4, 1), ScheduleAssignmentTarget.Team, team),
            new ScheduleAssignmentChangedV1(Guid.Parse(Id(toTeam)), new LocalDate(2027, 3, 1), ScheduleAssignmentTarget.Team, team),
        ]);
        events[0].PayloadJson.ShouldContain("\"validFrom\":\"2027-01-04\"", customMessage: "a day travels as ISO 8601");
    }

    [Fact]
    public async Task RF_TUR_010_a_new_assignment_never_overlaps_another_of_the_same_level_and_target_until_the_current_one_ends()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var database = identity.Database;
        var schedule = await TemplateAsync(database, TestDatabase.TenantA, "2026-01-05");
        var night = await TemplateAsync(database, TestDatabase.TenantA, "2026-01-05");
        var site = await WorkSiteAsync(database, TestDatabase.TenantA);
        var otherSite = await WorkSiteAsync(database, TestDatabase.TenantA);

        var current = await CreatedAsync(admin, Draft("WorkSite", site, schedule, "2027-01-04"));
        var (overlap, body, _) = await PostAsync(admin, Assignments, Draft("WorkSite", site, night, "2027-03-01"));
        overlap.ShouldBe(HttpStatusCode.Conflict, body.ToJsonString());
        ((string?)body["code"]).ShouldBe("ScheduleAssignmentOverlap");
        await ExpectConflictAsync(admin, Assignments, Draft("WorkSite", site, night, "2026-12-01", "2027-01-05"), "ScheduleAssignmentOverlap");

        // Another target, or a period that ends the day the current one starts, does not overlap.
        await CreatedAsync(admin, Draft("WorkSite", otherSite, night, "2027-03-01"));
        await CreatedAsync(admin, Draft("WorkSite", site, night, "2026-06-01", "2027-01-04"));

        // Ending the current one frees its days from the end on.
        (await PostAsync(admin, $"{Assignments}/{Id(current)}/end", End("2027-03-01"))).Status.ShouldBe(HttpStatusCode.OK);
        await ExpectConflictAsync(admin, Assignments, Draft("WorkSite", site, night, "2027-02-28"), "ScheduleAssignmentOverlap");
        await CreatedAsync(admin, Draft("WorkSite", site, night, "2027-03-01"));

        // The whole tenant is one target too.
        await CreatedAsync(admin, Draft("Tenant", null, schedule, "2027-01-04", "2027-02-01"));
        await ExpectConflictAsync(admin, Assignments, Draft("Tenant", null, night, "2027-01-31"), "ScheduleAssignmentOverlap");
        await CreatedAsync(admin, Draft("Tenant", null, night, "2027-02-01"));
    }

    [Fact]
    public async Task Two_overlapping_assignments_of_the_same_target_sent_at_once_create_one_and_refuse_the_other()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var schedule = await TemplateAsync(identity.Database, TestDatabase.TenantA, "2026-01-05");

        for (var round = 0; round < 5; round++)
        {
            var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);
            var answers = await Task.WhenAll(
                PostAsync(admin, Assignments, Draft("WorkSite", site, schedule, "2027-01-04")),
                PostAsync(hr, Assignments, Draft("WorkSite", site, schedule, "2027-02-01", "2027-03-01")));

            answers.Select(static answer => answer.Status).Order().ToList().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], $"round {round}");
            ((string?)answers.Single(static answer => answer.Status == HttpStatusCode.Conflict).Body["code"]).ShouldBe("ScheduleAssignmentOverlap");
            Ids(await PageAsync(admin, $"{Assignments}?targetId={site}")).Count.ShouldBe(1, $"round {round}: one row of the two");
        }

        (await EventsAsync(identity.Database)).Count.ShouldBe(5, "one event per assignment created, none for the refused ones");
    }

    [Fact]
    public async Task A_new_assignment_that_waits_too_long_for_another_change_of_its_target_is_told_to_try_again()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var schedule = await TemplateAsync(identity.Database, TestDatabase.TenantA, "2026-01-05");
        var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);

        // Another change holds the lock of the assignments of the work site past the wait of the API.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = await holder.BeginTransactionAsync(Token);
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = (SqlTransaction)transaction;
            take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
            take.Parameters.AddWithValue("@resource", $"sched.ScheduleAssignment/{TenantA:N}/WorkSite/{site:N}");
            ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        }

        // Another target does not wait for it.
        await CreatedAsync(admin, Draft("Tenant", null, schedule, "2027-01-04"));
        await ExpectConflictAsync(admin, Assignments, Draft("WorkSite", site, schedule, "2027-01-04"), "ScheduleAssignmentsBusy");
        await transaction.RollbackAsync(Token);

        await CreatedAsync(admin, Draft("WorkSite", site, schedule, "2027-01-04"));
    }

    [Fact]
    public async Task An_assignment_is_refused_field_by_field_and_by_its_template_and_nothing_is_written()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var database = identity.Database;
        var schedule = await TemplateAsync(database, TestDatabase.TenantA, "2027-01-04");
        var inactive = await TemplateAsync(database, TestDatabase.TenantA, "2026-01-05", "Inactive");
        var site = await WorkSiteAsync(database, TestDatabase.TenantA);

        await ExpectInvalidAsync(admin, Assignments, Draft(null, site, schedule, "2027-01-04"), "targetType");
        await ExpectInvalidAsync(admin, Assignments, Draft("Department", site, schedule, "2027-01-04"), "targetType");
        await ExpectInvalidAsync(admin, Assignments, Draft("PolicyGroup", null, schedule, "2027-01-04"), "targetId");
        await ExpectInvalidAsync(admin, Assignments, Draft("WorkSite", null, schedule, "2027-01-04"), "targetId");
        await ExpectInvalidAsync(admin, Assignments, Draft("Tenant", site, schedule, "2027-01-04"), "targetId");
        await ExpectInvalidAsync(admin, Assignments, Draft("WorkSite", site, null, "2027-01-04"), "workScheduleId");
        await ExpectInvalidAsync(admin, Assignments, Draft("WorkSite", site, schedule, "04/01/2027"), "validFrom");
        await ExpectInvalidAsync(admin, Assignments, Draft("WorkSite", site, schedule, "2027-01-04", "2027-01-04"), "validTo");

        // The template rules from its first version on, and an inactive one is not assigned.
        await ExpectInvalidAsync(admin, Assignments, Draft("WorkSite", site, schedule, "2027-01-03"), "validFrom");
        await ExpectInvalidAsync(admin, Assignments, Draft("WorkSite", site, inactive, "2027-01-04"), "workScheduleId");
        (await PostAsync(admin, Assignments, Draft("WorkSite", site, Guid.CreateVersion7(), "2027-01-04"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync(admin, Assignments, Draft("WorkSite", Guid.CreateVersion7(), schedule, "2027-01-04"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync(admin, Assignments, Draft("PolicyGroup", site, schedule, "2027-01-04"))).Status.ShouldBe(HttpStatusCode.NotFound, "a work site is not a group");

        // A template and a rotation together, or a crew without a rotation, are refused by field (06 CK_ScheduleAssignment_Schedule; BLK-F2-003 part 3e);
        // what is not stored yet is refused, not ignored: the agreements of distribution (RF-TUR-002, part 3h).
        foreach (var (member, value, fields) in new (string, JsonNode, string[]?)[]
                 {
                     ("shiftRotationId", JsonValue.Create(Guid.CreateVersion7()), ["shiftRotationId", "crewCode"]), ("crewCode", JsonValue.Create("B"), ["crewCode"]),
                     ("workWeekDistributionId", JsonValue.Create(Guid.CreateVersion7()), null),
                 })
        {
            var draft = Draft("WorkSite", site, schedule, "2027-01-04");
            draft[member] = value;
            var (status, reply, _) = await PostAsync(admin, Assignments, draft);
            status.ShouldBe(HttpStatusCode.BadRequest, member);
            ((string?)reply["code"]).ShouldBe("ValidationFailed", member);
            if (fields is not null)
            {
                reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(fields, member);
            }
        }

        // The end and the filters of the list.
        var assignment = await CreatedAsync(admin, Draft("WorkSite", site, schedule, "2027-01-04"));
        await ExpectInvalidAsync(admin, $"{Assignments}/{Id(assignment)}/end", End("2027-3-1"), "validTo");
        await ExpectInvalidAsync(admin, $"{Assignments}/{Id(assignment)}/end", new JsonObject(), "validTo");
        var unknown = End("2027-03-01");
        unknown["reason"] = "Cambio de turno";
        (await PostAsync(admin, $"{Assignments}/{Id(assignment)}/end", unknown)).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PostAsync(admin, $"{Assignments}/{Guid.CreateVersion7()}/end", End("2027-03-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        foreach (var (query, field) in new[] { ("activeOn=2027-02-30", "activeOn"), ("targetType=worksite", "targetType"), ($"targetType=Tenant&targetId={site}", "targetId"), ("limit=0", "limit") })
        {
            var (status, reply, _) = await SendAsync(admin, HttpMethod.Get, $"{Assignments}?{query}");
            status.ShouldBe(HttpStatusCode.BadRequest, query);
            reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], query);
        }

        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?targetId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?workScheduleId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);

        Ids(await PageAsync(admin, Assignments)).ShouldBe([Id(assignment)], "only the valid one was written");
        ((string?)(await SendAsync(admin, HttpMethod.Get, $"{Assignments}/{Id(assignment)}")).Body["validTo"]).ShouldBeNull();
        (await EventsAsync(database)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_targets_templates_and_assignments_of_another_tenant_are_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var database = identity.Database;
        var schedule = await TemplateAsync(database, TestDatabase.TenantA, "2026-01-05");
        var otherSchedule = await TemplateAsync(database, TestDatabase.TenantB, "2026-01-05");
        var otherSite = await WorkSiteAsync(database, TestDatabase.TenantB);
        var otherAssignment = await InsertAssignmentAsync(database, TestDatabase.TenantB, otherSite, otherSchedule);
        var site = await WorkSiteAsync(database, TestDatabase.TenantA);
        var targets = new (string Level, Guid Id)[]
        {
            ("Employee", await EmployeeAsync(database, TestDatabase.TenantB)), ("Team", await TeamAsync(database, TestDatabase.TenantB)),
            ("WorkSite", otherSite), ("Employer", await EmployerAsync(database, TestDatabase.TenantB)),
            ("PolicyGroup", await PolicyGroupAsync(database, TestDatabase.TenantB)),
        };

        foreach (var (level, id) in targets)
        {
            (await PostAsync(admin, Assignments, Draft(level, id, schedule, "2027-01-04"))).Status.ShouldBe(HttpStatusCode.NotFound, level);
            (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?targetType={level}&targetId={id}")).Status.ShouldBe(HttpStatusCode.NotFound, level);
            (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?targetId={id}")).Status.ShouldBe(HttpStatusCode.NotFound, level);
        }

        (await PostAsync(admin, Assignments, Draft("WorkSite", site, otherSchedule, "2027-01-04"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?workScheduleId={otherSchedule}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}/{otherAssignment}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync(admin, $"{Assignments}/{otherAssignment}/end", End("2027-03-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        Ids(await PageAsync(admin, Assignments)).ShouldBeEmpty();

        // The assignment of the other tenant is as it was, and it sees none of this one.
        await CreatedAsync(admin, Draft("WorkSite", site, schedule, "2027-01-04"));
        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.ScheduleAssignment;")).ShouldBe(1);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.ScheduleAssignment WHERE ValidTo IS NULL;")).ShouldBe(1);
    }

    [Fact]
    public async Task SEC_029_the_assignments_are_read_with_policy_view_and_written_with_policy_manage_over_the_whole_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hrOfASite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.CreateVersion7());
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        using var employee = await PersonAsync(identity, api, Roles.Employee);
        var schedule = await TemplateAsync(identity.Database, TestDatabase.TenantA, "2026-01-05");
        var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);
        var assignment = await CreatedAsync(admin, Draft("WorkSite", site, schedule, "2027-01-04"));
        var end = $"{Assignments}/{Id(assignment)}/end";

        // A scoped human resources reads them and does not write them (SUPUESTO, as the templates); the auditor reads; payroll and the worker do not.
        foreach (var reader in new[] { hrOfASite, auditor })
        {
            (await SendAsync(reader, HttpMethod.Get, Assignments)).Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(reader, HttpMethod.Get, $"{Assignments}/{Id(assignment)}")).Status.ShouldBe(HttpStatusCode.OK);
        }

        var (scoped, scopedBody, _) = await PostAsync(hrOfASite, Assignments, Draft("Tenant", null, schedule, "2027-01-04"));
        scoped.ShouldBe(HttpStatusCode.Forbidden);
        ((string?)scopedBody["code"]).ShouldBe("Forbidden");
        (await PostAsync(hrOfASite, end, End("2027-03-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await PostAsync(auditor, Assignments, Draft("Tenant", null, schedule, "2027-01-04"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await PostAsync(auditor, end, End("2027-03-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, Assignments)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(employee, HttpMethod.Get, $"{Assignments}/{Id(assignment)}")).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await PostAsync(employee, end, End("2027-03-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Nothing was written by the refused requests.
        Ids(await PageAsync(admin, Assignments)).ShouldBe([Id(assignment)]);
        ((string?)(await SendAsync(admin, HttpMethod.Get, $"{Assignments}/{Id(assignment)}")).Body["validTo"]).ShouldBeNull();
    }

    [Fact]
    public async Task RF_ADM_017_each_assignment_and_each_end_are_recorded_once_and_chained()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonWithIdAsync(identity, api, Roles.TenantAdmin);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (admin)
        using (hr)
        {
            var schedule = await TemplateAsync(identity.Database, TestDatabase.TenantA, "2026-01-05");
            var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);
            var assignment = await CreatedAsync(admin, Draft("WorkSite", site, schedule, "2027-01-04"));
            var id = Id(assignment);

            // A refused command records nothing: its transaction rolls back.
            (await PostAsync(admin, Assignments, Draft("WorkSite", site, schedule, "2027-02-01"))).Status.ShouldBe(HttpStatusCode.Conflict);
            (await PostAsync(hr, $"{Assignments}/{id}/end", End("2027-01-04"))).Status.ShouldBe(HttpStatusCode.Conflict);

            (await PostAsync(hr, $"{Assignments}/{id}/end", End("2027-06-01"))).Status.ShouldBe(HttpStatusCode.OK);

            var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            rows.Select(static row => (row.Seq, row.Action, row.EntityType, row.ActorRole)).ShouldBe(
            [
                (1L, "ScheduleAssignmentCreated", "ScheduleAssignment", "TenantAdmin"),
                (2L, "ScheduleAssignmentEnded", "ScheduleAssignment", "HrGeneralist"),
            ]);
            rows.Select(static row => row.ActorUserId).ShouldBe([adminId, hrId]);
            rows.Select(static row => row.EntityId).ShouldBe([id, id]);

            var created = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            created.Select(static change => (string)change!["field"]!).ShouldBe(["targetType", "targetId", "workScheduleId", "validFrom"]);
            ((string?)created[1]!["after"]).ShouldBe(site.ToString());
            ((string?)created[3]!["after"]).ShouldBe("2027-01-04");

            var ended = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
            ((string?)ended["field"]).ShouldBe("validTo");
            ended["before"].ShouldBeNull();
            ((string?)ended["after"]).ShouldBe("2027-06-01");

            var verification = AuditChainVerifier.Verify(TenantA, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    private static JsonObject Draft(string? targetType, Guid? targetId, Guid? workScheduleId, string validFrom, string? validTo = null)
    {
        var draft = new JsonObject
        {
            ["targetType"] = targetType,
            ["targetId"] = targetId?.ToString(),
            ["workScheduleId"] = workScheduleId?.ToString(),
            ["validFrom"] = validFrom,
        };
        if (validTo is not null)
        {
            draft["validTo"] = validTo;
        }

        return draft;
    }

    private static JsonObject End(string validTo) => new() { ["validTo"] = validTo };

    private static string Id(JsonObject assignment) => (string)assignment["id"]!;

    private static List<string> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => (string)item!["id"]!)];

    private static ScheduleAssignmentChangedV1 Read(string payload) =>
        JsonSerializer.Deserialize<ScheduleAssignmentChangedV1>(payload, IntegrationEventRegistry.JsonOptions)!;

    private static async Task<List<OutboxMessageRow>> EventsAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        return await context.Messages.AsNoTracking().OrderBy(static message => message.Id).ToListAsync(Token);
    }

    private static async Task<JsonObject> CreatedAsync(HttpClient client, JsonObject draft)
    {
        var (status, body, _) = await PostAsync(client, Assignments, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body;
    }

    private static async Task<JsonObject> PageAsync(HttpClient client, string path)
    {
        var (status, body, _) = await SendAsync(client, HttpMethod.Get, path);
        status.ShouldBe(HttpStatusCode.OK, $"{path}: {body.ToJsonString()}");
        return body;
    }

    private static async Task ExpectInvalidAsync(HttpClient client, string path, JsonObject body, string field)
    {
        var (status, reply, _) = await PostAsync(client, path, body);
        status.ShouldBe(HttpStatusCode.BadRequest, $"{field}: {reply.ToJsonString()}");
        reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], field);
    }

    private static async Task ExpectConflictAsync(HttpClient client, string path, JsonObject body, string code)
    {
        var (status, reply, _) = await PostAsync(client, path, body);
        status.ShouldBe(HttpStatusCode.Conflict, reply.ToJsonString());
        ((string?)reply["code"]).ShouldBe(code);
    }

    /// <summary>A template of the tenant whose first version starts on <paramref name="validFrom"/> (as the owner, through RLS).</summary>
    private static async Task<Guid> TemplateAsync(TestDatabase database, TenantId tenant, string validFrom, string status = "Active")
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status) VALUES (@id, @tenant, @code, N'Asignable', 'Fixed', @status);
            INSERT INTO sched.WorkScheduleVersion (Id, TenantId, WorkScheduleId, VersionNumber, ValidFrom, DefinitionJson, ScheduledWorkdayType, WeeklyScheduledMinutes)
            VALUES (NEWID(), @tenant, @id, 1, @from, @definition, 'Day', 480);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", "ASG-" + Random(12, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@from", validFrom);
        command.Parameters.AddWithValue("@definition", DefinitionJson);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>An assignment without end of a template to a work site of the tenant from 2027-01-04 (as the owner, through RLS).</summary>
    private static async Task<Guid> InsertAssignmentAsync(TestDatabase database, TenantId tenant, Guid site, Guid schedule)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.ScheduleAssignment (Id, TenantId, TargetType, TargetId, WorkScheduleId, ValidFrom) VALUES (@id, @tenant, 'WorkSite', @site, @schedule, '2027-01-04');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@site", site);
        command.Parameters.AddWithValue("@schedule", schedule);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>An active employer of the tenant (as the owner, through RLS).</summary>
    private static async Task<Guid> EmployerAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            tenant,
            """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, FiscalAddressJson, Jurisdiction, Status)
            VALUES (@id, @tenant, N'Asignaciones', @code, 'Moral', @address, 'Federal', 'Active');
            """,
            id,
            Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ") + "990101" + Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        return id;
    }

    /// <summary>An active work site of the tenant (as the owner, through RLS).</summary>
    private static async Task<Guid> WorkSiteAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            tenant,
            """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@id, @tenant, @code, N'Centro', 'Office', @address, 'America/Mexico_City', 'Active');
            """,
            id,
            "ASG-" + Random(12, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        return id;
    }

    /// <summary>An active group of policies of the tenant without members (as the owner, through RLS).</summary>
    private static async Task<Guid> PolicyGroupAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            tenant,
            "INSERT INTO org.PolicyGroup (Id, TenantId, Name, Priority, MembershipMode, Status) VALUES (@id, @tenant, @code, 10, 'Manual', 'Active');",
            id,
            "Grupo " + Random(6, "ABCDEFGHIJKLMNOPQRSTUVWXYZ"));
        return id;
    }

    /// <summary>An active team of the tenant without a leader (as the owner, through RLS).</summary>
    private static async Task<Guid> TeamAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(database, tenant, "INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@id, @tenant, @code, 'Active');", id, "Equipo " + Random(6, "ABCDEFGHIJKLMNOPQRSTUVWXYZ"));
        return id;
    }

    /// <summary>A worker record of the tenant for the kiosk only (as the owner, through RLS): an assignment names the worker, not their relation.</summary>
    private static async Task<Guid> EmployeeAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            tenant,
            """
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@id, @tenant, N'TST', @code, N'TST', 1, 0, 'Active');
            """,
            id,
            "ASG");
        return id;
    }

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string text, Guid id, string code)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", code);
        command.Parameters.AddWithValue("@address", AddressJson);
        await command.ExecuteNonQueryAsync(Token);
    }

    private static string Random(int length, string alphabet) =>
        string.Create(length, alphabet, static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    private static async Task<object?> ScalarAsync(SqlConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        return await command.ExecuteScalarAsync(Token);
    }

    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null) =>
        (await PersonWithIdAsync(identity, api, role, scope, scopeId)).Client;

    private static async Task<(HttpClient Client, Guid Person)> PersonWithIdAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    /// <summary>A POST with an <c>Idempotency-Key</c> (a fresh one unless <paramref name="key"/>): its status, its body and its <c>Location</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> PostAsync(HttpClient client, string path, JsonObject body, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await ReadAsync(client, request);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> SendAsync(HttpClient client, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        return await ReadAsync(client, request);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> ReadAsync(HttpClient client, HttpRequestMessage request)
    {
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.OriginalString);
    }
}
