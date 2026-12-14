using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The rotations and their crews through the API (BLK-F2-003 part 3e; RN-042, RN-047, 07 <c>/shift-rotations</c>), their assignment through
/// <c>/schedule-assignments</c> and the effective day of a worker who follows one (RN-040 through <see cref="ISchedulingQueries.GetDayContextAsync"/>): real
/// tokens of Jornada.Identity, the endpoints of the Scheduling module in Jornada.Api, the versions of the templates, the catalogue, the row-level security of
/// <c>sched</c>, the content-immutable rotation and the audit log.
/// </summary>
public sealed class ShiftRotationEndpointsTests(SqlServerFixture sql)
{
    private const string Rotations = "/api/v1/shift-rotations";

    private const string Assignments = "/api/v1/schedule-assignments";

    private const string Morning = """{"segments":[{"start":"06:00","end":"14:00"}]}""";

    private const string Afternoon = """{"segments":[{"start":"14:00","end":"21:30"}]}""";

    private const string Night = """{"segments":[{"start":"22:00","end":"05:00"}]}""";

    private const string FourHours = """{"segments":[{"start":"09:00","end":"13:00"}]}""";

    private const string NotFound = "NotFound";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    /// <summary>The day the API takes as today: the 60 days of RN-047 from it stay in the values of 2027.</summary>
    private static readonly Instant Today = Instant.FromUtc(2027, 1, 4, 18, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_042_a_rotation_is_created_read_listed_and_given_new_crews_with_its_version_and_never_loses_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (morning, afternoon, night) = await ThreeShiftsAsync(admin);

        // RF-TUR-003 CA1: 21 days from 1-ene-2027, crews A, B and C a week apart; stored in canonical form.
        var key = Guid.NewGuid().ToString();
        var draft = Draft("Planta", ThreeWeeks(morning, afternoon, night), ("C", 14), ("A", 0), ("B", 7));
        var (status, created, etag, location) = await SendAsync(admin, HttpMethod.Post, Rotations, draft, key: key);
        status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
        location.ShouldBe($"{Rotations}/{Id(created)}");
        etag.ShouldBe((string?)created["etag"]);
        ((string?)created["name"], (int)created["cycleLengthDays"]!, (string?)created["anchorDate"], (string?)created["status"])
            .ShouldBe(("Planta", 21, "2027-01-01", "Active"));
        created["positions"]!.AsArray().Count.ShouldBe(21);
        ((string?)created["positions"]![14]!["workScheduleVersionId"]).ShouldBe(night.Version.ToString());
        ((string?)created["positions"]![5]).ShouldBe("Rest");
        Crews(created).ShouldBe(["A:0", "B:7", "C:14"]);
        created["warnings"]!.AsArray().ShouldBeEmpty("five shifts and two rests a week warn of nothing");

        // The same Idempotency-Key gives back the same rotation (07 §1.4).
        var (replayed, replay, _, _) = await SendAsync(admin, HttpMethod.Post, Rotations, draft, key: key);
        replayed.ShouldBe(HttpStatusCode.Created);
        Id(replay).ShouldBe(Id(created));

        var path = $"{Rotations}/{Id(created)}";
        var (read, readBody, readTag, _) = await SendAsync(admin, HttpMethod.Get, path);
        read.ShouldBe(HttpStatusCode.OK);
        readTag.ShouldBe(etag);
        readBody["positions"]!.ToJsonString().ShouldBe(created["positions"]!.ToJsonString());
        Crews(readBody).ShouldBe(["A:0", "B:7", "C:14"]);

        // 07 §1.6: without If-Match, 428; a new crew D moves the version, and the old one is then 412.
        var edit = Edit("Planta norte", "Active", ("A", 0), ("B", 7), ("C", 14), ("D", 3));
        (await SendAsync(admin, HttpMethod.Put, path, edit)).Status.ShouldBe((HttpStatusCode)428);
        var (changed, changedBody, changedTag, _) = await SendAsync(admin, HttpMethod.Put, path, edit, etag);
        changed.ShouldBe(HttpStatusCode.OK, changedBody.ToJsonString());
        changedTag.ShouldNotBe(etag);
        ((string?)changedBody["name"]).ShouldBe("Planta norte");
        Crews(changedBody).ShouldBe(["A:0", "B:7", "C:14", "D:3"]);
        var (old, oldBody, _, _) = await SendAsync(admin, HttpMethod.Put, path, edit, etag);
        old.ShouldBe(HttpStatusCode.PreconditionFailed);
        ((string?)oldBody["code"]).ShouldBe("ConcurrencyConflict");
        (await SendAsync(admin, HttpMethod.Put, path, edit, changedTag)).ETag.ShouldBe(changedTag, "a PUT that repeats it writes nothing");

        // SUPUESTO 9 of the block: a crew is never left out or moved, and a new offset stays inside the cycle.
        foreach (var crews in new[] { new[] { ("A", 0), ("B", 7), ("C", 14) }, new[] { ("A", 0), ("B", 8), ("C", 14), ("D", 3) } })
        {
            var (immutable, immutableBody, _, _) = await SendAsync(admin, HttpMethod.Put, path, Edit("Planta norte", "Active", crews), changedTag);
            immutable.ShouldBe(HttpStatusCode.Conflict);
            ((string?)immutableBody["code"]).ShouldBe("ShiftRotationCrewImmutable");
        }

        var (outside, outsideBody, _, _) = await SendAsync(admin, HttpMethod.Put, path, Edit("Planta norte", "Active", ("A", 0), ("B", 7), ("C", 14), ("D", 3), ("E", 21)), changedTag);
        outside.ShouldBe(HttpStatusCode.BadRequest);
        outsideBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["crews[4].offsetDays"]);

