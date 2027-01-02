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
/// Whom an escalation about a workday goes to (<see cref="IOrganizationQueries.GetEscalationRecipientAsync"/>; RN-025, D63; BLK-F1-017 part 17d-3b) over
/// the managers that the API assigns, changes and ends: the manager now when they were also the manager of the date, HR otherwise.
/// </summary>
public sealed partial class StructureEndpointsEscalationRecipientTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task D63_an_escalation_goes_to_the_manager_of_now_only_for_a_date_in_their_scope_and_to_HR_after_a_termination_or_without_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartWithManagersTodayAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, centro, kioskOnly: true));
        var dario = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));

        // Ana: Bruno from 1-mar, Carla from 1-nov. Darío: Bruno from 1-mar, until his termination with 30-nov as his last day. Bruno: none.
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(bruno, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(ana), Manager(carla, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(dario), Manager(bruno, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{dario}/terminate", Termination("2026-11-30"))).Status.ShouldBe(HttpStatusCode.OK);

        // Today (3-dec-2026): Carla covers the days since 1-nov; a day of Bruno goes to HR (D63: the new manager sees from the transfer).
        (await RecipientAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 11, 15))).ShouldBe(EscalationRecipient.Manager);
        (await RecipientAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 10, 15))).ShouldBe(EscalationRecipient.Hr);
        (await RecipientAsync(api, TestDatabase.TenantA, bruno, new LocalDate(2026, 11, 15))).ShouldBe(EscalationRecipient.Hr, "no manager");

        // Darío's last day had a manager, but the termination ended the assignment: nobody now, so HR.
        (await RecipientAsync(api, TestDatabase.TenantA, dario, new LocalDate(2026, 11, 30))).ShouldBe(EscalationRecipient.Hr);

        // Another tenant sees none of these managers (SEC-002).
        (await RecipientAsync(api, TestDatabase.TenantB, ana, new LocalDate(2026, 11, 15))).ShouldBe(EscalationRecipient.Hr);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The category through the public contract, in a tenant scope as Attendance reads it, at the instant of today of these tests.</summary>
    private protected static async Task<EscalationRecipient> RecipientAsync(ApiServer api, TenantId tenant, string employee, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>()
            .GetEscalationRecipientAsync(EmployeeId.From(Guid.Parse(employee)), date, ManagersToday, Token);
    }
}
