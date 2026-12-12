using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.WorkModes;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The effective work mode of a worker (BLK-F1-004 part 4e-2; RN-140 without trips or exceptions, RF-MOD-002 CA1 and CA2): the base modes and the
/// hybrid calendars created through the API and the teams of Organization (<c>IOrganizationQueries.GetEmployeePlacementsAsync</c>), read by
/// <see cref="EffectiveWorkModes"/> in a tenant scope over the row-level security of <c>sched</c> and <c>org</c>.
/// </summary>
public sealed class EffectiveWorkModeTests(SqlServerFixture sql)
{
    private const string Patterns = "/api/v1/hybrid-patterns";

    private static readonly LocalDate First = new(2027, 2, 1);
    private static readonly LocalDate Last = new(2027, 2, 28);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_140_each_day_takes_the_calendar_of_the_worker_then_that_of_a_team_of_theirs_that_day_then_the_one_their_hybrid_mode_names()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);

        // Picking: Monday and Friday remote. Packing (from 15-feb): Tuesday. Ana's own (from 22-feb): Wednesday.
        var picking = await PatternAsync(admin, "Team", world.Picking, """{"Mon":"Remote","Fri":"Remote"}""", "2027-01-04");
        var packing = await PatternAsync(admin, "Team", world.Packing, """{"Tue":"Remote"}""", "2027-02-15");
        var own = await PatternAsync(admin, "Employee", world.Ana, """{"Wed":"Remote"}""", "2027-02-22");

        // Ana: on site, then hybrid from 8-feb with the calendar of Picking. Bruno, hired on 10-feb and in no team: hybrid with it too.
        var onSite = await ModeAsync(admin, world.Ana, "OnSite", "2027-01-04", null);
        var anaHybrid = await ModeAsync(admin, world.Ana, "Hybrid", "2027-02-08", picking.Id);
        var brunoHybrid = await ModeAsync(admin, world.Bruno, "Hybrid", "2027-02-10", picking.Id);

        // The calendar of Picking ends on 26-feb (after the first day of both modes, so the change is allowed).
        using (var request = new HttpRequestMessage(HttpMethod.Put, $"{Patterns}/{picking.Id}")
        {
            Content = JsonContent.Create(new JsonObject { ["weekPattern"] = JsonNode.Parse("""{"Mon":"Remote","Fri":"Remote"}"""), ["validFrom"] = "2027-01-04", ["validTo"] = "2027-02-26" }),
        })
        {
            request.Headers.TryAddWithoutValidation("If-Match", picking.ETag);
            using var response = await admin.SendAsync(request, Token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Token));
        }

        var ana = await DaysAsync(api, TestDatabase.TenantA, world.Ana);
        ana.Select(static day => day.Date).ShouldBe(Range(First, Last), "Ana has a labour relation every day of the range");

        // On site until 7-feb: the calendar of her team does not turn her remote (it applies to a hybrid mode only).
        Day(ana, 2027, 2, 1).ShouldBe(new EffectiveWorkMode(new LocalDate(2027, 2, 1), DayMode.OnSite, DayModeSource.Assignment, onSite, "OnSite", null, false));

        // From 8-feb, hybrid: the calendar of Picking, her team (RF-MOD-002 CA1).
        Day(ana, 2027, 2, 8).ShouldBe(new EffectiveWorkMode(new LocalDate(2027, 2, 8), DayMode.Remote, DayModeSource.TeamPattern, anaHybrid, "Hybrid", picking.Id, false));
        Day(ana, 2027, 2, 9).Mode.ShouldBe(DayMode.OnSite);
        Day(ana, 2027, 2, 12).Mode.ShouldBe(DayMode.Remote);

        // From 15-feb she is also in Packing: its calendar started last and wins, flagged.
        var tie = Day(ana, 2027, 2, 15);
        (tie.Mode, tie.HybridPatternId, tie.AmbiguousTeams).ShouldBe((DayMode.OnSite, packing.Id, true));
        (Day(ana, 2027, 2, 16).Mode, Day(ana, 2027, 2, 16).Source).ShouldBe((DayMode.Remote, DayModeSource.TeamPattern));

        // From 22-feb, her own calendar wins over those of her teams (RF-MOD-002 CA2).
        var monday = Day(ana, 2027, 2, 22);
        (monday.Mode, monday.Source, monday.HybridPatternId, monday.AmbiguousTeams).ShouldBe((DayMode.OnSite, DayModeSource.EmployeePattern, own.Id, false));
        Day(ana, 2027, 2, 24).Mode.ShouldBe(DayMode.Remote);

        // Bruno: nothing before his hire; then the calendar his mode names, of a team he is not in; once it ends, on site and flagged.
        var bruno = await DaysAsync(api, TestDatabase.TenantA, world.Bruno);
        bruno.Select(static day => day.Date).ShouldBe(Range(new LocalDate(2027, 2, 10), Last));
        Day(bruno, 2027, 2, 12).ShouldBe(new EffectiveWorkMode(new LocalDate(2027, 2, 12), DayMode.Remote, DayModeSource.AssignedPattern, brunoHybrid, "Hybrid", picking.Id, false));
        Day(bruno, 2027, 2, 26).ShouldBe(new EffectiveWorkMode(new LocalDate(2027, 2, 26), DayMode.OnSite, DayModeSource.NoPatternInForce, brunoHybrid, "Hybrid", null, false));
        Day(ana, 2027, 2, 26).Source.ShouldBe(DayModeSource.EmployeePattern, "Ana still has her own");
    }

    [Fact]
    public async Task A_worker_without_modes_is_on_site_and_a_worker_of_another_tenant_has_no_days_here()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var other = await WorldAsync(identity.Database, TestDatabase.TenantB);
        await PatternAsync(admin, "Team", world.Picking, """{"Mon":"Remote","Fri":"Remote"}""", "2027-01-04");

        var ana = await DaysAsync(api, TestDatabase.TenantA, world.Ana);
        ana.ShouldAllBe(static day => day.Mode == DayMode.OnSite && day.Source == DayModeSource.NoAssignment && day.WorkModeAssignmentId == null);

        (await DaysAsync(api, TestDatabase.TenantA, other.Ana)).ShouldBeEmpty("a worker of tenant B does not exist in tenant A");
        (await DaysAsync(api, TestDatabase.TenantB, other.Ana)).Count.ShouldBe(28);

        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        var modes = scope.ServiceProvider.GetRequiredService<EffectiveWorkModes>();
        (await modes.GetDayAsync(EmployeeId.From(world.Bruno), new LocalDate(2027, 2, 9), Token)).ShouldBeNull("the day before his hire");
        (await modes.GetDayAsync(EmployeeId.From(Guid.CreateVersion7()), First, Token)).ShouldBeNull("no such worker");
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => modes.GetDaysAsync(EmployeeId.From(world.Ana), Last, First, Token));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => modes.GetDaysAsync(EmployeeId.From(world.Ana), First, First.PlusDays(EffectiveWorkModes.MaxDays), Token));
        (await modes.GetDaysAsync(EmployeeId.From(world.Ana), First, First.PlusDays(EffectiveWorkModes.MaxDays - 1), Token)).Count.ShouldBe(EffectiveWorkModes.MaxDays);
    }

    private static LocalDate[] Range(LocalDate first, LocalDate last) =>
        [.. Enumerable.Range(0, Period.DaysBetween(first, last) + 1).Select(first.PlusDays)];

    private static EffectiveWorkMode Day(IReadOnlyList<EffectiveWorkMode> days, int year, int month, int day) => days.Single(item => item.Date == new LocalDate(year, month, day));

    private static async Task<IReadOnlyList<EffectiveWorkMode>> DaysAsync(ApiServer api, TenantId tenant, Guid employee)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<EffectiveWorkModes>().GetDaysAsync(EmployeeId.From(employee), First, Last, Token);
    }

    private static async Task<(Guid Id, string ETag)> PatternAsync(HttpClient admin, string ownerType, Guid ownerId, string weekPattern, string validFrom)
    {
        var (status, body) = await PostAsync(
            admin, Patterns, new JsonObject { ["ownerType"] = ownerType, ["ownerId"] = ownerId, ["weekPattern"] = JsonNode.Parse(weekPattern), ["validFrom"] = validFrom });
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return (Guid.Parse((string)body["id"]!), (string)body["etag"]!);
    }

    private static async Task<Guid> ModeAsync(HttpClient admin, Guid employee, string workMode, string validFrom, Guid? pattern)
    {
        var draft = new JsonObject { ["workMode"] = workMode, ["validFrom"] = validFrom };
        if (pattern is { } id)
        {
            draft["hybridPatternId"] = id;
        }

        var (status, body) = await PostAsync(admin, $"/api/v1/employees/{employee}/work-modes", draft);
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
    /// The structure of a tenant with plain SQL (as the owner, through RLS): employer Alfa and Mérida; teams Picking and Packing; Ana at Alfa in Mérida
    /// since 2026, in Picking from 1-jan-2027 and also in Packing from 15-feb; Bruno hired on 10-feb at Alfa in Mérida, in no team.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database, TenantId tenant)
    {
        var world = new World(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES (@alfa, @tenant, N'Alfa', @rfc, 'Moral', 'Federal', N'{}', 'Active');
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@merida, @tenant, @code, N'Mérida', 'Office', N'{}', 'America/Merida', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @merida, @alfa, '2026-01-01');
            INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@picking, @tenant, @teamP, 'Active'), (@packing, @tenant, @teamK, 'Active');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@ana, @tenant, N'Ana', N'Zamora', N'Ana', 1, 0, 'Active'), (@bruno, @tenant, N'Bruno', N'Arias', N'Bruno', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @ana, @alfa, 'E-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @bruno, @alfa, 'E-002', '2027-02-10', '2027-02-10', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @ana, @merida, '2026-01-01', NULL), (NEWID(), @tenant, @bruno, @merida, '2027-02-10', NULL);
            INSERT INTO org.TeamMembership (TenantId, TeamId, EmployeeId, ValidFrom) VALUES (@tenant, @picking, @ana, '2027-01-01'), (@tenant, @packing, @ana, '2027-02-15');
            """;
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", world.Alfa);
        command.Parameters.AddWithValue("@merida", world.Merida);
        command.Parameters.AddWithValue("@picking", world.Picking);
        command.Parameters.AddWithValue("@packing", world.Packing);
        command.Parameters.AddWithValue("@ana", world.Ana);
        command.Parameters.AddWithValue("@bruno", world.Bruno);
        command.Parameters.AddWithValue("@rfc", "ALF990101" + suffix[..3]);
        command.Parameters.AddWithValue("@code", "MID-" + suffix[..8]);
        command.Parameters.AddWithValue("@teamP", "Picking " + suffix[..6]);
        command.Parameters.AddWithValue("@teamK", "Packing " + suffix[..6]);
        await command.ExecuteNonQueryAsync(Token);
        return world;
    }

    private sealed record World(Guid Alfa, Guid Merida, Guid Picking, Guid Packing, Guid Ana, Guid Bruno);
}