        // By name and id, by pages of a cursor and by status; an inactive rotation is listed and read as it is.
        var store = await CreatedAsync(admin, Draft("Bodega", TwoDays(morning.Version), ("A", 0)));
        var first = await PageAsync(admin, $"{Rotations}?limit=1");
        Ids(first).ShouldBe([Id(store)]);
        Ids(await PageAsync(admin, $"{Rotations}?limit=1&cursor={Uri.EscapeDataString((string)first["nextCursor"]!)}")).ShouldBe([Id(created)]);
        Ids(await PageAsync(admin, $"{Rotations}?status=Inactive")).ShouldBeEmpty();
        var (inactive, inactiveBody, _, _) = await SendAsync(admin, HttpMethod.Put, path, Edit("Planta norte", "Inactive", ("A", 0), ("B", 7), ("C", 14), ("D", 3)), changedTag);
        inactive.ShouldBe(HttpStatusCode.OK, inactiveBody.ToJsonString());
        Ids(await PageAsync(admin, $"{Rotations}?status=Inactive")).ShouldBe([Id(created)]);
        Ids(await PageAsync(admin, $"{Rotations}?status=Active")).ShouldBe([Id(store)]);

        (await SendAsync(admin, HttpMethod.Get, $"{Rotations}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, $"{Rotations}/{Guid.CreateVersion7()}", edit, changedTag)).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RN_047_a_rotation_with_seven_days_in_a_row_and_its_assignment_are_saved_only_with_the_warnings_accepted_and_recorded()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (hr)
        {
            var shift = await ShiftAsync(hr, "CUATRO", FourHours);
            var team = await TeamAsync(identity.Database, TestDatabase.TenantA);
            List<JsonNode?> positions = [.. Enumerable.Range(0, 7).Select(_ => Shift(shift.Version, "Mon")), .. Rests(7)];

            var (refused, refusedBody, _, _) = await SendAsync(hr, HttpMethod.Post, Rotations, Draft("Siete seguidos", positions, ("A", 0)));
            refused.ShouldBe(HttpStatusCode.BadRequest, refusedBody.ToJsonString());
            ((string?)refusedBody["code"]).ShouldBe("ScheduleWarningsNotAccepted");
            refusedBody["errors"]!["acceptWarnings"]!.AsArray().Select(static message => (string)message!).ShouldBe(
                ["Los 7 días seguidos desde el día 1 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69)."]);
            Ids(await PageAsync(hr, Rotations)).ShouldBeEmpty("nothing is saved until the warnings are accepted (D14)");

            var accepted = Draft("Siete seguidos", positions, ("A", 0));
            accepted["acceptWarnings"] = true;
            var rotation = await CreatedAsync(hr, accepted);
            var warning = rotation["warnings"]!.AsArray().ShouldHaveSingleItem()!;
            ((string?)warning["code"], (string?)warning["legalBasis"], (string?)warning["from"]).ShouldBe(("NoWeeklyRestDay", "LFT 69", "2027-01-04"));

            // RN-047 "al guardar o asignar": its assignment is evaluated from its first day, and its warnings are accepted again.
            var assignment = new JsonObject
            {
                ["targetType"] = "Team", ["targetId"] = team.ToString(), ["shiftRotationId"] = Id(rotation), ["crewCode"] = "A", ["validFrom"] = "2027-02-01",
            };
            var (unaccepted, unacceptedBody, _, _) = await SendAsync(hr, HttpMethod.Post, Assignments, assignment);
            unaccepted.ShouldBe(HttpStatusCode.BadRequest, unacceptedBody.ToJsonString());
            ((string?)unacceptedBody["code"]).ShouldBe("ScheduleWarningsNotAccepted");
            assignment["acceptWarnings"] = true;
            var (assigned, assignedBody, _, _) = await SendAsync(hr, HttpMethod.Post, Assignments, assignment);
            assigned.ShouldBe(HttpStatusCode.Created, assignedBody.ToJsonString());
            ((string?)assignedBody["workScheduleId"], (string?)assignedBody["shiftRotationId"], (string?)assignedBody["crewCode"]).ShouldBe((null, Id(rotation), "A"));
            Ids(await PageAsync(hr, $"{Assignments}?shiftRotationId={Id(rotation)}")).ShouldBe([Id(assignedBody)]);
            Ids(await PageAsync(hr, $"{Assignments}?workScheduleId={shift.Schedule}")).ShouldBeEmpty("a rotation is not its templates");

            // RF-ADM-017: one entry each, with the person who accepted the warnings, the days evaluated and every crew; chained.
            var rows = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
                .Where(static row => row.EntityType is "ShiftRotation" or "ScheduleAssignment")
                .ToList();
            rows.Select(static row => (row.Action, row.EntityType, row.ActorRole)).ShouldBe(
            [
                ("ShiftRotationCreated", "ShiftRotation", "HrGeneralist"),
                ("ScheduleAssignmentCreated", "ScheduleAssignment", "HrGeneralist"),
            ]);
            rows.Select(static row => row.ActorUserId).ShouldBe([hrId, hrId]);
            var created = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            created.Select(static change => (string)change!["field"]!).ShouldBe(
                ["name", "cycleLengthDays", "anchorDate", "positions", "status", "crew.A", "validationResult", "acceptedWarningsByUserId"]);
            ((string?)created[6]!["after"]!["evaluatedFrom"], (string?)created[6]!["after"]!["evaluatedTo"]).ShouldBe(("2027-01-04", "2027-03-05"));
            ((string?)created[6]!["after"]!["warnings"]![0]!["code"]).ShouldBe("NoWeeklyRestDay");
            ((string?)created[7]!["after"]).ShouldBe(hrId.ToString());
            var assignedChanges = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray();
            assignedChanges.Select(static change => (string)change!["field"]!).ShouldBe(
                ["targetType", "targetId", "shiftRotationId", "crewCode", "validFrom", "validationResult", "acceptedWarningsByUserId"]);
            ((string?)assignedChanges[5]!["after"]!["evaluatedFrom"], (string?)assignedChanges[5]!["after"]!["evaluatedTo"]).ShouldBe(("2027-02-01", "2027-04-02"));

            var all = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            var verification = AuditChainVerifier.Verify(TenantA, all.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    [Fact]
    public async Task A_rotation_and_its_assignment_are_refused_field_by_field_and_by_the_versions_rotation_and_crew_they_name_and_nothing_is_written()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var database = identity.Database;
        var shift = await ShiftAsync(admin, "MANANA", Morning);
        var trusted = await UnscheduledAsync(admin);
        var inactive = await VersionRowAsync(database, TestDatabase.TenantA, "Inactive");
        var team = await TeamAsync(database, TestDatabase.TenantA);

        await ExpectInvalidAsync(admin, Draft(" Planta", TwoDays(shift.Version), ("A", 0)), "name");
        var noAnchor = Draft("Planta", TwoDays(shift.Version), ("A", 0));
        noAnchor["anchorDate"] = "2027-02-30";
        await ExpectInvalidAsync(admin, noAnchor, "anchorDate");
        await ExpectInvalidAsync(admin, Draft("Planta", [.. Rests(2)], ("A", 0)), "positions");
        await ExpectInvalidAsync(admin, Draft("Planta", [Shift(shift.Version, "Lun"), JsonValue.Create("Rest")], ("A", 0)), "positions[0].day");
        await ExpectInvalidAsync(admin, Draft("Planta", TwoDays(shift.Version)), "crews");
        await ExpectInvalidAsync(admin, Draft("Planta", TwoDays(shift.Version), ("a", 0)), "crews[0].crewCode");
        await ExpectInvalidAsync(admin, Draft("Planta", TwoDays(shift.Version), ("A", 2)), "crews[0].offsetDays");
        var unknown = Draft("Planta", TwoDays(shift.Version), ("A", 0));
        unknown["cycleLengthDays"] = 2;
        (await SendAsync(admin, HttpMethod.Post, Rotations, unknown)).Status.ShouldBe(HttpStatusCode.BadRequest, "N is the number of positions");

        // Each version exists in the tenant, is of an active fixed or weekly template and works that day.
        var (missing, missingBody, _, _) = await SendAsync(admin, HttpMethod.Post, Rotations, Draft("Planta", [JsonValue.Create("Rest"), Shift(Guid.CreateVersion7(), "Mon")], ("A", 0)));
        missing.ShouldBe(HttpStatusCode.NotFound);
        ((string?)missingBody["code"]).ShouldBe(NotFound);
        await ExpectInvalidAsync(admin, Draft("Planta", TwoDays(trusted), ("A", 0)), "positions[0].workScheduleVersionId");
        await ExpectInvalidAsync(admin, Draft("Planta", TwoDays(inactive), ("A", 0)), "positions[0].workScheduleVersionId");
        await ExpectInvalidAsync(admin, Draft("Planta", [Shift(shift.Version, "Sat"), JsonValue.Create("Rest")], ("A", 0)), "positions[0].day");
        await ExpectInvalidAsync(admin, Edit("Planta", "Activa", ("A", 0)), "status", HttpMethod.Put, $"{Rotations}/{Guid.CreateVersion7()}", "\"AAAAAAAAAAE=\"");

        // An assignment names a rotation of the tenant, active, with the crew; a crew goes only with a rotation.
        var rotation = await CreatedAsync(admin, Draft("Planta", TwoDays(shift.Version), ("A", 0)));
        var retired = await CreatedAsync(admin, Draft("Retirada", TwoDays(shift.Version), ("A", 0)));
        (await SendAsync(admin, HttpMethod.Put, $"{Rotations}/{Id(retired)}", Edit("Retirada", "Inactive", ("A", 0)), (string)retired["etag"]!)).Status.ShouldBe(HttpStatusCode.OK);
        await ExpectInvalidAsync(admin, Assignment(team, Id(rotation), null), "crewCode", HttpMethod.Post, Assignments);
        await ExpectInvalidAsync(admin, Assignment(team, Id(rotation), "B"), "crewCode", HttpMethod.Post, Assignments);
        await ExpectInvalidAsync(admin, Assignment(team, Id(retired), "A"), "shiftRotationId", HttpMethod.Post, Assignments);
        (await SendAsync(admin, HttpMethod.Post, Assignments, Assignment(team, Guid.CreateVersion7().ToString(), "A"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?shiftRotationId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);

        Ids(await PageAsync(admin, Rotations)).ShouldBe([Id(rotation), Id(retired)], "only the valid ones were written");
        Ids(await PageAsync(admin, Assignments)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_rotations_versions_and_crews_of_another_tenant_are_not_found_nor_used()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var database = identity.Database;
        var shift = await ShiftAsync(admin, "MANANA", Morning);
        var team = await TeamAsync(database, TestDatabase.TenantA);
        var otherVersion = await VersionRowAsync(database, TestDatabase.TenantB, "Active");
        var otherRotation = await RotationRowAsync(database, TestDatabase.TenantB, otherVersion);

        // B's rotation is not read, changed, listed, assigned nor a filter here (07 §2.4: 404, never 403).
        (await SendAsync(admin, HttpMethod.Get, $"{Rotations}/{otherRotation.Id}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, $"{Rotations}/{otherRotation.Id}", Edit("Ajena", "Inactive", ("A", 0)), otherRotation.ETag)).Status.ShouldBe(HttpStatusCode.NotFound);
        Ids(await PageAsync(admin, Rotations)).ShouldBeEmpty();
        (await SendAsync(admin, HttpMethod.Post, Assignments, Assignment(team, otherRotation.Id.ToString(), "A"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Assignments}?shiftRotationId={otherRotation.Id}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // A version of B in a position does not exist here, alone or beside one of A.
        (await SendAsync(admin, HttpMethod.Post, Rotations, Draft("Mixta", TwoDays(otherVersion), ("A", 0)))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Rotations, Draft("Mixta", [Shift(shift.Version, "Mon"), Shift(otherVersion, "Mon"), JsonValue.Create("Rest")], ("A", 0))))
            .Status.ShouldBe(HttpStatusCode.NotFound);
        Ids(await PageAsync(admin, Rotations)).ShouldBeEmpty();

        // B's rotation is as it was.
        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.ShiftRotation WHERE Status = 'Active' AND UpdatedAtUtc IS NULL;")).ShouldBe(1);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.ScheduleAssignment;")).ShouldBe(0);
    }

    [Fact]
    public async Task SEC_029_the_rotations_are_read_with_policy_view_and_written_with_policy_manage_over_the_whole_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hrOfASite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.CreateVersion7());
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        using var employee = await PersonAsync(identity, api, Roles.Employee);
        var shift = await ShiftAsync(admin, "MANANA", Morning);
        var rotation = await CreatedAsync(admin, Draft("Planta", TwoDays(shift.Version), ("A", 0)));
        var path = $"{Rotations}/{Id(rotation)}";
        var etag = (string)rotation["etag"]!;

        // A scoped human resources reads them and does not write them (SUPUESTO, as the templates); the auditor reads; payroll and the worker do not.
        foreach (var reader in new[] { hrOfASite, auditor })
        {
            (await SendAsync(reader, HttpMethod.Get, Rotations)).Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(reader, HttpMethod.Get, path)).Status.ShouldBe(HttpStatusCode.OK);
        }

        var (scoped, scopedBody, _, _) = await SendAsync(hrOfASite, HttpMethod.Post, Rotations, Draft("Otra", TwoDays(shift.Version), ("A", 0)));
        scoped.ShouldBe(HttpStatusCode.Forbidden);
        ((string?)scopedBody["code"]).ShouldBe("Forbidden");
        (await SendAsync(hrOfASite, HttpMethod.Put, path, Edit("Planta", "Inactive", ("A", 0)), etag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(auditor, HttpMethod.Post, Rotations, Draft("Otra", TwoDays(shift.Version), ("A", 0)))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(auditor, HttpMethod.Put, path, Edit("Planta", "Inactive", ("A", 0)), etag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, Rotations)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(employee, HttpMethod.Get, path)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Nothing was written by the refused requests.
        Ids(await PageAsync(admin, Rotations)).ShouldBe([Id(rotation)]);
        (await SendAsync(admin, HttpMethod.Get, path)).ETag.ShouldBe(etag);
    }

    [Fact]
    public async Task RF_TUR_003_CA1_a_worker_whose_team_follows_crew_B_of_a_rotation_has_the_version_of_the_shift_of_each_day_in_the_context_of_the_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (morning, afternoon, night) = await ThreeShiftsAsync(admin);
        var (team, ana) = await WorkerInTeamAsync(identity.Database, TestDatabase.TenantA);
        var rotation = await CreatedAsync(admin, Draft("Planta", ThreeWeeks(morning, afternoon, night), ("A", 0), ("B", 7), ("C", 14)));
        var (assigned, assignment, _, _) = await SendAsync(admin, HttpMethod.Post, Assignments, Assignment(team, Id(rotation), "B", "2027-01-04"));
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        var assignmentId = Guid.Parse(Id(assignment));

        // RF-TUR-003 CA1: on 8-ene-2027 crew B is on index 14 (position 15), the first night: 22:00 in Mexico City (UTC−6) is 04:00Z.
        var friday = (await ContextAsync(api, ana, new LocalDate(2027, 1, 8))).ShouldNotBeNull();
        friday.Schedule.Kind.ShouldBe(DayKind.Workday);
        friday.Schedule.Unscheduled.ShouldBeFalse();
        var onShift = friday.Schedule.Assignment.ShouldNotBeNull();
        onShift.ShouldBe(new ScheduleAssignmentOfDay(assignmentId, ScheduleAssignmentTarget.Team, team, false, night.Schedule, night.Version, 1, false, "Fixed")
        {
            ShiftRotationId = Guid.Parse(Id(rotation)),
            CrewCode = "B",
            RotationPosition = 14,
        });
        var hours = friday.Schedule.Scheduled.ShouldNotBeNull();
        (hours.ExpectedStart, hours.ExpectedEnd).ShouldBe((Instant.FromUtc(2027, 1, 9, 4, 0), Instant.FromUtc(2027, 1, 9, 11, 0)));
        friday.Schedule.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night);

        // Index 15 of crew B is the next night; Wednesday 20-ene its first rest of the week (RN-041), with no version.
        (await ContextAsync(api, ana, new LocalDate(2027, 1, 9))).ShouldNotBeNull().Schedule.Assignment!.RotationPosition.ShouldBe(15);
        var rest = (await ContextAsync(api, ana, new LocalDate(2027, 1, 20))).ShouldNotBeNull();
        rest.Schedule.Kind.ShouldBe(DayKind.RestDay);
        rest.Schedule.Scheduled.ShouldBeNull();
        (rest.Schedule.Assignment!.VersionId, rest.Schedule.Assignment.WorkScheduleId, rest.Schedule.Assignment.TemplateKind, rest.Schedule.Assignment.RotationPosition)
            .ShouldBe((null, null, null, 5));

        // Before the assignment, nothing governs the day (RN-044).
        (await ContextAsync(api, ana, new LocalDate(2027, 1, 3))).ShouldNotBeNull().Schedule.Unscheduled.ShouldBeTrue();
    }

    /// <summary>Three templates of Monday to Friday, morning, afternoon and night, with the version of each.</summary>
    private static async Task<(ShiftTemplate Morning, ShiftTemplate Afternoon, ShiftTemplate Night)> ThreeShiftsAsync(HttpClient admin) =>
        (await ShiftAsync(admin, "MANANA", Morning), await ShiftAsync(admin, "TARDE", Afternoon), await ShiftAsync(admin, "NOCHE", Night));

    /// <summary>A template of Monday to Friday created through the API, and its first version read back.</summary>
    private static async Task<ShiftTemplate> ShiftAsync(HttpClient admin, string code, string day)
    {
        var schedule = await DayContextTests.TemplateAsync(admin, code, day);
        var (_, body, _, _) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/work-schedules/{schedule}");
        return new ShiftTemplate(schedule, Guid.Parse((string)body["versions"]![0]!["id"]!));
    }

    /// <summary>The version of a template without schedule (RN-044), which has no day to work.</summary>
    private static async Task<Guid> UnscheduledAsync(HttpClient admin)
    {
        var schedule = await DayContextTests.PostIdAsync(
            admin, "/api/v1/work-schedules", new JsonObject { ["code"] = "CONF", ["name"] = "Confianza", ["kind"] = "Unscheduled", ["validFrom"] = "2026-01-05" });
        var (_, body, _, _) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/work-schedules/{schedule}");
        return Guid.Parse((string)body["versions"]![0]!["id"]!);
    }

    /// <summary>The 21 days of RF-TUR-003 CA1: five mornings, two rests, five afternoons, two rests, five nights, two rests, each the Monday of its version.</summary>
    private static List<JsonNode?> ThreeWeeks(ShiftTemplate morning, ShiftTemplate afternoon, ShiftTemplate night) =>
        [.. new[] { morning, afternoon, night }.SelectMany(static shift => Enumerable.Range(0, 5).Select(_ => (JsonNode?)Shift(shift.Version, "Mon")).Concat(Rests(2)))];

    private static List<JsonNode?> TwoDays(Guid version) => [Shift(version, "Mon"), JsonValue.Create("Rest")];

    private static JsonObject Shift(Guid version, string day) => new JsonObject { ["workScheduleVersionId"] = version.ToString(), ["day"] = day };

    private static IEnumerable<JsonNode?> Rests(int count) => Enumerable.Range(0, count).Select(static _ => (JsonNode?)JsonValue.Create("Rest"));

    private static JsonObject Draft(string name, List<JsonNode?> positions, params (string Code, int Offset)[] crews) => new()
    {
        ["name"] = name,
        ["anchorDate"] = "2027-01-01",
        ["positions"] = new JsonArray([.. positions.Select(static position => position?.DeepClone())]),
        ["crews"] = Crews(crews),
    };

    private static JsonObject Edit(string name, string status, params (string Code, int Offset)[] crews) => new() { ["name"] = name, ["status"] = status, ["crews"] = Crews(crews) };

    private static JsonArray Crews((string Code, int Offset)[] crews) =>
        new([.. crews.Select(static crew => (JsonNode?)new JsonObject { ["crewCode"] = crew.Code, ["offsetDays"] = crew.Offset })]);

    private static List<string> Crews(JsonObject rotation) =>
        [.. rotation["crews"]!.AsArray().Select(static crew => $"{(string)crew!["crewCode"]!}:{(int)crew["offsetDays"]!}")];

    private static JsonObject Assignment(Guid team, string rotation, string? crew, string validFrom = "2027-02-01") => new()
    {
        ["targetType"] = "Team", ["targetId"] = team.ToString(), ["shiftRotationId"] = rotation, ["crewCode"] = crew, ["validFrom"] = validFrom,
    };

    private static string Id(JsonObject resource) => (string)resource["id"]!;

    private static List<string> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => (string)item!["id"]!)];

    private static async Task<JsonObject> CreatedAsync(HttpClient client, JsonObject draft)
    {
        var (status, body, _, _) = await SendAsync(client, HttpMethod.Post, Rotations, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body;
    }

    private static async Task<JsonObject> PageAsync(HttpClient client, string path)
    {
        var (status, body, _, _) = await SendAsync(client, HttpMethod.Get, path);
        status.ShouldBe(HttpStatusCode.OK, $"{path}: {body.ToJsonString()}");
        return body;
    }

    private static async Task ExpectInvalidAsync(HttpClient client, JsonObject body, string field, HttpMethod? method = null, string path = Rotations, string? ifMatch = null)
    {
        var (status, reply, _, _) = await SendAsync(client, method ?? HttpMethod.Post, path, body, ifMatch);
        status.ShouldBe(HttpStatusCode.BadRequest, $"{field}: {reply.ToJsonString()}");
        reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], field);
    }

    /// <summary>The context of the day through the public contract, in a tenant scope as another module or a job reads it.</summary>
    private static async Task<DayContext?> ContextAsync(ApiServer api, Guid employee, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        return await scope.ServiceProvider.GetRequiredService<ISchedulingQueries>().GetDayContextAsync(EmployeeId.From(employee), date, Token);
    }

    /// <summary>A template of the tenant with a version of Monday 06–14 from 2026-01-05 (as the owner, through RLS), and the id of that version.</summary>
    private static async Task<Guid> VersionRowAsync(TestDatabase database, TenantId tenant, string status)
    {
        var id = Guid.CreateVersion7();
        var version = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status) VALUES (@id, @tenant, @code, N'Turno', 'Fixed', @status);
            INSERT INTO sched.WorkScheduleVersion (Id, TenantId, WorkScheduleId, VersionNumber, ValidFrom, DefinitionJson, ScheduledWorkdayType, WeeklyScheduledMinutes)
            VALUES (@version, @tenant, @id, 1, '2026-01-05', @definition, 'Day', 480);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", "ROT-" + Random(12));
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@definition", """{"days":{"Mon":""" + Morning + "}}");
        await command.ExecuteNonQueryAsync(Token);
        return version;
    }

    /// <summary>An active rotation of two days of the tenant with crew A, naming <paramref name="version"/> (as the owner, through RLS), with its ETag.</summary>
    private static async Task<(Guid Id, string ETag)> RotationRowAsync(TestDatabase database, TenantId tenant, Guid version)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @row TABLE (RowVersion binary(8));
            INSERT INTO sched.ShiftRotation (Id, TenantId, Name, CycleLengthDays, AnchorDate, PositionsJson, Status)
            OUTPUT inserted.RowVersion INTO @row
            VALUES (@id, @tenant, N'Ajena', 2, '2027-01-01', @positions, 'Active');
            INSERT INTO sched.ShiftRotationCrew (TenantId, ShiftRotationId, CrewCode, OffsetDays) VALUES (@tenant, @id, 'A', 0);
            SELECT RowVersion FROM @row;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@positions", $$"""[{"workScheduleVersionId":"{{version}}","day":"Mon"},"Rest"]""");
        var row = (byte[])(await command.ExecuteScalarAsync(Token))!;
        return (id, Jornada.Infrastructure.Http.EntityTags.Format(row));
    }

    /// <summary>An active team of the tenant (as the owner, through RLS).</summary>
    private static async Task<Guid> TeamAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@id, @tenant, @name, 'Active');";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@name", "Equipo " + Random(6));
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>
    /// A worker of the tenant (as the owner, through RLS): Ana, at employer Alfa and adscribed to a work site in Mexico City since 2026, in team Planta from
    /// 1-ene-2027.
    /// </summary>
    private static async Task<(Guid Team, Guid Employee)> WorkerInTeamAsync(TestDatabase database, TenantId tenant)
    {
        var (alfa, site, team, ana) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES (@alfa, @tenant, N'Alfa', @rfc, 'Moral', 'Federal', N'{}', 'Active');
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@site, @tenant, @code, N'Planta CDMX', 'Office', N'{}', 'America/Mexico_City', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @site, @alfa, '2026-01-01');
            INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@team, @tenant, @name, 'Active');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@ana, @tenant, N'Ana', N'Zamora', N'Ana', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @ana, @alfa, 'E-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo) VALUES (NEWID(), @tenant, @ana, @site, '2026-01-01', NULL);
            INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom) VALUES (@tenant, @team, @ana, '2027-01-01');
            """;
        var suffix = Random(12);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", alfa);
        command.Parameters.AddWithValue("@site", site);
        command.Parameters.AddWithValue("@team", team);
        command.Parameters.AddWithValue("@ana", ana);
        command.Parameters.AddWithValue("@rfc", "ALF990101" + suffix[..3]);
        command.Parameters.AddWithValue("@code", "CDMX-" + suffix[..8]);
        command.Parameters.AddWithValue("@name", "Planta " + suffix[..6]);
        await command.ExecuteNonQueryAsync(Token);
        return (team, ana);
    }

    private static string Random(int length) =>
        string.Create(length, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    private static async Task<object?> ScalarAsync(SqlConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        return await command.ExecuteScalarAsync(Token);
    }

    private static Task<ApiServer> StartAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, static services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(Today))));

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

    /// <summary>
    /// A request: a POST carries an <c>Idempotency-Key</c> (a fresh one unless <paramref name="key"/>), a change its <c>If-Match</c> when given. Its status,
    /// its body, its <c>ETag</c> and its <c>Location</c>.
    /// </summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Location)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? ifMatch = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var etag = response.Headers.TryGetValues("ETag", out var values) ? values.Single() : null;
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), etag, response.Headers.Location?.OriginalString);
    }

    /// <summary>A template and the version of it a shift names.</summary>
    private sealed record ShiftTemplate(Guid Schedule, Guid Version);

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
