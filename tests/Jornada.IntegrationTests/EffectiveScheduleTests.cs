using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The effective schedule of a worker (BLK-F1-004 part 4d-2; RN-040, RN-041, RN-044, RN-048): the assignments, templates and calendars created through
/// the API, the labour relations, adscriptions and teams of Organization (<c>IOrganizationQueries.GetEmployeePlacementsAsync</c>) and the catalogue, read
/// by <see cref="EffectiveSchedules"/> in a tenant scope over the row-level security of <c>sched</c> and <c>org</c>.
/// </summary>
public sealed class EffectiveScheduleTests(SqlServerFixture sql)
{
    private const string Schedules = "/api/v1/work-schedules";
    private const string Assignments = "/api/v1/schedule-assignments";
    private const string Calendars = "/api/v1/holiday-calendars";
    private const string PolicyGroups = "/api/v1/policy-groups";

    private const string NineToSix =
        """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private const string EightToFive =
        """{"segments":[{"start":"08:00","end":"17:00"}],"breaks":[{"type":"Meal","window":["13:00","14:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private const string TenToTwo = """{"segments":[{"start":"10:00","end":"14:00"}]}""";

    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    private static readonly LocalDate First = new(2026, 12, 28);
    private static readonly LocalDate Last = new(2027, 1, 31);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_040_each_day_takes_the_most_specific_assignment_in_force_for_where_the_worker_is_that_day_and_the_version_of_that_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await CalendarsAsync(admin, await WorldAsync(identity.Database, TestDatabase.TenantA));

        // Office 09–18 (from 18-jan, 08–17), part time 10–14 and a template without schedule.
        var office = await TemplateAsync(admin, "OFI", "Fixed", "2026-01-05", Days(NineToSix));
        (await PostAsync(admin, $"{Schedules}/{office}/versions", new JsonObject { ["validFrom"] = "2027-01-18", ["definition"] = Days(EightToFive) })).Status
            .ShouldBe(HttpStatusCode.Created);
        var partTime = await TemplateAsync(admin, "MED", "Fixed", "2026-01-05", Days(TenToTwo));
        var trusted = await TemplateAsync(admin, "CONF", "Unscheduled", "2026-01-05", null);

        var toTenant = await AssignAsync(admin, "Tenant", null, partTime, "2026-06-01");
        var toAlfa = await AssignAsync(admin, "Employer", world.Alfa, office, "2027-01-04");
        var toTijuana = await AssignAsync(admin, "WorkSite", world.Tijuana, trusted, "2027-01-04");
        var toPicking = await AssignAsync(admin, "Team", world.Picking, partTime, "2027-01-11");
        var toPacking = await AssignAsync(admin, "Team", world.Packing, office, "2027-01-18");
        var toAna = await AssignAsync(admin, "Employee", world.Ana, trusted, "2027-01-25", "2027-01-26");

        var ana = await DaysAsync(api, TestDatabase.TenantA, world.Ana);
        ana.Select(static day => day.Date).ShouldBe(Range(First, Last), "Ana is placed every day of the range");
        ana.ShouldAllBe(static day => day.Zone.Id == "America/Merida", "the zone of her work site (RN-002 on site)");

        // Until 3-jan only the tenant governs; 1-jan is a national holiday on one of its days (RN-041).
        Day(ana, 2026, 12, 28).Schedule.ShouldNotBeNull().AssignmentId.ShouldBe(toTenant);
        Minutes(Day(ana, 2026, 12, 28)).ShouldBe(240);
        var newYear = Day(ana, 2027, 1, 1);
        newYear.Schedule.ShouldNotBeNull().AssignmentId.ShouldBe(toTenant);
        newYear.Kind.ShouldBe(DayKind.Holiday);
        newYear.Holidays.ShouldBe([new DayHoliday("National", "Statutory", "holiday.new_year", null)]);
        newYear.Scheduled.ShouldBeNull();

        // From 4-jan, her employer: 09–18 in Mérida (UTC−6) is 15:00Z–00:00Z, 480 min; Saturday free and Sunday rest.
        var monday = Day(ana, 2027, 1, 4);
        monday.Schedule.ShouldBe(new DaySchedule(toAlfa, ScheduleAssignmentTarget.Employer, world.Alfa, false, office, monday.Schedule!.VersionId, 1, false, "Fixed"));
        monday.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 4, 15, 0));
        Minutes(monday).ShouldBe(480);
        monday.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Day);
        Day(ana, 2027, 1, 9).Kind.ShouldBe(DayKind.NonWorkingDay);
        Day(ana, 2027, 1, 10).Kind.ShouldBe(DayKind.RestDay);

        // From 11-jan, her team wins over her employer; 12-jan is a holiday of her work site's calendar.
        Day(ana, 2027, 1, 11).Schedule.ShouldNotBeNull().AssignmentId.ShouldBe(toPicking);
        Minutes(Day(ana, 2027, 1, 11)).ShouldBe(240);
        var local = Day(ana, 2027, 1, 12);
        local.Kind.ShouldBe(DayKind.Holiday);
        local.Holidays.ShouldBe([new DayHoliday("Calendar", "Company", null, world.MeridaCalendar)]);

        // From 18-jan, two teams: the assignment that started last wins, flagged; and it is version 2 of the office, 08–17.
        var tie = Day(ana, 2027, 1, 18).Schedule.ShouldNotBeNull();
        (tie.AssignmentId, tie.Ambiguous, tie.VersionNumber, tie.TemplateKind).ShouldBe((toPacking, true, 2, "Fixed"));
        Day(ana, 2027, 1, 18).Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 18, 14, 0));
        Day(ana, 2027, 1, 19).IsHoliday.ShouldBeFalse("the calendar of Beta is not of her employer");

        // Her own assignment, for one day: no schedule (RN-044), then the team again.
        var own = Day(ana, 2027, 1, 25);
        own.Unscheduled.ShouldBeTrue();
        (own.Schedule!.AssignmentId, own.Schedule.Level, own.Schedule.TemplateKind).ShouldBe((toAna, ScheduleAssignmentTarget.Employee, "Unscheduled"));
        own.Kind.ShouldBe(DayKind.Workday);
        own.Scheduled.ShouldBeNull();
        Day(ana, 2027, 1, 26).Schedule.ShouldNotBeNull().AssignmentId.ShouldBe(toPacking);

        // Bruno is transferred to Beta in Tijuana from 15-jan: his employer's office until then, the template without schedule of Tijuana after, in its zone,
        // and the calendar of Beta is his from then on.
        var bruno = await DaysAsync(api, TestDatabase.TenantA, world.Bruno);
        var lastAtAlfa = Day(bruno, 2027, 1, 14);
        (lastAtAlfa.Schedule!.AssignmentId, lastAtAlfa.Zone.Id).ShouldBe((toAlfa, "America/Merida"));
        var firstAtBeta = Day(bruno, 2027, 1, 15);
        (firstAtBeta.Schedule!.AssignmentId, firstAtBeta.Zone.Id, firstAtBeta.Unscheduled).ShouldBe((toTijuana, "America/Tijuana", true));
        var betaHoliday = Day(bruno, 2027, 1, 19);
        betaHoliday.Kind.ShouldBe(DayKind.Holiday);
        betaHoliday.Holidays.ShouldBe([new DayHoliday("Calendar", "Company", null, world.BetaCalendar)]);
        Day(bruno, 2027, 1, 12).Holidays.ShouldBe([new DayHoliday("Calendar", "Company", null, world.MeridaCalendar)], "on 12-jan he was still in Mérida");
        Day(ana, 2027, 1, 19).Holidays.ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_040_a_group_of_policies_wins_over_the_teams_and_among_the_groups_of_the_worker_with_an_assignment_the_highest_priority_wins()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var office = await TemplateAsync(admin, "OFI", "Fixed", "2026-01-05", Days(NineToSix));
        var partTime = await TemplateAsync(admin, "MED", "Fixed", "2026-01-05", Days(TenToTwo));
        var trusted = await TemplateAsync(admin, "CONF", "Unscheduled", "2026-01-05", null);

        // Ana enters Tiendas (10) and Directivos (1000) on 4-jan, Vendedores (20) on 11-jan, the day she also enters Picking, and Temporada (20) on
        // 18-jan; she leaves Vendedores on 25-jan. Directivos has no schedule of its own.
        var tiendas = await GroupAsync(admin, "Tiendas", 10);
        var directivos = await GroupAsync(admin, "Directivos", 1000);
        var vendedores = await GroupAsync(admin, "Vendedores", 20);
        var temporada = await GroupAsync(admin, "Temporada", 20);
        foreach (var (group, from) in new[] { (tiendas, "2027-01-04"), (directivos, "2027-01-04"), (vendedores, "2027-01-11"), (temporada, "2027-01-18") })
        {
            var (status, body) = await PostAsync(admin, $"{PolicyGroups}/{group}/members", new JsonObject { ["employeeId"] = world.Ana.ToString(), ["validFrom"] = from });
            status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        }

        var (ended, endedBody) = await PostAsync(admin, $"{PolicyGroups}/{vendedores}/members/{world.Ana}/end", new JsonObject { ["validTo"] = "2027-01-25" });
        ended.ShouldBe(HttpStatusCode.OK, endedBody.ToJsonString());

        var toTenant = await AssignAsync(admin, "Tenant", null, partTime, "2026-06-01");
        var toPicking = await AssignAsync(admin, "Team", world.Picking, partTime, "2027-01-04");
        var toTiendas = await AssignAsync(admin, "PolicyGroup", tiendas, office, "2026-06-01");

        // Of the two groups of priority 20, the one with the lowest id gets the older assignment, created last (with the highest id): neither the latest
        // start nor the lowest id of the assignment would pick it, only the lowest id of the group (RN-220).
        var lowFirst = vendedores.CompareTo(temporada) < 0;
        var later = await AssignAsync(admin, "PolicyGroup", lowFirst ? temporada : vendedores, lowFirst ? partTime : trusted, "2027-01-04");
        var older = await AssignAsync(admin, "PolicyGroup", lowFirst ? vendedores : temporada, lowFirst ? trusted : partTime, "2027-01-01");
        var (toVendedores, toTemporada) = lowFirst ? (older, later) : (later, older);
        var toAna = await AssignAsync(admin, "Employee", world.Ana, partTime, "2027-01-28", "2027-01-29");

        var ana = await DaysAsync(api, TestDatabase.TenantA, world.Ana);
        Day(ana, 2026, 12, 31).Schedule.ShouldNotBeNull().AssignmentId.ShouldBe(toTenant, "in no group yet");

        // From 4-jan, Tiendas: Directivos ranks higher but has no assignment, so it takes no day.
        var inTiendas = Day(ana, 2027, 1, 4);
        inTiendas.Schedule.ShouldBe(
            new DaySchedule(toTiendas, ScheduleAssignmentTarget.PolicyGroup, tiendas, false, office, inTiendas.Schedule!.VersionId, 1, false, "Fixed"));
        Minutes(inTiendas).ShouldBe(480);

        // From 11-jan, Vendedores (20) over Tiendas (10), and a group over her team Picking: the priority, not the oldest assignment.
        var inVendedores = Day(ana, 2027, 1, 11).Schedule.ShouldNotBeNull();
        (inVendedores.AssignmentId, inVendedores.Level, inVendedores.Ambiguous, inVendedores.Unscheduled).ShouldBe((toVendedores, ScheduleAssignmentTarget.PolicyGroup, false, true));

        // From 18-jan, Vendedores and Temporada have the same priority: the group with the lowest id, flagged (RN-220).
        var tie = Day(ana, 2027, 1, 18).Schedule.ShouldNotBeNull();
        (tie.AssignmentId, tie.Ambiguous).ShouldBe((older, true));

        // From 25-jan, out of Vendedores: Temporada alone at the top, no tie; her own assignment wins over every group for one day.
        (Day(ana, 2027, 1, 25).Schedule!.AssignmentId, Day(ana, 2027, 1, 25).Schedule!.Ambiguous).ShouldBe((toTemporada, false));
        Day(ana, 2027, 1, 28).Schedule.ShouldNotBeNull().AssignmentId.ShouldBe(toAna);
        Day(ana, 2027, 1, 29).Schedule.ShouldNotBeNull().AssignmentId.ShouldBe(toTemporada);

        // The groups reach only their members: Bruno, in no group nor team, keeps the schedule of the tenant.
        (await DaysAsync(api, TestDatabase.TenantA, world.Bruno)).ShouldAllBe(day => day.Schedule!.AssignmentId == toTenant);
        ana.ShouldNotContain(day => day.Schedule!.AssignmentId == toPicking, "her team never wins over her groups");
    }

    [Fact]
    public async Task A_worker_is_resolved_only_on_the_days_of_a_relation_and_in_the_zone_asked_and_never_across_tenants()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var office = await TemplateAsync(admin, "OFI", "Fixed", "2026-01-05", Days(NineToSix));
        var toTenant = await AssignAsync(admin, "Tenant", null, office, "2026-06-01");

        // Carla is hired on 20-jan: no day before; without any assignment of hers, the tenant's.
        var carla = await DaysAsync(api, TestDatabase.TenantA, world.Carla);
        carla.Select(static day => day.Date).ShouldBe(Range(new LocalDate(2027, 1, 20), Last));
        carla.ShouldAllBe(day => day.Schedule!.AssignmentId == toTenant);

        // Another zone for the day (RN-002: remote work or a trip, part 4f): the same wall clock in Tijuana is two hours later in UTC.
        await using (var scope = api.Factory.Services.CreateAsyncScope())
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            var schedules = scope.ServiceProvider.GetRequiredService<EffectiveSchedules>();
            var day = (await schedules.GetDayAsync(EmployeeId.From(world.Ana), new LocalDate(2027, 1, 4), DateTimeZoneProviders.Tzdb["America/Tijuana"], Token))
                .ShouldNotBeNull();
            day.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 4, 17, 0));
            (await schedules.GetDayAsync(EmployeeId.From(world.Carla), new LocalDate(2027, 1, 19), null, Token)).ShouldBeNull("the day before her hire");
            (await schedules.GetDayAsync(EmployeeId.From(Guid.CreateVersion7()), new LocalDate(2027, 1, 19), null, Token)).ShouldBeNull("no such worker");
            await Should.ThrowAsync<ArgumentOutOfRangeException>(() => schedules.GetDaysAsync(EmployeeId.From(world.Ana), Last, First, null, Token));
            await Should.ThrowAsync<ArgumentOutOfRangeException>(() =>
                schedules.GetDaysAsync(EmployeeId.From(world.Ana), First, First.PlusDays(EffectiveSchedules.MaxDays), null, Token));
            (await schedules.GetDaysAsync(EmployeeId.From(world.Ana), First, First.PlusDays(EffectiveSchedules.MaxDays - 1), null, Token)).Count
                .ShouldBe(EffectiveSchedules.MaxDays);
        }

        // A worker of tenant B, with an assignment to the whole of tenant B: invisible from tenant A, and the assignment of B changes nothing in A.
        var other = await WorldAsync(identity.Database, TestDatabase.TenantB);
        await InsertTenantAssignmentAsync(identity.Database, TestDatabase.TenantB);
        (await DaysAsync(api, TestDatabase.TenantA, other.Ana)).ShouldBeEmpty();
        (await DaysAsync(api, TestDatabase.TenantA, world.Ana)).ShouldAllBe(day => day.Schedule!.AssignmentId == toTenant);
        var inB = await DaysAsync(api, TestDatabase.TenantB, other.Ana);
        inB.ShouldNotBeEmpty();
        inB.ShouldAllBe(day => day.Schedule!.Level == ScheduleAssignmentTarget.Tenant && day.Schedule.AssignmentId != toTenant);
    }

    [Fact]
    public async Task Without_any_assignment_every_day_is_without_schedule_and_the_national_holidays_still_apply()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await CalendarsAsync(admin, await WorldAsync(identity.Database, TestDatabase.TenantA));

        var ana = await DaysAsync(api, TestDatabase.TenantA, world.Ana);
        ana.ShouldAllBe(static day => day.Unscheduled && day.Schedule == null && day.Scheduled == null);
        ana.Where(static day => day.IsHoliday).Select(static day => (day.Date, day.Kind)).ShouldBe(
        [
            (new LocalDate(2027, 1, 1), DayKind.Holiday),
            (new LocalDate(2027, 1, 12), DayKind.Holiday),
        ]);
    }

    private static LocalDate[] Range(LocalDate first, LocalDate last) =>
        [.. Enumerable.Range(0, Period.DaysBetween(first, last) + 1).Select(first.PlusDays)];

    private static EffectiveDay Day(IReadOnlyList<EffectiveDay> days, int year, int month, int day) => days.Single(item => item.Date == new LocalDate(year, month, day));

    private static long Minutes(EffectiveDay day) => (long)day.Scheduled.ShouldNotBeNull().Scheduled.TotalMinutes;

    /// <summary>The effective days of the range, read in a tenant scope as a job or another module would.</summary>
    private static async Task<IReadOnlyList<EffectiveDay>> DaysAsync(ApiServer api, TenantId tenant, Guid employee)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<EffectiveSchedules>().GetDaysAsync(EmployeeId.From(employee), First, Last, null, Token);
    }

    private static JsonObject Days(string day)
    {
        var map = new JsonObject();
        foreach (var name in Weekdays)
        {
            map[name] = JsonNode.Parse(day);
        }

        return new JsonObject { ["days"] = map };
    }

    private static async Task<Guid> TemplateAsync(HttpClient admin, string code, string kind, string validFrom, JsonObject? definition)
    {
        var draft = new JsonObject { ["code"] = code, ["name"] = $"Plantilla {code}", ["kind"] = kind, ["validFrom"] = validFrom };
        if (definition is not null)
        {
            draft["definition"] = definition;
        }

        var (status, body) = await PostAsync(admin, Schedules, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return Guid.Parse((string)body["id"]!);
    }

    private static async Task<Guid> AssignAsync(HttpClient admin, string targetType, Guid? targetId, Guid schedule, string validFrom, string? validTo = null)
    {
        var draft = new JsonObject
        {
            ["targetType"] = targetType,
            ["targetId"] = targetId?.ToString(),
            ["workScheduleId"] = schedule.ToString(),
            ["validFrom"] = validFrom,
        };
        if (validTo is not null)
        {
            draft["validTo"] = validTo;
        }

        var (status, body) = await PostAsync(admin, Assignments, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return Guid.Parse((string)body["id"]!);
    }

    /// <summary>A group of policies with its priority, through the API (BLK-F1-005 part 5c).</summary>
    private static async Task<Guid> GroupAsync(HttpClient admin, string name, int priority)
    {
        var (status, body) = await PostAsync(admin, PolicyGroups, new JsonObject { ["name"] = $"{name} {Guid.NewGuid():N}"[..40], ["priority"] = priority });
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return Guid.Parse((string)body["id"]!);
    }

    /// <summary>A calendar of Mérida with 12-jan-2027 and one of Beta with 19-jan-2027, through the API.</summary>
    private static async Task<World> CalendarsAsync(HttpClient admin, World world) => world with
    {
        MeridaCalendar = await CalendarAsync(admin, "Mérida", "WorkSite", world.Merida, "2027-01-12"),
        BetaCalendar = await CalendarAsync(admin, "Beta", "Employer", world.Beta, "2027-01-19"),
    };

    private static async Task<Guid> CalendarAsync(HttpClient admin, string name, string scopeType, Guid scopeId, string date)
    {
        var draft = new JsonObject
        {
            ["name"] = name,
            ["scopeType"] = scopeType,
            ["scopeId"] = scopeId.ToString(),
            ["entries"] = new JsonArray(new JsonObject { ["date"] = date, ["kind"] = "Company", ["name"] = "Fiesta " + name }),
        };
        var (status, body) = await PostAsync(admin, Calendars, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return Guid.Parse((string)body["id"]!);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, string path, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static async Task<HttpClient> AdminAsync(IdentityServer identity, ApiServer api)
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
    /// The structure of a tenant with plain SQL (as the owner, through RLS): employers Alfa and Beta; Mérida (Alfa) and Tijuana (Beta); teams Picking and
    /// Packing; Ana at Alfa in Mérida since 2026, in Picking from 11-jan-2027 and also in Packing from 18-jan; Bruno at Alfa in Mérida until 14-jan and,
    /// transferred, at Beta in Tijuana from 15-jan; Carla hired on 20-jan at Alfa in Mérida. The calendars come after, through the API
    /// (<see cref="CalendarsAsync"/>).
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database, TenantId tenant)
    {
        var world = new World(
            Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
            Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), null, null);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES (@alfa, @tenant, N'Alfa', @rfcA, 'Moral', 'Federal', N'{}', 'Active'), (@beta, @tenant, N'Beta', @rfcB, 'Moral', 'Federal', N'{}', 'Active');
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@merida, @tenant, @codeM, N'Mérida', 'Office', N'{}', 'America/Merida', 'Active'),
                   (@tijuana, @tenant, @codeT, N'Tijuana', 'Office', N'{}', 'America/Tijuana', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @merida, @alfa, '2026-01-01'), (@tenant, @tijuana, @beta, '2026-01-01');
            INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@picking, @tenant, @teamP, 'Active'), (@packing, @tenant, @teamK, 'Active');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@ana, @tenant, N'Ana', N'Zamora', N'Ana', 1, 0, 'Active'), (@bruno, @tenant, N'Bruno', N'Arias', N'Bruno', 1, 0, 'Active'),
                   (@carla, @tenant, N'Carla', N'Ríos', N'Carla', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @ana, @alfa, 'E-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @bruno, @alfa, 'E-002', '2026-01-01', '2026-01-01', '2027-01-14', 'EmployerTransfer', 0, 'Weekly'),
                   (NEWID(), @tenant, @bruno, @beta, 'B-002', '2027-01-15', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @carla, @alfa, 'E-003', '2027-01-20', '2027-01-20', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @ana, @merida, '2026-01-01', NULL), (NEWID(), @tenant, @bruno, @merida, '2026-01-01', '2027-01-15'),
                   (NEWID(), @tenant, @bruno, @tijuana, '2027-01-15', NULL), (NEWID(), @tenant, @carla, @merida, '2027-01-20', NULL);
            INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom) VALUES (@tenant, @picking, @ana, '2027-01-11'), (@tenant, @packing, @ana, '2027-01-18');
            """;
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", world.Alfa);
        command.Parameters.AddWithValue("@beta", world.Beta);
        command.Parameters.AddWithValue("@merida", world.Merida);
        command.Parameters.AddWithValue("@tijuana", world.Tijuana);
        command.Parameters.AddWithValue("@picking", world.Picking);
        command.Parameters.AddWithValue("@packing", world.Packing);
        command.Parameters.AddWithValue("@ana", world.Ana);
        command.Parameters.AddWithValue("@bruno", world.Bruno);
        command.Parameters.AddWithValue("@carla", world.Carla);
        command.Parameters.AddWithValue("@rfcA", "ALF990101" + suffix[..3]);
        command.Parameters.AddWithValue("@rfcB", "BET990101" + suffix[3..6]);
        command.Parameters.AddWithValue("@codeM", "MID-" + suffix[..8]);
        command.Parameters.AddWithValue("@codeT", "TIJ-" + suffix[..8]);
        command.Parameters.AddWithValue("@teamP", "Picking " + suffix[..6]);
        command.Parameters.AddWithValue("@teamK", "Packing " + suffix[..6]);
        await command.ExecuteNonQueryAsync(Token);
        return world;
    }

    /// <summary>A template and an assignment of it to the whole tenant from 2026-06-01 (as the owner, through RLS).</summary>
    private static async Task InsertTenantAssignmentAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @schedule uniqueidentifier = NEWID();
            INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status) VALUES (@schedule, @tenant, @code, N'De B', 'Fixed', 'Active');
            INSERT INTO sched.WorkScheduleVersion (Id, TenantId, WorkScheduleId, VersionNumber, ValidFrom, DefinitionJson, ScheduledWorkdayType, WeeklyScheduledMinutes)
            VALUES (NEWID(), @tenant, @schedule, 1, '2026-01-05', N'{"days":{"Mon":{"segments":[{"start":"09:00","end":"17:00"}]}}}', 'Day', 480);
            INSERT INTO sched.ScheduleAssignment (Id, TenantId, TargetType, WorkScheduleId, ValidFrom) VALUES (NEWID(), @tenant, 'Tenant', @schedule, '2026-06-01');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", "B-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant());
        await command.ExecuteNonQueryAsync(Token);
    }

    private sealed record World(
        Guid Alfa, Guid Beta, Guid Merida, Guid Tijuana, Guid Picking, Guid Packing, Guid Ana, Guid Bruno, Guid Carla, Guid? MeridaCalendar, Guid? BetaCalendar);
}
