using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// What a schedule programs for a worker under 18 that art. 177 and 178 of the LFT forbid is blocked, never accepted with its warnings (BLK-F2-003 part
/// 3i; RN-047 row of minors, RN-051): the assignment of a template or of a rotation to the worker or to a group that holds them, a change of shift of the
/// worker and a new version of a template assigned to them, through the API. Real tokens of Jornada.Identity, the endpoints of the Scheduling module in
/// Jornada.Api, the dates of minority of Organization read through its contract, the catalogue and its holidays, the row-level security of <c>org</c> and
/// <c>sched</c>, the transaction of the command (nothing of a refused change is written), the outbox and the audit log.
/// </summary>
public sealed class MinorScheduleEndpointsTests(SqlServerFixture sql)
{
    private const string Assignments = "/api/v1/schedule-assignments";

    private const string SixHours = """{"segments":[{"start":"09:00","end":"15:00"}]}""";

    private const string Morning = """{"segments":[{"start":"06:00","end":"14:00"}]}""";

    private const string OnSunday =
        "El horario programa a un trabajador menor de edad lo que la LFT le prohíbe: trabajo en domingo (art. 178). No se guardó: cambia el horario, sus fechas o "
        + "a quién se asigna.";

    private const string WithoutRest =
        "El horario programa a un trabajador menor de edad lo que la LFT le prohíbe: periodos de trabajo sin el reposo que exige su edad (art. 177). No se guardó: "
        + "cambia el horario, sus fechas o a quién se asigna.";

    /// <summary>A flexible template of 48 h a week from Monday to Friday, entering between 07:00 and 10:00 (RN-043): each day programs its <c>L_d</c>.</summary>
    private const string WeeklyFlexible = """{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetWeeklyMinutes":2880,"days":["Mon","Tue","Wed","Thu","Fri"]}}""";

    private const string Overtime =
        "El horario programa a un trabajador menor de edad lo que la LFT le prohíbe: horas extra (art. 178). No se guardó: cambia el horario, sus fechas o a quién "
        + "se asigna.";

    private const string OnHoliday =
        "El horario programa a un trabajador menor de edad lo que la LFT le prohíbe: trabajo en un día de descanso obligatorio (art. 178). No se guardó: cambia el "
        + "horario, sus fechas o a quién se asigna.";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    /// <summary>The day the API takes as today, Monday 4-ene-2027: the days evaluated reach 60 days after it (RN-047).</summary>
    private static readonly Instant Today = Instant.FromUtc(2027, 1, 4, 18, 0);

