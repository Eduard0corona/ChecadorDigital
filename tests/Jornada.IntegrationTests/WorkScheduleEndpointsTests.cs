using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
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
/// The schedule templates through the API (BLK-F1-004 part 4b; RF-TUR-001, RF-TUR-006, 07 <c>/work-schedules</c>): real tokens of Jornada.Identity, the
/// endpoints of the Scheduling module in Jornada.Api, the legal parameters of the catalogue, the constraints of <c>sched</c>, its row-level security, the
/// content-immutable versions and the audit log.
/// </summary>
public sealed class WorkScheduleEndpointsTests(SqlServerFixture sql)
{
    private const string Schedules = "/api/v1/work-schedules";

    private const string NineToSix = """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private const string EightToFive = """{"segments":[{"start":"08:00","end":"17:00"}],"breaks":[{"type":"Meal","window":["13:00","14:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    private static readonly string[] SixDays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    private static readonly string[] Monday = ["Mon"];

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    /// <summary>The day the API takes as today: the 60 days of RN-047 never reach a change of the weekly maximum on a later day of the run.</summary>
    private static readonly Instant Today = Instant.FromUtc(2026, 12, 4, 18, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_TUR_001_CA1_nine_to_six_with_an_hour_to_eat_from_monday_to_friday_schedules_eight_hours_a_day_and_forty_a_week()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);

        var (created, schedule, location) = await SendAsync(admin, HttpMethod.Post, Schedules, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)));
        created.ShouldBe(HttpStatusCode.Created, schedule.ToJsonString());
        var id = (string)schedule["id"]!;
        location.ShouldBe($"{Schedules}/{id}");
        ((string?)schedule["code"]).ShouldBe("OFICINA");
        ((string?)schedule["kind"]).ShouldBe("Fixed");
        ((string?)schedule["status"]).ShouldBe("Active");
        var version = schedule["versions"]!.AsArray().ShouldHaveSingleItem()!;
        ((int)version["versionNumber"]!).ShouldBe(1);
        ((string?)version["validFrom"]).ShouldBe("2027-01-04");
        ((string?)version["validTo"]).ShouldBeNull();
        ((string?)version["scheduledWorkdayType"]).ShouldBe("Day");
        ((int)version["weeklyScheduledMinutes"]!).ShouldBe(2400, "40 h: the hour to eat outside the workplace does not count (RN-040)");
        version["dailyScheduledMinutes"]!.ToJsonString().ShouldBe("""{"Mon":480,"Tue":480,"Wed":480,"Thu":480,"Fri":480}""");
        ((string?)version["definition"]!["days"]!["Fri"]!["breaks"]![0]!["type"]).ShouldBe("Meal", "the definition comes back as it was given");

        // The auditor reads (Policy.View) what the administrator wrote.
        var (read, again, _) = await SendAsync(auditor, HttpMethod.Get, $"{Schedules}/{id}");
        read.ShouldBe(HttpStatusCode.OK);
        again.ToJsonString().ShouldBe(schedule.ToJsonString());

        // The type is the most restrictive of the days worked, with the night window and the threshold of the catalogue (RN-045, invariant 7): an evening
        // of 15:00 to 22:30 has 2.5 h of night, a mixed workday.
        var evenings = Days(Weekdays, """{"segments":[{"start":"15:00","end":"22:30"}]}""");
        evenings["days"]!["Sat"] = JsonNode.Parse("""{"segments":[{"start":"09:00","end":"13:00"}]}""");
        var (mixed, mixedBody, _) = await SendAsync(admin, HttpMethod.Post, Schedules, Draft("VESPERTINO", "WeeklyVariable", "2027-01-04", evenings));
        mixed.ShouldBe(HttpStatusCode.Created, mixedBody.ToJsonString());
        var mixedVersion = mixedBody["versions"]![0]!;
        ((string?)mixedVersion["scheduledWorkdayType"]).ShouldBe("Mixed");
        ((int)mixedVersion["weeklyScheduledMinutes"]!).ShouldBe((5 * 450) + 240);
        mixedVersion["dailyScheduledMinutes"]!.ToJsonString().ShouldBe("""{"Mon":450,"Tue":450,"Wed":450,"Thu":450,"Fri":450,"Sat":240}""");

        // Without hours (RN-044): no definition, no minute, a day workday.
        var (unscheduled, unscheduledBody, _) = await SendAsync(admin, HttpMethod.Post, Schedules, Draft("SIN-HORARIO", "Unscheduled", "2027-01-04", null));
        unscheduled.ShouldBe(HttpStatusCode.Created, unscheduledBody.ToJsonString());
        var none = unscheduledBody["versions"]![0]!;
        none["definition"]!.ToJsonString().ShouldBe("""{"days":{}}""");
        ((int)none["weeklyScheduledMinutes"]!).ShouldBe(0);
        none["dailyScheduledMinutes"]!.ToJsonString().ShouldBe("{}");

        // The list goes by name, with the last version of each one.
        var (listed, page, _) = await SendAsync(auditor, HttpMethod.Get, Schedules);
        listed.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        page["items"]!.AsArray().Select(static item => (string)item!["name"]!).ShouldBe(["Plantilla OFICINA", "Plantilla SIN-HORARIO", "Plantilla VESPERTINO"]);
        ((int)page["items"]![0]!["lastVersion"]!["weeklyScheduledMinutes"]!).ShouldBe(2400);
        var (filtered, unscheduledPage, _) = await SendAsync(auditor, HttpMethod.Get, $"{Schedules}?kind=Unscheduled");
        filtered.ShouldBe(HttpStatusCode.OK);
        unscheduledPage["items"]!.AsArray().Select(static item => (string)item!["code"]!).ShouldBe(["SIN-HORARIO"]);
        var (first, firstPage, _) = await SendAsync(auditor, HttpMethod.Get, $"{Schedules}?limit=2");
        first.ShouldBe(HttpStatusCode.OK);
        var (_, secondPage, _) = await SendAsync(auditor, HttpMethod.Get, $"{Schedules}?limit=2&cursor={Uri.EscapeDataString((string)firstPage["nextCursor"]!)}");
        secondPage["items"]!.AsArray().Select(static item => (string)item!["code"]!).ShouldBe(["VESPERTINO"]);
        ((string?)secondPage["nextCursor"]).ShouldBeNull();
        var (wrongCursor, _, _) = await SendAsync(auditor, HttpMethod.Get, $"{Schedules}?kind=Fixed&cursor={Uri.EscapeDataString((string)firstPage["nextCursor"]!)}");
        wrongCursor.ShouldBe(HttpStatusCode.BadRequest, "a cursor belongs to the filter it was given with");
    }

    [Fact]
    public async Task RF_TUR_001_CA2_an_edit_is_a_new_version_from_a_date_and_the_history_keeps_the_old_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var id = await CreatedIdAsync(hr, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)));
        var versions = $"{Schedules}/{id}/versions";

        var (added, schedule, location) = await SendAsync(hr, HttpMethod.Post, versions, Version("2027-03-01", Days(Weekdays, EightToFive)));
        added.ShouldBe(HttpStatusCode.Created, schedule.ToJsonString());
        location.ShouldBe($"{Schedules}/{id}");
        schedule["versions"]!.AsArray().Select(static version => ((int)version!["versionNumber"]!, (string)version["validFrom"]!, (string?)version["validTo"])).ShouldBe(
        [
            (1, "2027-01-04", "2027-03-01"),
            (2, "2027-03-01", null),
        ]);
        ((string?)schedule["versions"]![0]!["definition"]!["days"]!["Mon"]!["segments"]![0]!["start"]).ShouldBe("09:00", "the old version keeps its hours");
        ((string?)schedule["versions"]![1]!["definition"]!["days"]!["Mon"]!["segments"]![0]!["start"]).ShouldBe("08:00");

        // History is never rewritten: a new version starts after the first day of the last one.
        foreach (var day in new[] { "2027-03-01", "2027-02-01", "2026-12-01" })
        {
            var (conflict, conflictBody, _) = await SendAsync(hr, HttpMethod.Post, versions, Version(day, Days(Weekdays, NineToSix)));
            conflict.ShouldBe(HttpStatusCode.Conflict, day);
            ((string?)conflictBody["code"]).ShouldBe("EffectiveDateConflict", day);
        }

        // A fixed template keeps the same hours every day worked; a version takes its definition by the kind of its template.
        var saturday = Days(Weekdays, NineToSix);
        saturday["days"]!["Sat"] = JsonNode.Parse("""{"segments":[{"start":"09:00","end":"13:00"}]}""");
        await ExpectInvalidAsync(hr, versions, Version("2027-04-05", saturday), "kind");
        await ExpectInvalidAsync(hr, versions, Version("2027-04-05", null), "definition");
        await ExpectInvalidAsync(hr, versions, Version("2027-04-05", JsonNode.Parse("""{"days":{"Mon":{"segments":[{"start":"9:00","end":"18:00"}]}}}""")), "definition.days.Mon.segments[0].start");
        await ExpectInvalidAsync(hr, versions, Version("2027-4-5", Days(Weekdays, NineToSix)), "validFrom");

        var unscheduled = await CreatedIdAsync(hr, Draft("SIN-HORARIO", "Unscheduled", "2027-01-04", null));
        await ExpectInvalidAsync(hr, $"{Schedules}/{unscheduled}/versions", Version("2027-03-01", Days(Weekdays, NineToSix)), "definition");
        var (closed, closedBody, _) = await SendAsync(hr, HttpMethod.Post, $"{Schedules}/{unscheduled}/versions", Version("2027-03-01", null));
        closed.ShouldBe(HttpStatusCode.Created, closedBody.ToJsonString());

        var (missing, missingBody, _) = await SendAsync(hr, HttpMethod.Post, $"{Schedules}/{Guid.CreateVersion7()}/versions", Version("2027-03-01", Days(Weekdays, NineToSix)));
        missing.ShouldBe(HttpStatusCode.NotFound);
        ((string?)missingBody["code"]).ShouldBe("NotFound");

        // Two versions at once: one is saved, the other one is told so; the history never has two open versions.
        var raced = await Task.WhenAll(
            SendAsync(hr, HttpMethod.Post, versions, Version("2027-06-07", Days(Weekdays, NineToSix))),
            SendAsync(hr, HttpMethod.Post, versions, Version("2027-06-07", Days(Weekdays, EightToFive))));
        raced.Select(static reply => reply.Status).Order().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        raced.Single(static reply => reply.Status == HttpStatusCode.Conflict).Body["code"]!.GetValue<string>().ShouldBeOneOf("EffectiveDateConflict", "WorkScheduleBusy");
        var (_, history, _) = await SendAsync(hr, HttpMethod.Get, $"{Schedules}/{id}");
        history["versions"]!.AsArray().Select(static version => (string?)version!["validTo"]).ShouldBe(["2027-03-01", "2027-06-07", null]);

        // The list shows the version that starts last.
        var (_, page, _) = await SendAsync(hr, HttpMethod.Get, $"{Schedules}?kind=Fixed");
        ((int)page["items"]!.AsArray().ShouldHaveSingleItem()!["lastVersion"]!["versionNumber"]!).ShouldBe(3);
    }

    [Fact]
    public async Task A_template_is_refused_field_by_field_and_its_code_is_unique_in_the_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);

        var (refused, body, _) = await SendAsync(admin, HttpMethod.Post, Schedules, new JsonObject { ["code"] = "oficina", ["name"] = " ", ["kind"] = "Rotating", ["validFrom"] = "2027-02-30" });
        refused.ShouldBe(HttpStatusCode.BadRequest);
        ((string?)body["code"]).ShouldBe("ValidationFailed");
        body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["code", "name", "kind", "validFrom"], ignoreOrder: true);
        await ExpectInvalidAsync(admin, Schedules, Draft("FLEX", "Flexible", "2027-01-04", null), "definition");
        await ExpectInvalidAsync(
            admin,
            Schedules,
            Draft("FLEX", "Flexible", "2027-01-04", JsonNode.Parse("""{"flex":{"bandStart":"7:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}}""")),
            "definition.flex.bandStart");
        await ExpectInvalidAsync(admin, Schedules, Draft("OFICINA", "Fixed", "2027-01-04", null), "definition");
        await ExpectInvalidAsync(admin, Schedules, Draft("OFICINA", "Unscheduled", "2027-01-04", Days(Weekdays, NineToSix)), "definition");
        await ExpectInvalidAsync(admin, Schedules, Draft("OFICINA", "Fixed", "2027-01-04", JsonNode.Parse("""{"days":{"Lun":{"segments":[{"start":"09:00","end":"18:00"}]}}}""")), "definition.days.Lun");

        (await SendAsync(admin, HttpMethod.Post, Schedules, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)))).Status.ShouldBe(HttpStatusCode.Created);
        var (taken, takenBody, _) = await SendAsync(admin, HttpMethod.Post, Schedules, Draft("OFICINA", "WeeklyVariable", "2027-02-01", Days(Weekdays, EightToFive)));
        taken.ShouldBe(HttpStatusCode.Conflict);
        ((string?)takenBody["code"]).ShouldBe("DuplicateWorkScheduleCode");
    }

    [Fact]
    public async Task SEC_029_reading_is_for_the_roles_of_policy_view_and_writing_needs_policy_manage_over_the_whole_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hrOfASite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.CreateVersion7());
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        var id = await CreatedIdAsync(admin, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)));

        // A template is an object of the whole tenant: a scoped human resources reads it and does not write it (SUPUESTO of the part 4b).
        (await SendAsync(hrOfASite, HttpMethod.Get, $"{Schedules}/{id}")).Status.ShouldBe(HttpStatusCode.OK);
        var (scoped, scopedBody, _) = await SendAsync(hrOfASite, HttpMethod.Post, Schedules, Draft("OTRA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)));
        scoped.ShouldBe(HttpStatusCode.Forbidden);
        ((string?)scopedBody["code"]).ShouldBe("Forbidden");
        (await SendAsync(hrOfASite, HttpMethod.Post, $"{Schedules}/{id}/versions", Version("2027-03-01", Days(Weekdays, NineToSix)))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The auditor reads and never writes; payroll has no Policy.View.
        (await SendAsync(auditor, HttpMethod.Get, Schedules)).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(auditor, HttpMethod.Post, Schedules, Draft("OTRA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, Schedules)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Nothing was written by the refused requests.
        var (_, page, _) = await SendAsync(admin, HttpMethod.Get, Schedules);
        page["items"]!.AsArray().Select(static item => (string)item!["code"]!).ShouldBe(["OFICINA"]);
        var (_, schedule, _) = await SendAsync(admin, HttpMethod.Get, $"{Schedules}/{id}");
        schedule["versions"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_templates_of_another_tenant_are_not_found_and_their_codes_do_not_collide()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var other = await InsertScheduleAsync(identity.Database, TestDatabase.TenantB, "OFICINA");

        (await SendAsync(admin, HttpMethod.Get, $"{Schedules}/{other}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, $"{Schedules}/{other}/versions", Version("2027-03-01", Days(Weekdays, NineToSix)))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, Schedules)).Body["items"]!.AsArray().Count.ShouldBe(0);

        (await SendAsync(admin, HttpMethod.Post, Schedules, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)))).Status
            .ShouldBe(HttpStatusCode.Created, "a code is unique in its tenant only");
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.WorkScheduleVersion;")).ShouldBe(1, "the other tenant keeps its one version");
    }

    [Fact]
    public async Task A_version_is_content_immutable_only_its_last_day_changes_and_it_is_never_deleted()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        await CreatedIdAsync(admin, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)));

        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE sched.WorkScheduleVersion SET ValidTo = '2027-03-01';")).ShouldBe(1, "closing a version");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE sched.WorkScheduleVersion SET DefinitionJson = N'{\"days\":{}}';")))
                .Number.ShouldBe(230, "no permission on a column outside the list");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE sched.WorkScheduleVersion SET WeeklyScheduledMinutes = 0;")))
                .Number.ShouldBe(230);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM sched.WorkScheduleVersion;"))).Number.ShouldBe(229);
        }

        // The owner has every permission: the trigger keeps the content.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE sched.WorkScheduleVersion SET DefinitionJson = N'{\"days\":{}}';")))
            .Number.ShouldBe(51001);
        (await ScalarAsync(connection, "SELECT WeeklyScheduledMinutes FROM sched.WorkScheduleVersion;")).ShouldBe(2400);
    }

    [Fact]
    public async Task RF_ADM_017_a_new_template_and_a_new_version_are_recorded_once_with_their_person_and_role_and_chained()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (admin, adminId) = await PersonWithIdAsync(identity, api, Roles.TenantAdmin);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (admin)
        using (hr)
        {
            var id = await CreatedIdAsync(admin, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)));

            // A refused command records nothing: its transaction rolls back.
            (await SendAsync(admin, HttpMethod.Post, Schedules, Draft("OFICINA", "Fixed", "2027-01-04", Days(Weekdays, NineToSix)))).Status.ShouldBe(HttpStatusCode.Conflict);
            (await SendAsync(hr, HttpMethod.Post, $"{Schedules}/{id}/versions", Version("2026-12-01", Days(Weekdays, NineToSix)))).Status.ShouldBe(HttpStatusCode.Conflict);

            (await SendAsync(hr, HttpMethod.Post, $"{Schedules}/{id}/versions", Version("2027-03-01", Days(Weekdays, EightToFive)))).Status.ShouldBe(HttpStatusCode.Created);

            var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            rows.Select(static row => (row.Seq, row.Action, row.EntityType, row.ActorKind, row.ActorRole)).ShouldBe(
            [
                (1L, "WorkScheduleCreated", "WorkSchedule", "User", "TenantAdmin"),
                (2L, "WorkScheduleVersionAdded", "WorkSchedule", "User", "HrGeneralist"),
            ]);
            rows.Select(static row => row.ActorUserId).ShouldBe([adminId, hrId]);
            rows.Select(static row => row.EntityId).ShouldBe([id, id]);

            var created = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            created.Select(static change => (string)change!["field"]!).ShouldBe(["code", "name", "kind", "status", "version.1"]);
            var first = created[^1]!;
            first["before"].ShouldBeNull();
            ((string?)first["after"]!["validFrom"]).ShouldBe("2027-01-04");
            ((string?)first["after"]!["definition"]!["days"]!["Mon"]!["segments"]![0]!["end"]).ShouldBe("18:00", "the definition goes as an object");
            ((int)first["after"]!["weeklyScheduledMinutes"]!).ShouldBe(2400);

            var added = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray();
            added.Select(static change => (string)change!["field"]!).ShouldBe(["version.1", "version.2"]);
            added[0]!.ToJsonString().ShouldBe("""{"after":{"validTo":"2027-03-01"},"before":{"validTo":null},"field":"version.1"}""");
            ((string?)added[1]!["after"]!["definition"]!["days"]!["Mon"]!["segments"]![0]!["start"]).ShouldBe("08:00");

            // The entries are the chain of the tenant: their rows rebuild the bytes that verify against its head.
            var verification = AuditChainVerifier.Verify(TenantA, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    [Fact]
    public async Task RF_TUR_002_and_RF_TUR_006_CA2_a_version_that_exceeds_the_law_is_saved_only_with_its_warnings_accepted_and_keeps_them()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (hr)
        {
            // RF-TUR-002 CA1: six days of eight hours in 2027, when the weekly maximum is 46 h.
            var sixByEight = Days(SixDays, """{"segments":[{"start":"08:00","end":"16:00"}]}""");
            var (refused, body, _) = await SendAsync(hr, HttpMethod.Post, Schedules, Draft("SEIS-OCHO", "Fixed", "2027-01-04", sixByEight));
            refused.ShouldBe(HttpStatusCode.BadRequest, body.ToJsonString());
            ((string?)body["code"]).ShouldBe("ScheduleWarningsNotAccepted");
            body["errors"]!["acceptWarnings"]!.AsArray().Select(static message => (string)message!).ShouldBe(["48 h programadas exceden el máximo semanal de 46 h vigente en 2027."]);
            (await SendAsync(hr, HttpMethod.Get, Schedules)).Body["items"]!.AsArray().Count.ShouldBe(0, "nothing is saved until the warnings are accepted");

            var accepted = Draft("SEIS-OCHO", "Fixed", "2027-01-04", sixByEight);
            accepted["acceptWarnings"] = true;
            var (created, schedule, _) = await SendAsync(hr, HttpMethod.Post, Schedules, accepted);
            created.ShouldBe(HttpStatusCode.Created, schedule.ToJsonString());
            var version = schedule["versions"]![0]!;
            var warning = version["warnings"]!.AsArray().ShouldHaveSingleItem()!;
            ((string?)warning["code"]).ShouldBe("WeeklyMaxExceeded");
            ((string?)warning["legalBasis"]).ShouldBe("LFT 59");
            ((string?)warning["day"]).ShouldBeNull();
            ((string?)warning["from"]).ShouldBe("2027-01-04");
            ((string?)warning["message"]).ShouldBe("48 h programadas exceden el máximo semanal de 46 h vigente en 2027.");
            ((string?)version["warningsAcceptedBy"]).ShouldBe(hrId.ToString("D"));
            var id = (string)schedule["id"]!;
            (await SendAsync(hr, HttpMethod.Get, $"{Schedules}/{id}")).Body["versions"]![0]!["warnings"]!.AsArray().Count.ShouldBe(1, "the warnings stay with the version");

            // RF-TUR-002 CA2 and RF-TUR-006 CA2: a day of ten hours and a continuous workday of eight hours without a break.
            var tenHours = Days(Monday, """{"segments":[{"start":"08:00","end":"18:00"}]}""");
            tenHours["days"]!["Tue"] = JsonNode.Parse("""{"segments":[{"start":"07:00","end":"15:00"}],"continuous":true}""");
            var variable = Draft("LARGO", "WeeklyVariable", "2027-01-04", tenHours);
            var (daily, dailyBody, _) = await SendAsync(hr, HttpMethod.Post, Schedules, variable);
            daily.ShouldBe(HttpStatusCode.BadRequest);
            dailyBody["errors"]!["acceptWarnings"]!.AsArray().Select(static message => (string)message!).ShouldBe(
            [
                "El lunes programa 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).",
                "El martes es una jornada continua sin un descanso de al menos 30 minutos (art. 63).",
            ]);

            // A version without warnings has none, and nobody accepted anything.
            var (added, addedBody, _) = await SendAsync(hr, HttpMethod.Post, $"{Schedules}/{id}/versions", Version("2027-03-01", Days(Weekdays, NineToSix)));
            added.ShouldBe(HttpStatusCode.Created, addedBody.ToJsonString());
            addedBody["versions"]![1]!["warnings"]!.AsArray().Count.ShouldBe(0);
            ((string?)addedBody["versions"]![1]!["warningsAcceptedBy"]).ShouldBeNull();

            // The same on a new version (MINOR of #126): refused without acceptWarnings, and the version before keeps its open end.
            var versions = $"{Schedules}/{id}/versions";
            var (refusedVersion, refusedVersionBody, _) = await SendAsync(hr, HttpMethod.Post, versions, Version("2027-05-03", sixByEight));
            refusedVersion.ShouldBe(HttpStatusCode.BadRequest, refusedVersionBody.ToJsonString());
            ((string?)refusedVersionBody["code"]).ShouldBe("ScheduleWarningsNotAccepted");
            refusedVersionBody["errors"]!["acceptWarnings"]!.AsArray().Select(static message => (string)message!).ShouldBe(["48 h programadas exceden el máximo semanal de 46 h vigente en 2027."]);
            var unchanged = (await SendAsync(hr, HttpMethod.Get, $"{Schedules}/{id}")).Body["versions"]!.AsArray();
            unchanged.Count.ShouldBe(2);
            ((string?)unchanged[1]!["validTo"]).ShouldBeNull("the version before closes only when the new one is saved");

            var acceptedVersion = Version("2027-05-03", sixByEight);
            acceptedVersion["acceptWarnings"] = true;
            var (savedVersion, savedVersionBody, _) = await SendAsync(hr, HttpMethod.Post, versions, acceptedVersion);
            savedVersion.ShouldBe(HttpStatusCode.Created, savedVersionBody.ToJsonString());
            ((string?)savedVersionBody["versions"]![1]!["validTo"]).ShouldBe("2027-05-03");
            ((string?)savedVersionBody["versions"]![2]!["warningsAcceptedBy"]).ShouldBe(hrId.ToString("D"));
            ((string?)savedVersionBody["versions"]![2]!["warnings"]!.AsArray().ShouldHaveSingleItem()!["code"]).ShouldBe("WeeklyMaxExceeded");

            // The audit log keeps the validation of each version and who accepted its warnings; the refused requests leave no entry.
            var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            rows.Count.ShouldBe(3);
            var first = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray().Single(static change => (string)change!["field"]! == "version.1")!["after"]!;
            ((string?)first["acceptedWarningsByUserId"]).ShouldBe(hrId.ToString("D"));
            ((string?)first["validationResult"]!["evaluatedTo"]).ShouldBe("2027-03-05", "60 days after the first day, later than today");
            ((string?)first["validationResult"]!["warnings"]![0]!["code"]).ShouldBe("WeeklyMaxExceeded");
            var third = JsonNode.Parse(rows[2].ChangesJson!)!.AsArray().Single(static change => (string)change!["field"]! == "version.3")!["after"]!;
            ((string?)third["acceptedWarningsByUserId"]).ShouldBe(hrId.ToString("D"));
            ((string?)third["validationResult"]!["evaluatedTo"]).ShouldBe("2027-07-02");
            ((string?)third["validationResult"]!["warnings"]![0]!["code"]).ShouldBe("WeeklyMaxExceeded");
        }
    }

    [Fact]
    public async Task RF_TUR_004_a_flexible_template_is_saved_with_its_band_its_target_and_its_days_and_validated_by_RN_047()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);

        // BLK-F2-003 part 3g: the kind Flexible is saved, its definition stored in its canonical form (SUPUESTO 22 and 36), its figures those of its target
        // (SUPUESTO 37 and 38) and its type that of the target from the start of the band (SUPUESTO 39).
        var band = JsonNode.Parse("""{"flex":{"days":["Fri","Thu","Wed","Tue","Mon"],"targetDailyMinutes":480,"bandEnd":"10:00","bandStart":"07:00"}}""");
        var (created, schedule, _) = await SendAsync(admin, HttpMethod.Post, Schedules, Draft("FLEX", "Flexible", "2027-01-04", band));
        created.ShouldBe(HttpStatusCode.Created, schedule.ToJsonString());
        ((string?)schedule["kind"]).ShouldBe("Flexible");
        var version = schedule["versions"]!.AsArray().ShouldHaveSingleItem()!;
        version["definition"]!.ToJsonString().ShouldBe(
            """{"flex":{"bandStart":"07:00","bandEnd":"10:00","coreStart":null,"coreEnd":null,"targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"],"breaks":[]}}""");
        ((string?)version["scheduledWorkdayType"]).ShouldBe("Day");
        ((int)version["weeklyScheduledMinutes"]!).ShouldBe(2400);
        version["dailyScheduledMinutes"]!.ToJsonString().ShouldBe("""{"Mon":480,"Tue":480,"Wed":480,"Thu":480,"Fri":480}""");
        version["warnings"]!.AsArray().Count.ShouldBe(0);
        var id = (string)schedule["id"]!;
        (await SendAsync(admin, HttpMethod.Get, $"{Schedules}?kind=Flexible")).Body["items"]!.AsArray().Select(static item => (string)item!["code"]!).ShouldBe(["FLEX"]);

        // RN-047 of a weekly target (SUPUESTO 40): 48 h in 5 days ask 9.6 h a day, over the 8 h of a day workday, and over the 46 h of 2027.
        var weekly = JsonNode.Parse("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetWeeklyMinutes":2880,"days":["Mon","Tue","Wed","Thu","Fri"]}}""");
        var (refused, refusedBody, _) = await SendAsync(admin, HttpMethod.Post, Schedules, Draft("FLEX-SEMANAL", "Flexible", "2027-01-04", weekly));
        refused.ShouldBe(HttpStatusCode.BadRequest, refusedBody.ToJsonString());
        ((string?)refusedBody["code"]).ShouldBe("ScheduleWarningsNotAccepted");
        refusedBody["errors"]!["acceptWarnings"]!.AsArray().Select(static message => (string)message!).ShouldBe(
        [
            "El objetivo semanal de 48 h en 5 días pide en promedio 9.6 h al día y el máximo diario de una jornada diurna es de 8 h (art. 61).",
            "48 h programadas exceden el máximo semanal de 46 h vigente en 2027.",
        ]);
        var accepted = Draft("FLEX-SEMANAL", "Flexible", "2027-01-04", weekly);
        accepted["acceptWarnings"] = true;
        var (saved, savedBody, _) = await SendAsync(admin, HttpMethod.Post, Schedules, accepted);
        saved.ShouldBe(HttpStatusCode.Created, savedBody.ToJsonString());
        ((int)savedBody["versions"]![0]!["weeklyScheduledMinutes"]!).ShouldBe(2880);
        savedBody["versions"]![0]!["dailyScheduledMinutes"]!.ToJsonString().ShouldBe("{}", "S_d of a weekly target is L_d, a legal value of each date (SUPUESTO 38)");
        savedBody["versions"]![0]!["warnings"]!.AsArray().Select(static warning => (string)warning!["code"]!).ShouldBe(["DailyMaxExceeded", "WeeklyMaxExceeded"]);

        // A version of a flexible template is flexible: segments by day are refused, and a band with core hours is a new version.
        var versions = $"{Schedules}/{id}/versions";
        await ExpectInvalidAsync(admin, versions, Version("2027-03-01", Days(Weekdays, NineToSix)), "definition.flex");
        var core = JsonNode.Parse("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","coreStart":"09:00","coreEnd":"15:00","targetDailyMinutes":450,"days":["Mon","Tue","Wed","Thu","Fri"]}}""");
        var (added, addedBody, _) = await SendAsync(admin, HttpMethod.Post, versions, Version("2027-03-01", core));
        added.ShouldBe(HttpStatusCode.Created, addedBody.ToJsonString());
        ((string?)addedBody["versions"]![1]!["definition"]!["flex"]!["coreStart"]).ShouldBe("09:00");
        ((int)addedBody["versions"]![1]!["weeklyScheduledMinutes"]!).ShouldBe(2250);
        ((string?)addedBody["versions"]![0]!["validTo"]).ShouldBe("2027-03-01");

        // A template of days does not take flex.
        var (fixedRefused, fixedBody, _) = await SendAsync(admin, HttpMethod.Post, Schedules, Draft("FIJO", "Fixed", "2027-01-04", band));
        fixedRefused.ShouldBe(HttpStatusCode.BadRequest);
        fixedBody["errors"]!.AsObject().Select(static error => error.Key).ShouldContain("definition.flex");
    }

    [Fact]
    public async Task A_version_of_a_template_of_days_takes_a_null_or_empty_flex_as_its_template_does()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);

        // MINOR of #405: "flex" null or {} is tolerated by a template of days (ScheduleDefinitionJson), and a new version reads its definition the same way.
        var emptyFlex = Days(Weekdays, NineToSix);
        emptyFlex["flex"] = new JsonObject();
        var nullFlex = Days(Weekdays, EightToFive);
        nullFlex["flex"] = null;
        var id = await CreatedIdAsync(hr, Draft("OFICINA", "Fixed", "2027-01-04", emptyFlex));
        var versions = $"{Schedules}/{id}/versions";

        var (empty, emptyBody, _) = await SendAsync(hr, HttpMethod.Post, versions, Version("2027-03-01", emptyFlex));
        empty.ShouldBe(HttpStatusCode.Created, emptyBody.ToJsonString());
        var (none, noneBody, _) = await SendAsync(hr, HttpMethod.Post, versions, Version("2027-04-05", nullFlex));
        none.ShouldBe(HttpStatusCode.Created, noneBody.ToJsonString());
        noneBody["versions"]!.AsArray().Count.ShouldBe(3);
        ((string?)noneBody["versions"]![2]!["definition"]!["days"]!["Mon"]!["segments"]![0]!["start"]).ShouldBe("08:00");

        // A flex with content is still a flexible schedule, refused on a template of days.
        var band = Days(Weekdays, NineToSix);
        band["flex"] = JsonNode.Parse("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}""");
        var (refused, refusedBody, _) = await SendAsync(hr, HttpMethod.Post, versions, Version("2027-05-03", band));
        refused.ShouldBe(HttpStatusCode.BadRequest, refusedBody.ToJsonString());

        // The flex with content makes the version flexible (HasFlex), so the reader of a flexible schedule refuses its segments by day. Were that flex read
        // as one of a template of days, the refusal would be on "definition.flex" instead (MINOR 4910472283 of #406).
        refusedBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["definition.days"]);
    }

    private static JsonObject Draft(string code, string kind, string validFrom, JsonNode? definition)
    {
        var draft = new JsonObject { ["code"] = code, ["name"] = $"Plantilla {code}", ["kind"] = kind, ["validFrom"] = validFrom };
        if (definition is not null)
        {
            draft["definition"] = definition.DeepClone();
        }

        return draft;
    }

    private static JsonObject Version(string validFrom, JsonNode? definition)
    {
        var version = new JsonObject { ["validFrom"] = validFrom };
        if (definition is not null)
        {
            version["definition"] = definition.DeepClone();
        }

        return version;
    }

    /// <summary>A definition with the same day on each of <paramref name="days"/>.</summary>
    private static JsonObject Days(string[] days, string day)
    {
        var map = new JsonObject();
        foreach (var name in days)
        {
            map[name] = JsonNode.Parse(day);
        }

        return new JsonObject { ["days"] = map };
    }

    private static async Task<string> CreatedIdAsync(HttpClient client, JsonObject draft)
    {
        var (status, body, _) = await SendAsync(client, HttpMethod.Post, Schedules, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return (string)body["id"]!;
    }

    private static async Task ExpectInvalidAsync(HttpClient client, string path, JsonObject body, string field)
    {
        var (status, reply, _) = await SendAsync(client, HttpMethod.Post, path, body);
        status.ShouldBe(HttpStatusCode.BadRequest, $"{field}: {reply.ToJsonString()}");
        ((string?)reply["code"]).ShouldBe("ValidationFailed", field);
        reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], field);
    }

    private static async Task<string> InsertScheduleAsync(TestDatabase database, TenantId tenant, string code)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status) VALUES (@id, @tenant, @code, N'Ajena', 'Unscheduled', 'Active');
            INSERT INTO sched.WorkScheduleVersion (Id, TenantId, WorkScheduleId, VersionNumber, ValidFrom, DefinitionJson, ScheduledWorkdayType, WeeklyScheduledMinutes)
            VALUES (NEWID(), @tenant, @id, 1, '2027-01-04', N'{"days":{}}', 'Day', 0);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", code);
        await command.ExecuteNonQueryAsync(Token);
        return id.ToString();
    }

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

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c>) and returns its status, body and <c>Location</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> SendAsync(HttpClient client, HttpMethod method, string path, JsonObject? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.ToString());
    }

    /// <summary>A clock stopped at one instant, for what the API takes as today.</summary>
    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
