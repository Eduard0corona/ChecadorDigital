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
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The context of a worker on a day for other modules (BLK-F1-004 part 4f-1; <see cref="ISchedulingQueries.GetDayContextAsync"/>): the effective work
/// mode (RN-140 without trips or exceptions), the reference zone (RN-002 without trips) and the effective schedule in that zone (RN-040, RN-003, RN-041,
/// RN-048), read through the public contract in a tenant scope, as the verification of a punch or the calculation of the workday would.
/// </summary>
public sealed class DayContextTests(SqlServerFixture sql)
{
    private const string NineToSix =
        """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_context_of_a_day_has_its_mode_the_zone_that_mode_gives_and_the_schedule_converted_in_that_zone()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);

        // Ana, in Tijuana: office 09–18 from 1-mar-2027; hybrid from then with the calendar of Picking, her team (Monday remote).
        var office = await TemplateAsync(admin, "OFI", NineToSix);
        var toAna = await PostIdAsync(
            admin, "/api/v1/schedule-assignments", new JsonObject { ["targetType"] = "Employee", ["targetId"] = world.Ana, ["workScheduleId"] = office, ["validFrom"] = "2027-03-01" });
        var picking = await PostIdAsync(
            admin, "/api/v1/hybrid-patterns", new JsonObject { ["ownerType"] = "Team", ["ownerId"] = world.Picking, ["weekPattern"] = JsonNode.Parse("""{"Mon":"Remote"}"""), ["validFrom"] = "2027-01-04" });
        var hybrid = await PostIdAsync(
            admin, $"/api/v1/employees/{world.Ana}/work-modes", new JsonObject { ["workMode"] = "Hybrid", ["hybridPatternId"] = picking, ["validFrom"] = "2027-03-01" });

        // Monday 8-mar, remote: no telework location exists yet, so the zone of her work site with the alert (RN-002). 09:00 PST is 17:00Z.
        var monday = (await ContextAsync(api, TestDatabase.TenantA, world.Ana, new LocalDate(2027, 3, 8))).ShouldNotBeNull();
        monday.Employee.ShouldBe(EmployeeId.From(world.Ana));
        monday.Date.ShouldBe(new LocalDate(2027, 3, 8));
        monday.ReferenceZone.ShouldBe(new ReferenceZoneOfDay("America/Tijuana", MissingTeleworkLocation: true));
        monday.WorkMode.ShouldBe(new WorkModeOfDay(DayMode.Remote, DayModeSource.TeamPattern, hybrid, "Hybrid", picking, false));
        monday.Schedule.Kind.ShouldBe(DayKind.Workday);
        monday.Schedule.Unscheduled.ShouldBeFalse();
        monday.Schedule.Assignment.ShouldBe(new ScheduleAssignmentOfDay(
            toAna, ScheduleAssignmentTarget.Employee, world.Ana, false, office, monday.Schedule.Assignment!.VersionId, 1, false, "Fixed"));
        var hours = monday.Schedule.Scheduled.ShouldNotBeNull();
        (hours.ExpectedStart, hours.ExpectedEnd).ShouldBe((At("2027-03-08T17:00:00Z"), At("2027-03-09T02:00:00Z")));
        hours.Scheduled.ShouldBe(Duration.FromHours(8), "nine hours minus the meal that does not count (S_d)");
        hours.DeductedBreaks.ShouldBe([new Interval(At("2027-03-08T22:00:00Z"), At("2027-03-08T23:00:00Z"))]);
        hours.Breaks.ShouldBe(
            [new ScheduledBreakOfDay(BreakTypeCode.Meal, new Interval(At("2027-03-08T22:00:00Z"), At("2027-03-08T23:00:00Z")), Duration.FromHours(1), false, false)],
            "each break of the template with its window in the zone of the day, for the calculation of the workday (BLK-F1-017)");
        monday.Schedule.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Day);
        monday.Schedule.Holidays.ShouldBeEmpty();

        // Monday 15-mar, third Monday of March (art. 74 fr. III): remote by her calendar, and a holiday with nothing scheduled.
        var holiday = (await ContextAsync(api, TestDatabase.TenantA, world.Ana, new LocalDate(2027, 3, 15))).ShouldNotBeNull();
        (holiday.WorkMode.Mode, holiday.ReferenceZone.MissingTeleworkLocation).ShouldBe((DayMode.Remote, true));
        (holiday.Schedule.Kind, holiday.Schedule.IsHoliday, holiday.Schedule.DesignatedToWork).ShouldBe((DayKind.Holiday, true, false));
        holiday.Schedule.Holidays.ShouldBe([new HolidayOfDay("National", "Statutory", "holiday.benito_juarez", null)]);
        (holiday.Schedule.Scheduled, holiday.Schedule.Classification).ShouldBe((null, null));

        // Tuesday 16-mar, on site, after Tijuana moved its clocks on 14-mar: 09:00 PDT is 16:00Z (RN-003 converts in the zone of the day).
        var tuesday = (await ContextAsync(api, TestDatabase.TenantA, world.Ana, new LocalDate(2027, 3, 16))).ShouldNotBeNull();
        tuesday.ReferenceZone.ShouldBe(new ReferenceZoneOfDay("America/Tijuana", MissingTeleworkLocation: false));
        tuesday.WorkMode.ShouldBe(new WorkModeOfDay(DayMode.OnSite, DayModeSource.TeamPattern, hybrid, "Hybrid", picking, false));
        tuesday.Schedule.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(At("2027-03-16T16:00:00Z"));

        // Saturday 20-mar: free in her schedule, on site by her calendar.
        var saturday = (await ContextAsync(api, TestDatabase.TenantA, world.Ana, new LocalDate(2027, 3, 20))).ShouldNotBeNull();
        (saturday.Schedule.Kind, saturday.Schedule.Scheduled, saturday.WorkMode.Mode).ShouldBe((DayKind.NonWorkingDay, null, DayMode.OnSite));
    }

    [Fact]
    public async Task A_worker_not_placed_that_day_has_no_context_and_one_without_modes_or_schedule_is_on_site_and_unscheduled()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var other = await WorldAsync(identity.Database, TestDatabase.TenantB);

        // Bruno: hired on 10-mar, adscribed to Tijuana from 12-mar.
        (await ContextAsync(api, TestDatabase.TenantA, world.Bruno, new LocalDate(2027, 3, 9))).ShouldBeNull("before his hire");
        (await ContextAsync(api, TestDatabase.TenantA, world.Bruno, new LocalDate(2027, 3, 11))).ShouldBeNull("hired, but with no adscription there is no zone");

        var first = (await ContextAsync(api, TestDatabase.TenantA, world.Bruno, new LocalDate(2027, 3, 12))).ShouldNotBeNull();
        first.ReferenceZone.ShouldBe(new ReferenceZoneOfDay("America/Tijuana", MissingTeleworkLocation: false));
        first.WorkMode.ShouldBe(new WorkModeOfDay(DayMode.OnSite, DayModeSource.NoAssignment, null, null, null, false));
        (first.Schedule.Unscheduled, first.Schedule.Assignment, first.Schedule.Scheduled).ShouldBe((true, null, null), "sin horario (RN-044)");
        first.Schedule.Kind.ShouldBe(DayKind.Workday);

        // Row-level security: a worker of tenant B is not a worker of tenant A, and an id of nobody is no worker.
        (await ContextAsync(api, TestDatabase.TenantA, other.Ana, new LocalDate(2027, 3, 12))).ShouldBeNull();
        (await ContextAsync(api, TestDatabase.TenantA, Guid.CreateVersion7(), new LocalDate(2027, 3, 12))).ShouldBeNull();

        // And the rows of sched: an assignment of tenant A for every worker of its tenant (no target id) reaches Bruno from 16-mar, and would reach
        // the Ana of tenant B too if the row-level security of sched or the filter of its context let it through.
        using var admin = await AdminAsync(identity, api);
        var office = await TemplateAsync(admin, "ORG", NineToSix);
        var toTenant = await PostIdAsync(
            admin, "/api/v1/schedule-assignments", new JsonObject { ["targetType"] = "Tenant", ["targetId"] = null, ["workScheduleId"] = office, ["validFrom"] = "2027-03-16" });
        var bruno = (await ContextAsync(api, TestDatabase.TenantA, world.Bruno, new LocalDate(2027, 3, 16))).ShouldNotBeNull();
        bruno.Schedule.Assignment.ShouldNotBeNull().AssignmentId.ShouldBe(toTenant, "the assignment of the tenant reaches its workers");

        var elsewhere = (await ContextAsync(api, TestDatabase.TenantB, other.Ana, new LocalDate(2027, 3, 16))).ShouldNotBeNull();
        elsewhere.WorkMode.ShouldBe(new WorkModeOfDay(DayMode.OnSite, DayModeSource.NoAssignment, null, null, null, false));
        (elsewhere.Schedule.Unscheduled, elsewhere.Schedule.Assignment, elsewhere.Schedule.Scheduled).ShouldBe((true, null, null), "nothing of tenant A reaches tenant B");
    }

    private static Instant At(string text) => InstantPattern.General.Parse(text).Value;

    /// <summary>The context of the day through the public contract, in a tenant scope as another module or a job reads it.</summary>
    private static async Task<DayContext?> ContextAsync(ApiServer api, TenantId tenant, Guid employee, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ISchedulingQueries>().GetDayContextAsync(EmployeeId.From(employee), date, Token);
    }

    /// <summary>A fixed template with the day given from Monday to Friday; <paramref name="acceptWarnings"/> accepts the warnings of RN-047 (art. 61).</summary>
    internal static async Task<Guid> TemplateAsync(HttpClient admin, string code, string day, bool acceptWarnings = false)
    {
        var days = new JsonObject();
        foreach (var name in Weekdays)
        {
            days[name] = JsonNode.Parse(day);
        }

        var body = new JsonObject { ["code"] = code, ["name"] = $"Plantilla {code}", ["kind"] = "Fixed", ["validFrom"] = "2026-01-05", ["definition"] = new JsonObject { ["days"] = days } };
        if (acceptWarnings)
        {
            body["acceptWarnings"] = true;
        }

        return await PostIdAsync(admin, "/api/v1/work-schedules", body);
    }

    internal static async Task<Guid> PostIdAsync(HttpClient client, string path, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, text);
        return Guid.Parse((string)JsonNode.Parse(text)!["id"]!);
    }

    internal static async Task<HttpClient> AdminAsync(IdentityServer identity, ApiServer api)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, Roles.TenantAdmin.Code, "Tenant", null);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(
            browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TestDatabase.TenantA.Value.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    /// <summary>
    /// The structure of a tenant with plain SQL (as the owner, through RLS): employer Alfa and Tijuana; team Picking; Ana at Alfa in Tijuana since 2026 and
    /// in Picking from 1-jan-2027; Bruno hired on 10-mar-2027 at Alfa, adscribed to Tijuana from 12-mar.
    /// </summary>
    internal static async Task<World> WorldAsync(TestDatabase database, TenantId tenant)
    {
        var world = new World(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES (@alfa, @tenant, N'Alfa', @rfc, 'Moral', 'Federal', N'{}', 'Active');
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@tijuana, @tenant, @code, N'Tijuana', 'Office', N'{}', 'America/Tijuana', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @tijuana, @alfa, '2026-01-01');
            INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@picking, @tenant, @team, 'Active');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@ana, @tenant, N'Ana', N'Zamora', N'Ana', 1, 0, 'Active'), (@bruno, @tenant, N'Bruno', N'Arias', N'Bruno', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @ana, @alfa, 'E-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @bruno, @alfa, 'E-002', '2027-03-10', '2027-03-10', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @ana, @tijuana, '2026-01-01', NULL), (NEWID(), @tenant, @bruno, @tijuana, '2027-03-12', NULL);
            INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom) VALUES (@tenant, @picking, @ana, '2027-01-01');
            """;
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", world.Alfa);
        command.Parameters.AddWithValue("@tijuana", world.Tijuana);
        command.Parameters.AddWithValue("@picking", world.Picking);
        command.Parameters.AddWithValue("@ana", world.Ana);
        command.Parameters.AddWithValue("@bruno", world.Bruno);
        command.Parameters.AddWithValue("@rfc", "ALF990101" + suffix[..3]);
        command.Parameters.AddWithValue("@code", "TIJ-" + suffix[..8]);
        command.Parameters.AddWithValue("@team", "Picking " + suffix[..6]);
        await command.ExecuteNonQueryAsync(Token);
        return world;
    }

    internal sealed record World(Guid Alfa, Guid Tijuana, Guid Picking, Guid Ana, Guid Bruno);
}