    /// <summary>The day Beto turns 18 in these tests: under 18 on every day evaluated from today, an adult from then.</summary>
    private static readonly DateOnly Majority = new(2027, 6, 1);

    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_047_a_template_that_programs_Sunday_for_a_worker_under_18_is_not_assigned_to_them_and_nothing_is_written()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA, Majority);
        var sunday = await TemplateAsync(admin, "DOM", Days(("Sun", SixHours)));
        var office = await TemplateAsync(admin, "OFI", Days([.. Weekdays.Select(static day => (day, SixHours))]));

        // Beto is 17: six hours every Sunday from today is work art. 178 forbids him. 422, with no date and no name of him in the problem.
        var (status, problem, _) = await SendAsync(admin, HttpMethod.Post, Assignments, Assignment("Employee", world.Beto, sunday, "2027-01-04"));
        ExpectBlocked(status, problem, OnSunday);
        (await CountAsync(identity.Database, "sched.ScheduleAssignment")).ShouldBe(0, "the assignment saved to be evaluated is rolled back");
        (await CountAsync(identity.Database, "outbox.OutboxMessage WHERE Type = 'ScheduleAssignmentChangedV1'")).ShouldBe(0, "and the event that would announce it");
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static row => row.EntityType == "ScheduleAssignment").ShouldBeEmpty();

        // The same template is assigned to an adult, and to Beto from the day he turns 18; a lawful template is assigned to him while he is 17.
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Ana, sunday, "2027-01-04"));
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Beto, sunday, "2027-06-01"));
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Beto, office, "2027-01-04", "2027-06-01"));
        (await CountAsync(identity.Database, "sched.ScheduleAssignment")).ShouldBe(3);
    }

    [Fact]
    public async Task RN_047_a_template_or_a_rotation_assigned_to_a_group_that_holds_a_worker_under_18_is_blocked_even_with_its_warnings_accepted()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA, Majority);
        var sunday = await TemplateAsync(admin, "DOM", Days(("Sun", SixHours)));
        var (_, morning) = await VersionOfAsync(admin, await TemplateAsync(admin, "MANANA", Days([.. Weekdays.Select(static day => (day, Morning))])));

        // A week of mornings from Monday to Thursday and on Sunday, anchored on Monday 4-ene-2027.
        var rotation = await CreatedAsync(admin, "/api/v1/shift-rotations", new JsonObject
        {
            ["name"] = "Planta",
            ["anchorDate"] = "2027-01-04",
            ["positions"] = new JsonArray([.. Enumerable.Range(0, 4).Select(_ => (JsonNode?)Shift(morning)), "Rest", "Rest", Shift(morning)]),
            ["crews"] = new JsonArray(new JsonObject { ["crewCode"] = "A", ["offsetDays"] = 0 }),
            ["acceptWarnings"] = true,
        });
        var withRotation = Assignment("Team", world.Plant, null, "2027-01-04");
        withRotation.Remove("workScheduleId");
        withRotation["shiftRotationId"] = (string)rotation["id"]!;
        withRotation["crewCode"] = "A";
        withRotation["acceptWarnings"] = true;

        // Team Planta holds Beto, who is 17; the whole tenant holds him too (the expansion of a group, SUPUESTO 78).
        foreach (var draft in new[] { Assignment("Team", world.Plant, sunday, "2027-01-04"), withRotation, Assignment("Tenant", null, sunday, "2027-01-04") })
        {
            var (status, problem, _) = await SendAsync(admin, HttpMethod.Post, Assignments, draft);
            ExpectBlocked(status, problem, OnSunday);
        }

        (await CountAsync(identity.Database, "sched.ScheduleAssignment")).ShouldBe(0);

        // Team Oficina holds adults only: the same template, and then the same rotation, are assigned to it.
        await CreatedAsync(admin, Assignments, Assignment("Team", world.Office, sunday, "2027-01-04", "2027-03-01"));
        var toOffice = withRotation.DeepClone().AsObject();
        toOffice["targetId"] = world.Office.ToString();
        toOffice["validFrom"] = "2027-03-01";
        await CreatedAsync(admin, Assignments, toOffice);
    }

    [Fact]
    public async Task RN_047_a_template_assigned_to_the_work_site_the_employer_or_the_policy_group_of_a_worker_under_18_is_blocked()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA, Majority);
        var group = await PolicyGroupOfAsync(identity.Database, world.Beto);
        var sunday = await TemplateAsync(admin, "DOM", Days(("Sun", SixHours)));
        (string Level, Guid Target)[] levels = [("WorkSite", world.Site), ("Employer", world.Employer), ("PolicyGroup", group)];

        // Beto is 17: adscribed to the work site (EmployeeAssignment), in a labour relation with Alfa (Employment) and a member of the group
        // (PolicyGroupMembership). Each of them reaches him (SUPUESTO 78), so each assignment of six hours on Sunday is refused.
        foreach (var (level, target) in levels)
        {
            var (status, problem, _) = await SendAsync(admin, HttpMethod.Post, Assignments, Assignment(level, target, sunday, "2027-01-04"));
            ExpectBlocked(status, problem, OnSunday);
        }

        (await CountAsync(identity.Database, "sched.ScheduleAssignment")).ShouldBe(0);

        // From the day he turns 18 each level takes the same template.
        foreach (var (level, target) in levels)
        {
            await CreatedAsync(admin, Assignments, Assignment(level, target, sunday, "2027-06-01"));
        }

        (await CountAsync(identity.Database, "sched.ScheduleAssignment")).ShouldBe(3);
    }

    [Fact]
    public async Task RN_047_an_employer_reaches_a_worker_under_18_through_the_last_day_of_their_employment_and_not_after_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);

        // Two employers of the tenant, each with a Beto of 17: one left on Saturday 9-ene-2027, the other leaves on Sunday 10-ene-2027 (the last day
        // worked, included: RF-ADM-015).
        var left = await WorldAsync(identity.Database, TestDatabase.TenantA, Majority, leaves: new DateOnly(2027, 1, 9));
        var leaving = await WorldAsync(identity.Database, TestDatabase.TenantA, Majority, leaves: new DateOnly(2027, 1, 10));
        var sunday = await TemplateAsync(admin, "DOM", Days(("Sun", SixHours)));

        // From Sunday 10-ene-2027 the first employer and the whole tenant no longer reach the first Beto; both still reach the second on that Sunday.
        var dates = new DateInterval(new LocalDate(2027, 1, 10), new LocalDate(2027, 3, 11));
        (await MinorsAsync(api, WorkerReach.Employer, left.Employer, dates)).ShouldBeEmpty();
        (await MinorsAsync(api, WorkerReach.Employer, leaving.Employer, dates)).ShouldBe([leaving.Beto]);
        (await MinorsAsync(api, WorkerReach.Tenant, null, dates)).ShouldBe([leaving.Beto]);

        // On Saturday 9-ene-2027 both are employed.
        (await MinorsAsync(api, WorkerReach.Tenant, null, new DateInterval(new LocalDate(2027, 1, 9), new LocalDate(2027, 3, 11))))
            .ShouldBe([left.Beto, leaving.Beto], ignoreOrder: true);

        // So six hours on Sunday from that day are refused for the second employer, whose Beto works it, and assigned to the first.
        var (status, problem, _) = await SendAsync(admin, HttpMethod.Post, Assignments, Assignment("Employer", leaving.Employer, sunday, "2027-01-10"));
        ExpectBlocked(status, problem, OnSunday);
        await CreatedAsync(admin, Assignments, Assignment("Employer", left.Employer, sunday, "2027-01-10"));
        (await CountAsync(identity.Database, "sched.ScheduleAssignment")).ShouldBe(1);
    }

    [Fact]
    public async Task RN_047_a_change_of_shift_on_Sunday_on_a_holiday_or_with_overtime_of_a_worker_under_18_is_blocked_even_with_its_warnings_accepted()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA, Majority);
        var office = await TemplateAsync(admin, "OFI", Days([.. Weekdays.Select(static day => (day, SixHours))]));
        var (_, version) = await VersionOfAsync(admin, office);
        var (_, nineHours) = await VersionOfAsync(admin, await TemplateAsync(admin, "LARGO", Days(("Mon", """{"segments":[{"start":"08:00","end":"17:00"}]}"""))));
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Ana, office, "2027-01-04"));
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Beto, office, "2027-01-04"));

        // Sunday 10-ene-2027, and Monday 1-feb-2027 (art. 74 fr. II) designated to be worked (art. 75): both forbidden to Beto (art. 178).
        var (onSunday, sundayProblem, _) = await SendAsync(admin, HttpMethod.Post, OverridesOf(world.Beto), Override("2027-01-10", Shift(version)));
        ExpectBlocked(onSunday, sundayProblem, OnSunday);
        var (onHoliday, holidayProblem, _) = await SendAsync(admin, HttpMethod.Post, OverridesOf(world.Beto), Override("2027-02-01", Shift(version), designated: true));
        ExpectBlocked(onHoliday, holidayProblem, OnHoliday);

        // A shift of 9 h on Wednesday 6-ene-2027, one hour over the 8 h of a day (art. 61): overtime, forbidden to him too (art. 178; CP-15).
        var (longer, longerProblem, _) = await SendAsync(admin, HttpMethod.Post, OverridesOf(world.Beto), Override("2027-01-06", Shift(nineHours)));
        ExpectBlocked(longer, longerProblem, Overtime);
        (await CountAsync(identity.Database, "sched.ShiftOverride")).ShouldBe(0);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static row => row.EntityType == "ShiftOverride").ShouldBeEmpty();

        // Rest on a weekday is lawful for him; the same Sunday is a change for an adult with its warnings accepted.
        await CreatedAsync(admin, OverridesOf(world.Beto), Override("2027-01-05", JsonValue.Create("Rest")));
        await CreatedAsync(admin, OverridesOf(world.Ana), Override("2027-01-10", Shift(version)));
        (await CountAsync(identity.Database, "sched.ShiftOverride")).ShouldBe(2);
    }

    [Fact]
    public async Task RN_047_a_new_version_that_programs_Sunday_for_a_worker_under_18_its_template_reaches_is_blocked_and_the_last_version_stays_open()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA, Majority);
        var week = Days([.. Weekdays.Select(static day => (day, SixHours))]);
        var ofBeto = await TemplateAsync(admin, "OFI", week);
        var ofAna = await TemplateAsync(admin, "OFI2", week);
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Beto, ofBeto, "2027-01-04"));
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Ana, ofAna, "2027-01-04"));

        // From Monday 11-ene-2027 the template also works on Sunday.
        var withSunday = Days([.. Weekdays.Select(static day => (day, SixHours)), ("Sun", SixHours)]);
        var draft = new JsonObject { ["validFrom"] = "2027-01-11", ["definition"] = withSunday, ["acceptWarnings"] = true };
        var (status, problem, _) = await SendAsync(admin, HttpMethod.Post, $"/api/v1/work-schedules/{ofBeto}/versions", draft);
        ExpectBlocked(status, problem, OnSunday);
        var (_, template, _) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/work-schedules/{ofBeto}");
        var versions = template["versions"]!.AsArray();
        versions.Count.ShouldBe(1, template.ToJsonString());
        versions[0]!["validTo"].ShouldBeNull("the end the new version gave the last one is rolled back with it");
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static row => row.Action == "WorkScheduleVersionAdded").ShouldBeEmpty();

        // The template of an adult takes the same version.
        var (added, body, _) = await SendAsync(admin, HttpMethod.Post, $"/api/v1/work-schedules/{ofAna}/versions", draft.DeepClone().AsObject());
        added.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
    }

    [Fact]
    public async Task RN_046_the_day_of_a_weekly_flexible_schedule_of_a_worker_under_16_programs_at_most_minors_u16_daily_max_hours_and_is_not_assigned()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA, new DateOnly(2029, 9, 1), sixteen: new DateOnly(2027, 9, 1));
        var flexible = Guid.Parse((string)(await CreatedAsync(admin, "/api/v1/work-schedules", new JsonObject
        {
            ["code"] = "FLEX", ["name"] = "Flexible", ["kind"] = "Flexible", ["validFrom"] = "2026-01-05", ["definition"] = JsonNode.Parse(WeeklyFlexible),
            ["acceptWarnings"] = true,
        }))["id"]!);

        // Beto is 15: with the cap, each day programs 6 h in a row, longer than the 3 h a worker under 16 works without a rest of 1 h (art. 177).
        var (status, problem, _) = await SendAsync(admin, HttpMethod.Post, Assignments, Assignment("Employee", world.Beto, flexible, "2027-01-04"));
        ExpectBlocked(status, problem, WithoutRest);
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Ana, flexible, "2027-01-04"));

        // An assignment written before part 3i (as the owner, through RLS): the day still says what the worker may be programmed (RN-046).
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO sched.ScheduleAssignment (Id, TenantId, TargetType, TargetId, WorkScheduleId, ValidFrom) VALUES (@id, @tenant, 'Employee', @beto, @schedule, '2027-01-04');
                """;
            command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("@tenant", TenantA);
            command.Parameters.AddWithValue("@beto", world.Beto);
            command.Parameters.AddWithValue("@schedule", flexible);
            await command.ExecuteNonQueryAsync(Token);
        }

        var monday = new LocalDate(2027, 1, 11);
        (await ContextAsync(api, world.Beto, monday)).ShouldNotBeNull().Schedule.Scheduled.ShouldNotBeNull().Scheduled.ShouldBe(Duration.FromHours(6));
        (await ContextAsync(api, world.Ana, monday)).ShouldNotBeNull().Schedule.Scheduled.ShouldNotBeNull().Scheduled.ShouldBe(Duration.FromHours(8), "an adult: L_d of a day");
        (await ContextAsync(api, world.Beto, new LocalDate(2027, 9, 6))).ShouldNotBeNull().Schedule.Scheduled.ShouldNotBeNull().Scheduled
            .ShouldBe(Duration.FromHours(8), "from the day he turns 16, his L_d");
    }

    [Fact]
    public async Task A_worker_under_18_of_another_tenant_never_reaches_a_schedule_of_this_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA, majority: null);
        var other = await WorldAsync(identity.Database, TestDatabase.TenantB, Majority);
        var sunday = await TemplateAsync(admin, "DOM", Days(("Sun", SixHours)));

        // Beto of B is 17 and placed in B on every day; this tenant has adults only, so its whole tenant takes the template.
        (await SendAsync(admin, HttpMethod.Post, Assignments, Assignment("Employee", other.Beto, sunday, "2027-01-04"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Assignments, Assignment("Team", other.Plant, sunday, "2027-01-04"))).Status.ShouldBe(HttpStatusCode.NotFound);
        await CreatedAsync(admin, Assignments, Assignment("Tenant", null, sunday, "2027-01-04"));
        await CreatedAsync(admin, Assignments, Assignment("Team", world.Plant, sunday, "2027-01-04"));
        await CreatedAsync(admin, Assignments, Assignment("Employee", world.Beto, sunday, "2027-01-04"));
    }

    private static void ExpectBlocked(HttpStatusCode status, JsonObject problem, string detail)
    {
        status.ShouldBe(HttpStatusCode.UnprocessableEntity, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ScheduleViolatesLaw");
        ((string?)problem["detail"]).ShouldBe(detail, "no date in it, so nothing that would tell the age of the worker (D36)");
        problem.ToJsonString().ShouldNotContain("Beto", Case.Insensitive, "no data of the worker");
        problem.ToJsonString().ShouldNotContain("Ruiz", Case.Insensitive, "no data of the worker");
    }

    private static JsonObject Days(params (string Day, string Definition)[] days)
    {
        var definition = new JsonObject();
        foreach (var (day, hours) in days)
        {
            definition[day] = JsonNode.Parse(hours);
        }

        return new JsonObject { ["days"] = definition };
    }

    private static JsonObject Assignment(string targetType, Guid? target, Guid? schedule, string validFrom, string? validTo = null)
    {
        var draft = new JsonObject
        {
            ["targetType"] = targetType, ["targetId"] = target?.ToString(), ["workScheduleId"] = schedule?.ToString(), ["validFrom"] = validFrom,
        };
        if (validTo is not null)
        {
            draft["validTo"] = validTo;
        }

        return draft;
    }

    private static JsonObject Override(string date, JsonNode? definition, bool designated = false)
    {
        var draft = new JsonObject { ["workdayDate"] = date, ["definition"] = definition, ["acceptWarnings"] = true };
        if (designated)
        {
            draft["isHolidayWorkDesignation"] = true;
        }

        return draft;
    }

    private static JsonObject Shift(Guid version) => new() { ["workScheduleVersionId"] = version.ToString(), ["day"] = "Mon" };

    private static string OverridesOf(Guid employee) => $"/api/v1/employees/{employee}/shift-overrides";

    /// <summary>A group of policies of tenant A that holds <paramref name="employee"/> since 2026 (as the owner, through RLS).</summary>
    private static async Task<Guid> PolicyGroupOfAsync(TestDatabase database, Guid employee)
    {
        var group = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.PolicyGroup (Id, TenantId, Name, Priority, MembershipMode, Status) VALUES (@group, @tenant, @name, 10, 'Manual', 'Active');
            INSERT INTO org.PolicyGroupMembership (TenantId, PolicyGroupId, EmployeeId, ValidFrom, Source) VALUES (@tenant, @group, @employee, '2026-01-01', 'Manual');
            """;
        command.Parameters.AddWithValue("@group", group);
        command.Parameters.AddWithValue("@tenant", TenantA);
        command.Parameters.AddWithValue("@name", "Grupo " + Random(6));
        command.Parameters.AddWithValue("@employee", employee);
        await command.ExecuteNonQueryAsync(Token);
        return group;
    }

    /// <summary>The workers under 18 a level reaches on the dates, through the contract of Organization, in a tenant scope as Scheduling reads them.</summary>
    private static async Task<Guid[]> MinorsAsync(ApiServer api, WorkerReach level, Guid? target, DateInterval dates)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        var minors = await scope.ServiceProvider.GetRequiredService<IMinorWorkers>().ListAsync(level, target, dates, Token);
        return [.. minors.Select(static minor => minor.Employee.Value)];
    }

    /// <summary>The context of the day through the public contract, in a tenant scope as another module or a job reads it.</summary>
    private static async Task<DayContext?> ContextAsync(ApiServer api, Guid employee, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        return await scope.ServiceProvider.GetRequiredService<ISchedulingQueries>().GetDayContextAsync(EmployeeId.From(employee), date, Token);
    }

    /// <summary>A fixed template from 5-ene-2026 created through the API, with the warnings of its days accepted (they are not what these tests are about).</summary>
    private static async Task<Guid> TemplateAsync(HttpClient admin, string code, JsonObject definition)
    {
        var body = new JsonObject
        {
            ["code"] = code, ["name"] = $"Plantilla {code}", ["kind"] = "Fixed", ["validFrom"] = "2026-01-05", ["definition"] = definition.DeepClone(), ["acceptWarnings"] = true,
        };
        return Guid.Parse((string)(await CreatedAsync(admin, "/api/v1/work-schedules", body))["id"]!);
    }

    /// <summary>A template and its first version, read back.</summary>
    private static async Task<(Guid Schedule, Guid Version)> VersionOfAsync(HttpClient admin, Guid schedule)
    {
        var (_, body, _) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/work-schedules/{schedule}");
        return (schedule, Guid.Parse((string)body["versions"]![0]!["id"]!));
    }

    private static async Task<JsonObject> CreatedAsync(HttpClient client, string path, JsonObject body)
    {
        var (status, created, _) = await SendAsync(client, HttpMethod.Post, path, body);
        status.ShouldBe(HttpStatusCode.Created, $"{path}: {created.ToJsonString()}");
        return created;
    }

    /// <summary>The rows of a table (and condition) in tenant A, as the owner through RLS.</summary>
    private static async Task<int> CountAsync(TestDatabase database, string table)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>
    /// The workers of the tenant (as the owner, through RLS), all at employer Alfa and adscribed to a work site in Mexico City since 2026: Ana and Beto in
    /// team Planta, Carla in team Oficina. Beto turns 18 on <paramref name="majority"/> and 16 on <paramref name="sixteen"/>, when given (06
    /// <c>Employee.MajorityDate</c> and <c>Age16Date</c>; never a date of birth), and his employment ends on <paramref name="leaves"/>, when given (the last
    /// day worked, RF-ADM-015).
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database, TenantId tenant, DateOnly? majority, DateOnly? sixteen = null, DateOnly? leaves = null)
    {
        var (alfa, site, plant, office) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var (ana, beto, carla) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES (@alfa, @tenant, N'Alfa', @rfc, 'Moral', 'Federal', N'{}', 'Active');
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@site, @tenant, @code, N'Planta CDMX', 'Office', N'{}', 'America/Mexico_City', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @site, @alfa, '2026-01-01');
            INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@plant, @tenant, @plantName, 'Active'), (@office, @tenant, @officeName, 'Active');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState, Age16Date, MajorityDate)
            VALUES (@ana, @tenant, N'Ana', N'Zamora', N'Ana', 1, 0, 'Active', NULL, NULL),
                   (@beto, @tenant, N'Beto', N'Ruiz', N'Beto', 1, 0, 'Active', @sixteen, @majority),
                   (@carla, @tenant, N'Carla', N'Vega', N'Carla', 1, 0, 'Active', NULL, NULL);
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @ana, @alfa, 'E-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @beto, @alfa, 'E-002', '2026-01-01', '2026-01-01', @leaves, @reason, 0, 'Weekly'),
                   (NEWID(), @tenant, @carla, @alfa, 'E-003', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @ana, @site, '2026-01-01', NULL),
                   (NEWID(), @tenant, @beto, @site, '2026-01-01', NULL),
                   (NEWID(), @tenant, @carla, @site, '2026-01-01', NULL);
            INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom)
            VALUES (@tenant, @plant, @ana, '2026-01-01'), (@tenant, @plant, @beto, '2026-01-01'), (@tenant, @office, @carla, '2026-01-01');
            """;
        var suffix = Random(12);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", alfa);
        command.Parameters.AddWithValue("@site", site);
        command.Parameters.AddWithValue("@plant", plant);
        command.Parameters.AddWithValue("@office", office);
        command.Parameters.AddWithValue("@ana", ana);
        command.Parameters.AddWithValue("@beto", beto);
        command.Parameters.AddWithValue("@carla", carla);
        command.Parameters.AddWithValue("@majority", majority is { } eighteen ? eighteen : DBNull.Value);
        command.Parameters.AddWithValue("@sixteen", sixteen is { } turns16 ? turns16 : DBNull.Value);
        command.Parameters.AddWithValue("@leaves", leaves is { } last ? last : DBNull.Value);
        command.Parameters.AddWithValue("@reason", leaves is null ? DBNull.Value : "Resignation");
        command.Parameters.AddWithValue("@rfc", "ALF990101" + suffix[..3]);
        command.Parameters.AddWithValue("@code", "CDMX-" + suffix[..8]);
        command.Parameters.AddWithValue("@plantName", "Planta " + suffix[..6]);
        command.Parameters.AddWithValue("@officeName", "Oficina " + suffix[..6]);
        await command.ExecuteNonQueryAsync(Token);
        return new World(plant, office, ana, beto, carla, site, alfa);
    }

    private static string Random(int length) =>
        string.Create(length, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    private static Task<ApiServer> StartAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, static services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(Today))));

    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, "Tenant", null);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    /// <summary>A request: a POST carries a fresh <c>Idempotency-Key</c>. Its status, body and <c>Location</c>.</summary>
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
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.OriginalString);
    }

    /// <summary>The teams, the workers, the work site and the employer of a tenant.</summary>
    private sealed record World(Guid Plant, Guid Office, Guid Ana, Guid Beto, Guid Carla, Guid Site, Guid Employer);

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
