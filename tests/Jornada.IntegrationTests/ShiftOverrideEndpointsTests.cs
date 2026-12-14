using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The changes of shift by date through the API (BLK-F2-003 part 3f; RF-TUR-003 CA2, RN-040 step 1, RN-041, RN-047, 07
/// <c>/employees/{employeeId}/shift-overrides</c>) and the effective day they give (<see cref="ISchedulingQueries.GetDayContextAsync"/>): real tokens of
/// Jornada.Identity, the endpoints of the Scheduling module in Jornada.Api, the scope of a manager and of a human resources of a work site, the catalogue,
/// the holidays of the catalogue, the row-level security of <c>sched</c> and the audit log.
/// </summary>
public sealed class ShiftOverrideEndpointsTests(SqlServerFixture sql)
{
    private const string NineToSix =
        """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private const string Morning = """{"segments":[{"start":"06:00","end":"14:00"}]}""";

    private const string Night = """{"segments":[{"start":"22:00","end":"05:00"}]}""";

    private const string CatalogueGap =
        "El catálogo normativo no tiene vigentes en esa fecha los parámetros que clasifican y validan la jornada (RN-045, RN-047): elige una fecha posterior.";

    private const string NotPlaced = "El trabajador no tiene relación laboral y adscripción vigentes ese día: elige un día en que las tenga.";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    /// <summary>The day the API takes as today, a Monday: the changes of these tests fall around it.</summary>
    private static readonly Instant Today = Instant.FromUtc(2027, 1, 4, 18, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_TUR_003_CA2_a_change_of_shift_applies_only_that_day_and_is_audited()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (hr)
        {
            var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
            var office = await ShiftAsync(hr, "OFI", NineToSix);
            var night = await ShiftAsync(hr, "NOCHE", Night);
            await AssignAsync(hr, world.Ana, office.Schedule);

            // Wednesday 6-ene-2027: Ana works the night shift of another template instead of her 09:00 to 18:00.
            var key = Guid.NewGuid().ToString();
            var draft = Draft("2027-01-06", Shift(night.Version, "Mon"), reason: "Cubre la noche");
            var (status, created, location) = await SendAsync(hr, HttpMethod.Post, Path(world.Ana), draft, key);
            status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
            location.ShouldBe($"{Path(world.Ana)}?from=2027-01-06&to=2027-01-06");
            ((string?)created["employeeId"], (string?)created["workdayDate"], (bool)created["isHolidayWorkDesignation"]!, (string?)created["reason"])
                .ShouldBe((world.Ana.ToString(), "2027-01-06", false, "Cubre la noche"));
            created["definition"]!.ToJsonString().ShouldBe($$"""{"workScheduleVersionId":"{{night.Version}}","day":"Mon"}""");
            created["warnings"]!.AsArray().ShouldBeEmpty("seven hours of night within a week of 39 h warn of nothing");

            // The same Idempotency-Key gives back the same change (07 §1.4).
            var (replayed, replay, _) = await SendAsync(hr, HttpMethod.Post, Path(world.Ana), draft, key);
            replayed.ShouldBe(HttpStatusCode.Created);
            Id(replay).ShouldBe(Id(created));

            // RN-040 step 1: the change wins on its day, with the assignment it replaces still known; 22:00 in Mexico City (UTC−6) is 04:00Z.
            var wednesday = (await ContextAsync(api, world.Ana, new LocalDate(2027, 1, 6))).ShouldNotBeNull().Schedule;
            wednesday.Override.ShouldBe(new ShiftOverrideOfDay(Guid.Parse(Id(created)), night.Schedule, night.Version, 1, "Fixed", false));
            (wednesday.WorkScheduleId, wednesday.VersionId).ShouldBe((night.Schedule, night.Version));
            wednesday.Assignment.ShouldNotBeNull().WorkScheduleId.ShouldBe(office.Schedule);
            (wednesday.Kind, wednesday.Unscheduled).ShouldBe((DayKind.Workday, false));
            var hours = wednesday.Scheduled.ShouldNotBeNull();
            (hours.ExpectedStart, hours.ExpectedEnd).ShouldBe((Instant.FromUtc(2027, 1, 7, 4, 0), Instant.FromUtc(2027, 1, 7, 11, 0)));
            wednesday.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night);

            // RF-TUR-003 CA2: only that day. The day before and the day after keep 09:00 of the template (15:00Z).
            foreach (var other in new[] { new LocalDate(2027, 1, 5), new LocalDate(2027, 1, 7) })
            {
                var schedule = (await ContextAsync(api, world.Ana, other)).ShouldNotBeNull().Schedule;
                schedule.Override.ShouldBeNull(other.ToString());
                (schedule.WorkScheduleId, schedule.VersionId).ShouldBe((office.Schedule, office.Version));
                schedule.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(other.At(new LocalTime(15, 0)).InUtc().ToInstant());
            }

            Ids(await PageAsync(hr, $"{Path(world.Ana)}?from=2027-01-01&to=2027-01-31")).ShouldBe([Id(created)]);

            // And audited (RF-ADM-017): one entry with its author, what it schedules and the validation of RN-047; the reason only as a digest; chained.
            var row = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
                .Where(static row => row.EntityType == "ShiftOverride").ShouldHaveSingleItem();
            (row.Action, row.ActorRole, row.ActorUserId, row.EntityId).ShouldBe(("ShiftOverrideCreated", "HrGeneralist", hrId, Id(created)));
            var changes = JsonNode.Parse(row.ChangesJson!)!.AsArray();
            changes.Select(static change => (string)change!["field"]!).ShouldBe(
                ["employeeId", "workdayDate", "definition", "isHolidayWorkDesignation", "reason", "validationResult"]);
            ((string?)changes[0]!["after"], (string?)changes[1]!["after"]).ShouldBe((world.Ana.ToString(), "2027-01-06"));
            ((string?)changes[2]!["after"]!["workScheduleVersionId"]).ShouldBe(night.Version.ToString());
            ((bool)changes[4]!["changed"]!).ShouldBeTrue();
            changes[4]!["digest"].ShouldNotBeNull();
            row.ChangesJson!.ShouldNotContain("Cubre la noche", Case.Insensitive, "no personal value in clear (06 ENT-AuditEntry)");
            ((string?)changes[5]!["after"]!["evaluatedFrom"], (string?)changes[5]!["after"]!["evaluatedTo"]).ShouldBe(("2027-01-06", "2027-01-06"));
            changes[5]!["after"]!["warnings"]!.AsArray().ShouldBeEmpty();

            var all = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            var verification = AuditChainVerifier.Verify(TenantA, all.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    [Fact]
    public async Task RN_040_a_change_of_shift_wins_over_the_position_of_a_rotation_and_a_second_change_of_the_day_is_a_conflict()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var morning = await ShiftAsync(admin, "MANANA", Morning);

        // The team of Ana follows crew A of five mornings and two rests from Monday 4-ene-2027.
        var rotation = new JsonObject
        {
            ["name"] = "Planta",
            ["anchorDate"] = "2027-01-04",
            ["positions"] = new JsonArray([.. Enumerable.Range(0, 5).Select(_ => (JsonNode?)Shift(morning.Version, "Mon")), "Rest", "Rest"]),
            ["crews"] = new JsonArray(new JsonObject { ["crewCode"] = "A", ["offsetDays"] = 0 }),
        };
        var (rotated, rotationBody, _) = await SendAsync(admin, HttpMethod.Post, "/api/v1/shift-rotations", rotation);
        rotated.ShouldBe(HttpStatusCode.Created, rotationBody.ToJsonString());
        var assignment = new JsonObject
        {
            ["targetType"] = "Team", ["targetId"] = world.Team.ToString(), ["shiftRotationId"] = Id(rotationBody), ["crewCode"] = "A", ["validFrom"] = "2027-01-04",
        };
        var (assigned, assignmentBody, _) = await SendAsync(admin, HttpMethod.Post, "/api/v1/schedule-assignments", assignment);
        assigned.ShouldBe(HttpStatusCode.Created, assignmentBody.ToJsonString());

        // Tuesday 5-ene, the second morning of the cycle, becomes rest.
        var (status, created, _) = await SendAsync(admin, HttpMethod.Post, Path(world.Ana), Draft("2027-01-05", JsonValue.Create("Rest")));
        status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
        ((string?)created["definition"]).ShouldBe("Rest");

        var tuesday = (await ContextAsync(api, world.Ana, new LocalDate(2027, 1, 5))).ShouldNotBeNull().Schedule;
        tuesday.Kind.ShouldBe(DayKind.NonWorkingDay, "rest on a shift is an additional free day: the rest day of the week stays on Sunday");
        (tuesday.Scheduled, tuesday.Classification, tuesday.Unscheduled).ShouldBe((null, null, false));
        tuesday.Override.ShouldBe(new ShiftOverrideOfDay(Guid.Parse(Id(created)), null, null, null, null, false));
        (tuesday.WorkScheduleId, tuesday.VersionId).ShouldBe((null, null));
        tuesday.Assignment.ShouldNotBeNull().RotationPosition.ShouldBe(1, "the position of the rotation it replaces on that day");

        // Wednesday 6-ene keeps its morning: 06:00 in Mexico City is 12:00Z.
        var wednesday = (await ContextAsync(api, world.Ana, new LocalDate(2027, 1, 6))).ShouldNotBeNull().Schedule;
        (wednesday.Override, wednesday.Kind, wednesday.VersionId).ShouldBe((null, DayKind.Workday, morning.Version));
        wednesday.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 6, 12, 0));

        // PA-F2-003-5 (conservative): a change is neither replaced nor undone; a second one of the same day is a 409 and the first one stays.
        foreach (var second in new[] { Draft("2027-01-05", Shift(morning.Version, "Mon")), Draft("2027-01-05", JsonValue.Create("Rest")) })
        {
            var (conflict, conflictBody, _) = await SendAsync(admin, HttpMethod.Post, Path(world.Ana), second);
            conflict.ShouldBe(HttpStatusCode.Conflict, conflictBody.ToJsonString());
            ((string?)conflictBody["code"]).ShouldBe("DuplicateShiftOverride");
        }

        Ids(await PageAsync(admin, Path(world.Ana))).ShouldBe([Id(created)]);
        (await ContextAsync(api, world.Ana, new LocalDate(2027, 1, 5))).ShouldNotBeNull().Schedule.Override!.OverrideId.ShouldBe(Guid.Parse(Id(created)));
    }

    [Fact]
    public async Task RN_041_a_shift_on_a_holiday_designates_it_to_be_worked_and_is_evaluated_as_a_programmed_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var morning = await ShiftAsync(admin, "MANANA", Morning);

        // Friday 1-ene-2027 (art. 74 fr. I): a shift on it needs the designation of art. 75, and only a holiday takes one.
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-01", Shift(morning.Version, "Mon")), "isHolidayWorkDesignation");
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-04", Shift(morning.Version, "Mon"), designated: true), "isHolidayWorkDesignation");
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-01", JsonValue.Create("Rest"), designated: true), "isHolidayWorkDesignation");

        var (status, created, _) = await SendAsync(admin, HttpMethod.Post, Path(world.Ana), Draft("2027-01-01", Shift(morning.Version, "Mon"), designated: true));
        status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
        ((bool)created["isHolidayWorkDesignation"]!).ShouldBeTrue();

        var newYear = (await ContextAsync(api, world.Ana, new LocalDate(2027, 1, 1))).ShouldNotBeNull().Schedule;
        (newYear.Kind, newYear.IsHoliday, newYear.DesignatedToWork, newYear.Unscheduled).ShouldBe((DayKind.Holiday, true, true, false));
        newYear.Holidays.ShouldBe([new HolidayOfDay("National", "Statutory", "holiday.new_year", null)]);
        newYear.Scheduled.ShouldNotBeNull("a designated holiday is evaluated as a programmed day (RN-041)").ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 1, 12, 0));
        newYear.Override.ShouldNotBeNull().IsHolidayWorkDesignation.ShouldBeTrue();

        // Rest on Monday 1-feb-2027 (art. 74 fr. II) leaves it a holiday with nothing scheduled.
        (await SendAsync(admin, HttpMethod.Post, Path(world.Ana), Draft("2027-02-01", JsonValue.Create("Rest")))).Status.ShouldBe(HttpStatusCode.Created);
        var february = (await ContextAsync(api, world.Ana, new LocalDate(2027, 2, 1))).ShouldNotBeNull().Schedule;
        (february.Kind, february.DesignatedToWork, february.Scheduled).ShouldBe((DayKind.Holiday, false, null));
    }

    [Fact]
    public async Task RN_047_a_change_that_exceeds_the_weekly_maximum_is_saved_only_with_its_warnings_accepted_and_recorded()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (hr)
        {
            var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
            var office = await ShiftAsync(hr, "OFI", NineToSix);
            var morning = await ShiftAsync(hr, "MANANA", Morning);
            await AssignAsync(hr, world.Ana, office.Schedule);

            // 40 h from Monday 4 to Friday 8 and eight more on Saturday 9-ene-2027: 48 h, over the 46 h of 2027 (art. 59).
            var draft = Draft("2027-01-09", Shift(morning.Version, "Mon"), reason: "Inventario anual");
            var (refused, refusedBody, _) = await SendAsync(hr, HttpMethod.Post, Path(world.Ana), draft);
            refused.ShouldBe(HttpStatusCode.BadRequest, refusedBody.ToJsonString());
            ((string?)refusedBody["code"]).ShouldBe("ScheduleWarningsNotAccepted");
            refusedBody["errors"]!["acceptWarnings"]!.AsArray().Select(static message => (string)message!).ShouldBe(
                ["La semana del lunes 4-ene-2027 programa 48 h y excede el máximo semanal de 46 h vigente en 2027 (art. 59)."]);
            Ids(await PageAsync(hr, Path(world.Ana))).ShouldBeEmpty("nothing is saved until the warnings are accepted (D14)");
            (await ContextAsync(api, world.Ana, new LocalDate(2027, 1, 9))).ShouldNotBeNull().Schedule.Scheduled.ShouldBeNull();

            draft["acceptWarnings"] = true;
            var (status, created, _) = await SendAsync(hr, HttpMethod.Post, Path(world.Ana), draft);
            status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
            var warning = created["warnings"]!.AsArray().ShouldHaveSingleItem()!;
            ((string?)warning["code"], (string?)warning["legalBasis"], (string?)warning["day"], (string?)warning["from"])
                .ShouldBe(("WeeklyMaxExceeded", "LFT 59", null, "2027-01-09"));
            var saturday = (await ContextAsync(api, world.Ana, new LocalDate(2027, 1, 9))).ShouldNotBeNull().Schedule;
            (saturday.Kind, saturday.VersionId).ShouldBe((DayKind.Workday, morning.Version));
            saturday.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 9, 12, 0));

            // The list does not repeat the warnings: they stay in the audit entry, with the person who accepted them.
            var listed = (await PageAsync(hr, Path(world.Ana)))["items"]!.AsArray().ShouldHaveSingleItem()!;
            listed["warnings"].ShouldBeNull();
            var row = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
                .Where(static row => row.EntityType == "ShiftOverride").ShouldHaveSingleItem();
            var changes = JsonNode.Parse(row.ChangesJson!)!.AsArray();
            changes.Select(static change => (string)change!["field"]!).ShouldBe(
                ["employeeId", "workdayDate", "definition", "isHolidayWorkDesignation", "reason", "validationResult", "acceptedWarningsByUserId"]);
            ((string?)changes[5]!["after"]!["warnings"]![0]!["code"]).ShouldBe("WeeklyMaxExceeded");
            ((string?)changes[6]!["after"]).ShouldBe(hrId.ToString());
            row.ChangesJson!.ShouldNotContain("Inventario", Case.Insensitive);

            var all = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            var verification = AuditChainVerifier.Verify(TenantA, all.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    [Fact]
    public async Task SEC_029_a_manager_and_a_human_resources_of_a_work_site_change_the_shifts_of_their_workers_and_the_others_are_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var (managed, managedBody, _) = await SendAsync(
            admin, HttpMethod.Post, $"/api/v1/employees/{world.Ana}/manager", new JsonObject { ["managerEmployeeId"] = world.Mara.ToString(), ["validFrom"] = "2027-01-04" });
        managed.ShouldBe(HttpStatusCode.Created, managedBody.ToJsonString());
        using var mara = await LinkedPersonAsync(identity, api, world.Mara);
        using var hrOfTheSite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", world.Site);
        using var hrOfAnotherSite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.CreateVersion7());
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        using var employee = await PersonAsync(identity, api, Roles.Employee);

        // Mara manages Ana (07: MGR, within the scope): she changes and reads Ana's shifts, and Bruno, who is not her report, does not exist for her.
        var (status, ofAna, _) = await SendAsync(mara, HttpMethod.Post, Path(world.Ana), Draft("2027-01-05", JsonValue.Create("Rest")));
        status.ShouldBe(HttpStatusCode.Created, ofAna.ToJsonString());
        Ids(await PageAsync(mara, Path(world.Ana))).ShouldBe([Id(ofAna)]);
        foreach (var (method, body) in new (HttpMethod, JsonObject?)[] { (HttpMethod.Get, null), (HttpMethod.Post, Draft("2027-01-05", JsonValue.Create("Rest"))) })
        {
            var (hidden, hiddenBody, _) = await SendAsync(mara, method, Path(world.Bruno), body);
            hidden.ShouldBe(HttpStatusCode.NotFound, $"{method}: {hiddenBody.ToJsonString()}");
            ((string?)hiddenBody["code"]).ShouldBe("NotFound");
        }

        // A human resources of their work site reaches both; one of another work site, neither (07 §2.2: 404, never 403 with data).
        var (byHr, ofBruno, _) = await SendAsync(hrOfTheSite, HttpMethod.Post, Path(world.Bruno), Draft("2027-01-06", JsonValue.Create("Rest")));
        byHr.ShouldBe(HttpStatusCode.Created, ofBruno.ToJsonString());
        Ids(await PageAsync(hrOfTheSite, Path(world.Ana))).ShouldBe([Id(ofAna)]);
        (await SendAsync(hrOfAnotherSite, HttpMethod.Get, Path(world.Ana))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hrOfAnotherSite, HttpMethod.Post, Path(world.Ana), Draft("2027-01-07", JsonValue.Create("Rest")))).Status.ShouldBe(HttpStatusCode.NotFound);

        // The auditor reads and does not write; payroll and a worker neither.
        Ids(await PageAsync(auditor, Path(world.Bruno))).ShouldBe([Id(ofBruno)]);
        (await SendAsync(auditor, HttpMethod.Post, Path(world.Ana), Draft("2027-01-07", JsonValue.Create("Rest")))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, Path(world.Ana))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(employee, HttpMethod.Get, Path(world.Ana))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Nothing was written by the refused requests.
        Ids(await PageAsync(admin, Path(world.Ana))).ShouldBe([Id(ofAna)]);
        Ids(await PageAsync(admin, Path(world.Bruno))).ShouldBe([Id(ofBruno)]);
    }

    [Fact]
    public async Task SEC_003_the_workers_and_the_versions_of_another_tenant_are_not_found_nor_used()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var other = await WorldAsync(identity.Database, TestDatabase.TenantB);
        var otherVersion = await VersionRowAsync(identity.Database, TestDatabase.TenantB, "Active");

        // A worker of B does not exist here (07 §2.4: 404, never 403), and a version of B in the body neither.
        (await SendAsync(admin, HttpMethod.Get, Path(other.Ana))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Path(other.Ana), Draft("2027-01-05", JsonValue.Create("Rest")))).Status.ShouldBe(HttpStatusCode.NotFound);
        var (missing, missingBody, _) = await SendAsync(admin, HttpMethod.Post, Path(world.Ana), Draft("2027-01-05", Shift(otherVersion, "Mon")));
        missing.ShouldBe(HttpStatusCode.NotFound, missingBody.ToJsonString());
        ((string?)missingBody["code"]).ShouldBe("NotFound");
        Ids(await PageAsync(admin, Path(world.Ana))).ShouldBeEmpty();

        // Nothing reached B.
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantB);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sched.ShiftOverride;";
        (await command.ExecuteScalarAsync(Token)).ShouldBe(0);
    }

    [Fact]
    public async Task A_change_is_refused_field_by_field_and_by_the_version_and_day_it_names_and_the_list_goes_by_date_in_pages()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var office = await ShiftAsync(admin, "OFI", NineToSix);
        var trusted = await UnscheduledAsync(admin);
        var inactive = await VersionRowAsync(identity.Database, TestDatabase.TenantA, "Inactive");

        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-02-30", JsonValue.Create("Rest")), "workdayDate");
        await ExpectInvalidAsync(admin, world.Ana, new JsonObject { ["workdayDate"] = "2027-01-05" }, "definition");
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-05", Shift(office.Version, "Lun")), "definition.day");
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-05", JsonValue.Create("Descanso")), "definition");
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-05", JsonValue.Create("Rest"), reason: " "), "reason");
        var unknown = Draft("2027-01-05", JsonValue.Create("Rest"));
        unknown["approvedByUserId"] = Guid.CreateVersion7().ToString();
        (await SendAsync(admin, HttpMethod.Post, Path(world.Ana), unknown)).Status.ShouldBe(HttpStatusCode.BadRequest, "who approves is not part of the body");

        // The version exists in the tenant, is of an active fixed or weekly template and works that day; the worker is placed on the day.
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-05", Shift(trusted, "Mon")), "definition.workScheduleVersionId");
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-05", Shift(inactive, "Mon")), "definition.workScheduleVersionId");
        await ExpectInvalidAsync(admin, world.Ana, Draft("2027-01-05", Shift(office.Version, "Sat")), "definition.day");

        // Two refusals of the same field told apart by their message: a day the catalogue does not cover (its parameters start in 2026), and a day the
        // catalogue covers on which the worker is not placed yet (hired on 1-mar-2027).
        await ExpectInvalidAsync(admin, world.Ana, Draft("2025-12-31", JsonValue.Create("Rest")), "workdayDate", CatalogueGap);
        var newcomer = await HiredAsync(identity.Database, TestDatabase.TenantA, world.Site, "2027-03-01");
        await ExpectInvalidAsync(admin, newcomer, Draft("2027-01-05", JsonValue.Create("Rest")), "workdayDate", NotPlaced);

        (await SendAsync(admin, HttpMethod.Post, Path(world.Ana), Draft("2027-01-05", Shift(Guid.CreateVersion7(), "Mon")))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Path(Guid.CreateVersion7()), Draft("2027-01-05", JsonValue.Create("Rest")))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Path(world.Ana), Draft("2027-01-05", JsonValue.Create("Rest")), idempotent: false)).Status
            .ShouldBe((HttpStatusCode)428, "07: K");
        Ids(await PageAsync(admin, Path(world.Ana))).ShouldBeEmpty("only the valid ones are written");

        // Three days of rest, listed by date (07 §1.5, from and to included) in pages of a cursor of that worker and that range.
        List<string> ids = [];
        foreach (var date in new[] { "2027-01-12", "2027-01-05", "2027-01-07" })
        {
            var (status, created, _) = await SendAsync(admin, HttpMethod.Post, Path(world.Ana), Draft(date, JsonValue.Create("Rest")));
            status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
            ids.Add(Id(created));
        }

        var first = await PageAsync(admin, $"{Path(world.Ana)}?limit=2");
        ((JsonArray)first["items"]!).Select(static item => (string)item!["workdayDate"]!).ShouldBe(["2027-01-05", "2027-01-07"]);
        var cursor = (string)first["nextCursor"]!;
        var second = await PageAsync(admin, $"{Path(world.Ana)}?limit=2&cursor={Uri.EscapeDataString(cursor)}");
        Ids(second).ShouldBe([ids[0]]);
        second["nextCursor"].ShouldBeNull();
        Ids(await PageAsync(admin, $"{Path(world.Ana)}?from=2027-01-06&to=2027-01-07")).ShouldBe([ids[2]]);
        Ids(await PageAsync(admin, $"{Path(world.Ana)}?from=2027-01-07&to=2027-01-07")).ShouldBe([ids[2]], "one day is a range");
        Ids(await PageAsync(admin, Path(world.Bruno))).ShouldBeEmpty("the changes of one worker only");
        await ExpectInvalidQueryAsync(admin, $"{Path(world.Ana)}?from=2027-01-08&to=2027-01-07", "to");
        await ExpectInvalidQueryAsync(admin, $"{Path(world.Ana)}?limit=2&from=2027-01-01&cursor={Uri.EscapeDataString(cursor)}", "cursor");
        await ExpectInvalidQueryAsync(admin, $"{Path(world.Bruno)}?limit=2&cursor={Uri.EscapeDataString(cursor)}", "cursor");
        await ExpectInvalidQueryAsync(admin, $"{Path(world.Ana)}?limit=201", "limit");
    }

    private static string Path(Guid employee) => $"/api/v1/employees/{employee}/shift-overrides";

    private static JsonObject Draft(string date, JsonNode? definition, bool? designated = null, string? reason = null)
    {
        var draft = new JsonObject { ["workdayDate"] = date, ["definition"] = definition?.DeepClone() };
        if (designated is { } designation)
        {
            draft["isHolidayWorkDesignation"] = designation;
        }

        if (reason is not null)
        {
            draft["reason"] = reason;
        }

        return draft;
    }

    private static JsonObject Shift(Guid version, string day) => new() { ["workScheduleVersionId"] = version.ToString(), ["day"] = day };

    private static string Id(JsonObject resource) => (string)resource["id"]!;

    private static List<string> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => (string)item!["id"]!)];

    /// <summary>A template of Monday to Friday created through the API, and its first version read back.</summary>
    private static async Task<ShiftTemplate> ShiftAsync(HttpClient admin, string code, string day)
    {
        var schedule = await DayContextTests.TemplateAsync(admin, code, day);
        var (_, body, _) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/work-schedules/{schedule}");
        return new ShiftTemplate(schedule, Guid.Parse((string)body["versions"]![0]!["id"]!));
    }

    /// <summary>The version of a template without schedule (RN-044), which has no day to work.</summary>
    private static async Task<Guid> UnscheduledAsync(HttpClient admin)
    {
        var schedule = await DayContextTests.PostIdAsync(
            admin, "/api/v1/work-schedules", new JsonObject { ["code"] = "CONF", ["name"] = "Confianza", ["kind"] = "Unscheduled", ["validFrom"] = "2026-01-05" });
        var (_, body, _) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/work-schedules/{schedule}");
        return Guid.Parse((string)body["versions"]![0]!["id"]!);
    }

    /// <summary>The template assigned to the worker from Monday 4-ene-2027.</summary>
    private static async Task AssignAsync(HttpClient client, Guid employee, Guid schedule) =>
        await DayContextTests.PostIdAsync(
            client,
            "/api/v1/schedule-assignments",
            new JsonObject { ["targetType"] = "Employee", ["targetId"] = employee.ToString(), ["workScheduleId"] = schedule.ToString(), ["validFrom"] = "2027-01-04" });

    private static async Task<JsonObject> PageAsync(HttpClient client, string path)
    {
        var (status, body, _) = await SendAsync(client, HttpMethod.Get, path);
        status.ShouldBe(HttpStatusCode.OK, $"{path}: {body.ToJsonString()}");
        return body;
    }

    private static async Task ExpectInvalidAsync(HttpClient client, Guid employee, JsonObject body, string field, string? message = null)
    {
        var (status, reply, _) = await SendAsync(client, HttpMethod.Post, Path(employee), body);
        status.ShouldBe(HttpStatusCode.BadRequest, $"{field}: {reply.ToJsonString()}");
        reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], field);
        if (message is not null)
        {
            reply["errors"]![field]!.AsArray().Select(static text => (string?)text).ShouldBe([message], field);
        }
    }

    private static async Task ExpectInvalidQueryAsync(HttpClient client, string path, string field)
    {
        var (status, reply, _) = await SendAsync(client, HttpMethod.Get, path);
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
        command.Parameters.AddWithValue("@code", "SOB-" + Random(12));
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@definition", """{"days":{"Mon":""" + Morning + "}}");
        await command.ExecuteNonQueryAsync(Token);
        return version;
    }

    /// <summary>
    /// The workers of the tenant (as the owner, through RLS): Ana and Bruno, at employer Alfa and adscribed to a work site in Mexico City since 2026, in team
    /// Planta from 1-ene-2027; and Mara, of the same work site, who manages nobody until a test makes her the manager of Ana.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database, TenantId tenant)
    {
        var (alfa, site, team) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var (ana, bruno, mara) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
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
            VALUES (@ana, @tenant, N'Ana', N'Zamora', N'Ana', 1, 0, 'Active'),
                   (@bruno, @tenant, N'Bruno', N'Luna', N'Bruno', 1, 0, 'Active'),
                   (@mara, @tenant, N'Mara', N'Ortiz', N'Mara', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @ana, @alfa, 'E-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @bruno, @alfa, 'E-002', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @mara, @alfa, 'E-003', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @ana, @site, '2026-01-01', NULL),
                   (NEWID(), @tenant, @bruno, @site, '2026-01-01', NULL),
                   (NEWID(), @tenant, @mara, @site, '2026-01-01', NULL);
            INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom) VALUES (@tenant, @team, @ana, '2027-01-01'), (@tenant, @team, @bruno, '2027-01-01');
            """;
        var suffix = Random(12);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", alfa);
        command.Parameters.AddWithValue("@site", site);
        command.Parameters.AddWithValue("@team", team);
        command.Parameters.AddWithValue("@ana", ana);
        command.Parameters.AddWithValue("@bruno", bruno);
        command.Parameters.AddWithValue("@mara", mara);
        command.Parameters.AddWithValue("@rfc", "ALF990101" + suffix[..3]);
        command.Parameters.AddWithValue("@code", "CDMX-" + suffix[..8]);
        command.Parameters.AddWithValue("@name", "Planta " + suffix[..6]);
        await command.ExecuteNonQueryAsync(Token);
        return new World(site, team, ana, bruno, mara);
    }

    /// <summary>A worker of the work site hired, and adscribed to it, on <paramref name="hireDate"/> (as the owner, through RLS), by the employer of the site.</summary>
    private static async Task<Guid> HiredAsync(TestDatabase database, TenantId tenant, Guid site, string hireDate)
    {
        var employee = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@employee, @tenant, N'Lía', N'Soto', N'Lía', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            SELECT NEWID(), @tenant, @employee, EmployerId, 'E-004', @hired, @hired, NULL, NULL, 0, 'Weekly' FROM org.WorkSiteEmployer WHERE WorkSiteId = @site;
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo) VALUES (NEWID(), @tenant, @employee, @site, @hired, NULL);
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@site", site);
        command.Parameters.AddWithValue("@hired", DateOnly.Parse(hireDate, System.Globalization.CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(Token);
        return employee;
    }

    private static string Random(int length) =>
        string.Create(length, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    private static Task<ApiServer> StartAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, static services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(Today))));

    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null) =>
        (await PersonWithIdAsync(identity, api, role, scope, scopeId)).Client;

    private static async Task<(HttpClient Client, Guid Person)> PersonWithIdAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        return (await ClientAsync(identity, api, user), user);
    }

    /// <summary>A person whose membership is linked to <paramref name="employee"/>, with no role assigned: a manager when the worker has reports.</summary>
    private static async Task<HttpClient> LinkedPersonAsync(IdentityServer identity, ApiServer api, Guid employee)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE [identity].TenantMembership SET EmployeeId = @employee WHERE UserId = @user AND TenantId = @tenant;";
            command.Parameters.AddWithValue("@employee", employee);
            command.Parameters.AddWithValue("@user", user);
            command.Parameters.AddWithValue("@tenant", TenantA);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        return await ClientAsync(identity, api, user);
    }

    private static async Task<HttpClient> ClientAsync(IdentityServer identity, ApiServer api, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    /// <summary>A request: a POST carries an <c>Idempotency-Key</c> (a fresh one unless <paramref name="key"/>) unless told not to. Its status, body and <c>Location</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? key = null, bool idempotent = true)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post && idempotent)
        {
            request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.OriginalString);
    }

    /// <summary>A template and its version.</summary>
    private sealed record ShiftTemplate(Guid Schedule, Guid Version);

    /// <summary>The work site and team of the workers, and the workers.</summary>
    private sealed record World(Guid Site, Guid Team, Guid Ana, Guid Bruno, Guid Mara);

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
