using System.Net;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The direct manager of a worker at an instant (<see cref="IOrganizationQueries.GetDirectManagerAsync"/>; 06 ENT-ManagerAssignment, D38; RN-200, A-2):
/// the manager in force on the local date of the adscription in force at the instant, read as <see cref="IOrganizationQueries.GetPunchContextAsync"/>
/// reads it. An adscription that has ended (<c>ValidTo</c> exclusive) without a successor gives no date and so no manager, even while a
/// <c>ManagerAssignment</c> is still open; a change of adscription toward the west keeps the old one on its last day until the new one starts (D18).
/// </summary>
public sealed partial class StructureEndpointsTests
{
    [Fact]
    public async Task RN_200_a_worker_whose_adscription_has_ended_has_no_direct_manager_even_with_an_assignment_still_open()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var jefa = await WorkerIdAsync(hr, Worker("E-000", alfa, centro, kioskOnly: true));
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var beto = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, centro, kioskOnly: true));
        foreach (var worker in new[] { ana, beto, carla })
        {
            (await SendAsync(hr, HttpMethod.Post, ManagerOf(worker), Manager(jefa, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        // A seed the API does not offer: the API closes an adscription only with a successor or with a termination, and a termination also ends the
        // assignments of the manager (ManagerTree.EndAsync). Here the adscriptions end and the assignments stay open. Ana's ended before today (3-dec),
        // Beto's ends today (the 3rd is out: ValidTo is exclusive), and Carla's, the control of the same shape, ends tomorrow.
        await ExecuteAsync(identity.Database, $"""
            UPDATE org.EmployeeAssignment SET ValidTo = '2026-11-20' WHERE EmployeeId = '{ana}';
            UPDATE org.EmployeeAssignment SET ValidTo = '2026-12-03' WHERE EmployeeId = '{beto}';
            UPDATE org.EmployeeAssignment SET ValidTo = '2026-12-04' WHERE EmployeeId = '{carla}';
            """);

        (await DirectManagerAsync(api, ana, ManagersToday)).ShouldBeNull("ended before the day: no date of the worker, never the manager of a stale adscription");
        (await DirectManagerAsync(api, beto, ManagersToday)).ShouldBeNull("ends on the day itself (ValidTo exclusive)");
        (await DirectManagerAsync(api, carla, ManagersToday)).ShouldBe(jefa, "the control: in force on the day");

        // The day is the one of the zone of the work site, not of UTC: at 05:30 UTC of the 3rd it is still 23:30 of the 2nd in Mexico City, Beto's last day.
        (await DirectManagerAsync(api, beto, Instant.FromUtc(2026, 12, 3, 5, 30))).ShouldBe(jefa, "23:30 of the 2nd in Mexico City: his last day");
        (await DirectManagerAsync(api, beto, Instant.FromUtc(2026, 12, 3, 6, 30))).ShouldBeNull("00:30 of the 3rd in Mexico City: the day after");

        // The callers read the same: an escalation about a day of Ana goes to HR, not to a manager she no longer has a date with (D63); Carla's still goes
        // to her manager.
        (await RecipientAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 11, 15))).ShouldBe(EscalationRecipient.Hr);
        (await RecipientAsync(api, TestDatabase.TenantA, carla, new LocalDate(2026, 11, 15))).ShouldBe(EscalationRecipient.Manager);

        // Another tenant sees none of it (SEC-002).
        (await DirectManagerAsync(api, carla, ManagersToday, TestDatabase.TenantB)).ShouldBeNull();

        // The reading that tells the three apart (SUPUESTO 271), in one statement against SQL Server: Ana accredits nothing (never "without a manager"),
        // Carla her manager with the row of her adscription, the local date and the row of the assignment, and her manager, placed, has none (A-2).
        (await ReadingAsync(api, ana, ManagersToday)).ShouldBe(DirectManagerReading.NotPlaced);
        var reading = await ReadingAsync(api, carla, ManagersToday);
        (reading.Standing, reading.Manager?.Value.ToString(), reading.Date).ShouldBe((DirectManagerStanding.Manager, jefa, new LocalDate(2026, 12, 3)));
        reading.AdscriptionId.ShouldBe(await IdAsync(identity.Database, "SELECT Id FROM org.EmployeeAssignment WHERE EmployeeId = @id;", carla));
        reading.ManagerAssignmentId.ShouldBe(await IdAsync(identity.Database, "SELECT Id FROM org.ManagerAssignment WHERE EmployeeId = @id;", carla));
        var alone = await ReadingAsync(api, jefa, ManagersToday);
        (alone.Standing, alone.Manager, alone.Date).ShouldBe((DirectManagerStanding.NoManager, null, new LocalDate(2026, 12, 3)));
        (await ReadingAsync(api, carla, ManagersToday, TestDatabase.TenantB)).ShouldBe(DirectManagerReading.NotPlaced, "outside the tenant");
    }

    [Fact]
    public async Task D18_between_the_two_midnights_of_a_change_of_adscription_between_zones_the_manager_is_the_one_of_the_day_of_the_adscription_in_force()
    {
        // From 1-dec, between Cancún (UTC−5) and Tijuana (UTC−8). At 05:30 UTC it is 00:30 of the 1st in Cancún and 21:30 of 30-nov in Tijuana.
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var cancun = await SiteAsync(admin, "CUN-01", "23", alfa);
        var tijuana = await SiteAsync(admin, "TIJ-01", "02", alfa);
        var bruno = await WorkerIdAsync(hr, Worker("E-000", alfa, cancun, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-009", alfa, cancun, kioskOnly: true));

        // Ana moves west, Eva moves east; both change from Bruno to Carla on 1-dec.
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, cancun, kioskOnly: true));
        var eva = await WorkerIdAsync(hr, Worker("E-002", alfa, tijuana, kioskOnly: true));
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{ana}/assignments", Assignment("2026-12-01", tijuana))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{eva}/assignments", Assignment("2026-12-01", cancun))).Status.ShouldBe(HttpStatusCode.Created);
        foreach (var worker in new[] { ana, eva })
        {
            (await SendAsync(hr, HttpMethod.Post, ManagerOf(worker), Manager(bruno, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);
            (await SendAsync(hr, HttpMethod.Post, ManagerOf(worker), Manager(carla, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        foreach (var (instant, anaManager, evaManager, why) in new[]
                 {
                     (Instant.FromUtc(2026, 12, 1, 4, 30), bruno, bruno, "before both midnights"),

                     // The old adscription of Ana has ended in Cancún and the new one has not started in Tijuana: the old one goes on, on its last day (30-nov),
                     // as in the context of a punch, so she still has a manager; an adscription that only "covers" the day would give none. Toward the east, the
                     // new one of Eva has started in Cancún: the 1st.
                     (Instant.FromUtc(2026, 12, 1, 5, 30), bruno, carla, "between the two midnights"),
                     (Instant.FromUtc(2026, 12, 1, 8, 30), carla, carla, "after both midnights"),
                 })
        {
            (await DirectManagerAsync(api, ana, instant)).ShouldBe(anaManager, $"Ana, {why}");
            (await DirectManagerAsync(api, eva, instant)).ShouldBe(evaManager, $"Eva, {why}");
        }
    }

    private static async Task<DirectManagerReading> ReadingAsync(ApiServer api, string employee, Instant instant, TenantId? tenant = null)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        return await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().ReadDirectManagerAsync(EmployeeId.From(Guid.Parse(employee)), instant, Token);
    }

    private static async Task<Guid> IdAsync(TestDatabase database, string query, string employee)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", Guid.Parse(employee));
        return (Guid)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>The direct manager through the public contract, in a tenant scope as Requests reads it.</summary>
    private static async Task<string?> DirectManagerAsync(ApiServer api, string employee, Instant instant, TenantId? tenant = null)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        var manager = await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>()
            .GetDirectManagerAsync(EmployeeId.From(Guid.Parse(employee)), instant, Token);
        return manager?.Value.ToString();
    }
}
