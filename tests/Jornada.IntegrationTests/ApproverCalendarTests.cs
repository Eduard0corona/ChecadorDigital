using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts.Approvers;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Shouldly;
using static Jornada.IntegrationTests.DayContextTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The calendar of an approver (<see cref="IApproverCalendar"/>; BLK-F2-004 part 4j-1; ADR-020 §2, PA-F2-004-4; 03 RN-203 "Calendario de quien espera"),
/// read through the public contract in a tenant scope as the escalation of Requests will read it: the hours of their schedule without the breaks that do
/// not count, in the zone of their work site, without the holidays that apply to them (RN-048: national and of their work site), and nothing of another
/// tenant.
/// </summary>
public sealed class ApproverCalendarTests(SqlServerFixture sql)
{
    private const string NineToSix =
        """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_203_the_calendar_of_an_approver_has_the_hours_of_their_schedule_in_their_zone_without_the_holidays_that_apply_to_them()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);

        // Ana, in Tijuana: office 09–18 with a meal that does not count from Monday 1-mar-2027, and a holiday of the calendar of her work site on 3-mar.
        var office = await TemplateAsync(admin, "APR", NineToSix);
        await PostIdAsync(admin, "/api/v1/schedule-assignments", new JsonObject { ["targetType"] = "Employee", ["targetId"] = world.Ana, ["workScheduleId"] = office, ["validFrom"] = "2027-03-01" });
        await CalendarAsync(admin, world.Tijuana, "2027-03-03");

        var days = await DaysAsync(api, TestDatabase.TenantA, world.Ana, new LocalDate(2027, 2, 26), new LocalDate(2027, 3, 16));
        days.Select(static day => day.Date).ShouldBe([.. Enumerable.Range(0, 19).Select(static offset => new LocalDate(2027, 2, 26).PlusDays(offset))]);
        days.ShouldAllBe(static day => day.TimeZone == "America/Tijuana", "the zone of her work site every day");

        // Friday 26-feb: no assignment yet, "sin horario" (RN-044): no hours of her own, for the fallback of S-18.
        Day(days, 2, 26).ShouldSatisfyAllConditions(day => day.Kind.ShouldBe(ApproverDayKind.Unscheduled), day => day.Hours.ShouldBeEmpty());

        // Monday 1-mar: 09:00–14:00 and 15:00–18:00 PST (UTC−8), without the meal.
        var monday = Day(days, 3, 1);
        monday.Kind.ShouldBe(ApproverDayKind.Working);
        monday.Hours.ShouldBe([new Interval(At("2027-03-01T17:00:00Z"), At("2027-03-01T22:00:00Z")), new Interval(At("2027-03-01T23:00:00Z"), At("2027-03-02T02:00:00Z"))]);

        // Wednesday 3-mar, the holiday of her work site (RN-048), and Monday 15-mar, the third Monday of March (art. 74 fr. III): no hours.
        Day(days, 3, 3).ShouldSatisfyAllConditions(day => day.Kind.ShouldBe(ApproverDayKind.Holiday), day => day.Hours.ShouldBeEmpty());
        Day(days, 3, 15).ShouldSatisfyAllConditions(day => day.Kind.ShouldBe(ApproverDayKind.Holiday), day => day.Hours.ShouldBeEmpty());
        Day(days, 3, 2).Kind.ShouldBe(ApproverDayKind.Working, "control: the day before the holiday of her work site");

        // Saturday 6-mar and Sunday 7-mar: free in her schedule.
        (Day(days, 3, 6).Kind, Day(days, 3, 7).Kind).ShouldBe((ApproverDayKind.Off, ApproverDayKind.Off));

        // Tuesday 16-mar, after Tijuana moved its clocks on 14-mar: 09:00 PDT is 16:00Z.
        Day(days, 3, 16).Hours[0].Start.ShouldBe(At("2027-03-16T16:00:00Z"));
        days.Count(static day => day.Kind == ApproverDayKind.Working).ShouldBe(10, "the weekdays from 1 to 16 March but the two holidays");
    }

    [Fact]
    public async Task Only_a_proved_absence_is_not_placed_and_an_approver_of_another_tenant_or_of_nobody_is_unknown_alike()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await AdminAsync(identity, api);
        var world = await WorldAsync(identity.Database, TestDatabase.TenantA);
        var other = await WorldAsync(identity.Database, TestDatabase.TenantB);

        // Bruno: hired on 10-mar, adscribed to Tijuana from 12-mar.
        (await DaysAsync(api, TestDatabase.TenantA, world.Bruno, new LocalDate(2027, 3, 9), new LocalDate(2027, 3, 12)))
            .Select(static day => (day.Kind, day.TimeZone))
            .ShouldBe([(ApproverDayKind.NotPlaced, null), (ApproverDayKind.NotPlaced, null), (ApproverDayKind.NotPlaced, null), (ApproverDayKind.Unscheduled, "America/Tijuana")]);

        // An assignment of tenant A for all its workers from 16-mar reaches Bruno, and would reach the Ana of tenant B if the row-level security of sched or
        // the filter of its context let it through; her calendar in tenant B is hers.
        var office = await TemplateAsync(admin, "APT", NineToSix);
        await PostIdAsync(admin, "/api/v1/schedule-assignments", new JsonObject { ["targetType"] = "Tenant", ["targetId"] = null, ["workScheduleId"] = office, ["validFrom"] = "2027-03-16" });
        (await DaysAsync(api, TestDatabase.TenantA, world.Bruno, new LocalDate(2027, 3, 16), new LocalDate(2027, 3, 16))).Single().Kind.ShouldBe(ApproverDayKind.Working);
        (await DaysAsync(api, TestDatabase.TenantB, other.Ana, new LocalDate(2027, 3, 16), new LocalDate(2027, 3, 16))).Single().Kind
            .ShouldBe(ApproverDayKind.Unscheduled, "nothing of tenant A reaches tenant B");

        // A worker of tenant B read from tenant A, and an id of nobody, are no approvers of it: unknown, the same answer, with no days, zone or hours
        // (comentario 8270445382 de #606), never "not placed".
        var strangers = new[]
        {
            await ResultAsync(api, TestDatabase.TenantA, other.Ana, new LocalDate(2027, 3, 15), new LocalDate(2027, 3, 16)),
            await ResultAsync(api, TestDatabase.TenantA, Guid.CreateVersion7(), new LocalDate(2027, 3, 15), new LocalDate(2027, 3, 16)),
        };
        strangers.ShouldAllBe(static result => ReferenceEquals(result, ApproverCalendarResult.Unknown) && result.Days.Count == 0);
        strangers[0].ShouldBe(strangers[1]);

        // Carla: before her hire, a real gap between adscriptions and after her termination are not placed; the zone follows her work site.
        var carla = await CarlaAsync(identity.Database, TestDatabase.TenantA, world);
        var hers = await DaysAsync(api, TestDatabase.TenantA, carla, new LocalDate(2027, 2, 27), new LocalDate(2027, 3, 12));
        hers.Select(static day => (day.Kind, day.TimeZone)).ShouldBe([
            (ApproverDayKind.NotPlaced, null), (ApproverDayKind.NotPlaced, null),
            (ApproverDayKind.Unscheduled, "America/Tijuana"), (ApproverDayKind.Unscheduled, "America/Tijuana"),
            (ApproverDayKind.Unscheduled, "America/Tijuana"), (ApproverDayKind.Unscheduled, "America/Tijuana"),
            (ApproverDayKind.NotPlaced, null), (ApproverDayKind.NotPlaced, null), (ApproverDayKind.NotPlaced, null),
            (ApproverDayKind.Unscheduled, "America/Mexico_City"), (ApproverDayKind.Unscheduled, "America/Mexico_City"),
            (ApproverDayKind.Unscheduled, "America/Mexico_City"),
            (ApproverDayKind.NotPlaced, null), (ApproverDayKind.NotPlaced, null),
        ]);

        // The range goes forward and is at most a leap year; the contract says so before it reads anything.
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () =>
            await ResultAsync(api, TestDatabase.TenantA, world.Ana, new LocalDate(2027, 3, 16), new LocalDate(2027, 3, 15)));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () =>
            await ResultAsync(api, TestDatabase.TenantA, world.Ana, new LocalDate(2027, 1, 1), new LocalDate(2028, 1, 2)));
    }

    private static ApproverDay Day(IReadOnlyList<ApproverDay> days, int month, int date) => days.Single(day => day.Date == new LocalDate(2027, month, date));

    private static Instant At(string text) => InstantPattern.General.Parse(text).Value;

    /// <summary>The days of a proved calendar (<see cref="ApproverCalendarStatus.Known"/>).</summary>
    private static async Task<IReadOnlyList<ApproverDay>> DaysAsync(ApiServer api, TenantId tenant, Guid approver, LocalDate first, LocalDate last)
    {
        var result = await ResultAsync(api, tenant, approver, first, last);
        result.Status.ShouldBe(ApproverCalendarStatus.Known);
        return result.Days;
    }

    /// <summary>The calendar through the public contract, in a tenant scope as a job of Requests reads it.</summary>
    private static async Task<ApproverCalendarResult> ResultAsync(ApiServer api, TenantId tenant, Guid approver, LocalDate first, LocalDate last)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<IApproverCalendar>().GetDaysAsync(EmployeeId.From(approver), first, last, Token);
    }

    /// <summary>
    /// Carla, with plain SQL in the tenant of <paramref name="world"/>: hired on 1-mar-2027 and terminated on 10-mar; adscribed to Tijuana from 1 to 4 March
    /// (its <c>ValidTo</c>, 5-mar, is exclusive), with a real gap from 5 to 7 March, and to a work site of Mexico City from 8-mar.
    /// </summary>
    private static async Task<Guid> CarlaAsync(TestDatabase database, TenantId tenant, World world)
    {
        var carla = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@cdmx, @tenant, @code, N'Ciudad de México', 'Office', N'{}', 'America/Mexico_City', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @cdmx, @alfa, '2026-01-01');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@carla, @tenant, N'Carla', N'Ruiz', N'Carla', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @carla, @alfa, 'E-003', '2027-03-01', '2027-03-01', '2027-03-10', 'Resignation', 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @carla, @tijuana, '2027-03-01', '2027-03-05'), (NEWID(), @tenant, @carla, @cdmx, '2027-03-08', NULL);
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", world.Alfa);
        command.Parameters.AddWithValue("@tijuana", world.Tijuana);
        command.Parameters.AddWithValue("@cdmx", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@carla", carla);
        command.Parameters.AddWithValue("@code", "CDMX-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant());
        await command.ExecuteNonQueryAsync(Token);
        return carla;
    }

    /// <summary>A holiday calendar of the work site with one company day, through the API.</summary>
    private static async Task CalendarAsync(HttpClient admin, Guid workSite, string date)
    {
        var draft = new JsonObject
        {
            ["name"] = "Tijuana " + Guid.NewGuid().ToString("N")[..6],
            ["scopeType"] = "WorkSite",
            ["scopeId"] = workSite.ToString(),
            ["entries"] = new JsonArray(new JsonObject { ["date"] = date, ["kind"] = "Company", ["name"] = "Fiesta de Tijuana" }),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/holiday-calendars") { Content = JsonContent.Create(draft) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await admin.SendAsync(request, Token);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
    }
}
