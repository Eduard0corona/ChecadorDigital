using System.Net;
using System.Text.Json.Nodes;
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
/// The values of the three keys of the weekly summary that its issuing reads (BLK-F1-028 part 28d-1; 03 §12.3, D21, D37, RN-220, RN-222; 05 §3.4
/// <c>IOrganizationQueries.GetTimesheetPoliciesAsync</c>): each one of the most specific level where the worker is on the date, or the default.
/// </summary>
public sealed partial class StructureEndpointsTimesheetPoliciesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task D21_D37_the_timesheet_policies_of_a_date_come_from_the_most_specific_level_on_it_and_a_worker_not_placed_on_it_has_none()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var october = new LocalDate(2026, 10, 15);

        // Without values of the tenant: the defaults of 03 §12.3, and the window of D37 (the bound of summary_delay_hours).
        var defaults = new TimesheetPolicies(true, 24, 5, 24);
        (await TimesheetPoliciesAsync(api, TestDatabase.TenantA, ana, october)).ShouldBe(defaults);

        // From 1-oct, at the levels of the worker.
        await SaveAsync("Correction/weekly_summary_enabled", Value("Employer", alfa, "2026-10-01", false));
        await SaveAsync("Correction/summary_delay_hours", Value("Tenant", null, "2026-10-01", 12));
        await SaveAsync("Correction/summary_delay_hours", Value("WorkSite", centro, "2026-10-01", 6));
        await SaveAsync("Correction/summary_response_days", Value("Employee", ana, "2026-10-01", 7));

        (await TimesheetPoliciesAsync(api, TestDatabase.TenantA, ana, october)).ShouldBe(new TimesheetPolicies(false, 6, 7, 24));

        // The values of the date (RN-222): on 30-sep none was in force yet. Before the hire (5-jan-2026) and in another tenant, nothing.
        (await TimesheetPoliciesAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 9, 30))).ShouldBe(defaults);
        (await TimesheetPoliciesAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 1, 4))).ShouldBeNull();
        (await TimesheetPoliciesAsync(api, TestDatabase.TenantB, ana, october)).ShouldBeNull();

        async Task SaveAsync(string key, JsonObject value)
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/{key}", value);
            status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The timesheet policies through the public contract, in a tenant scope as Attendance reads them.</summary>
    private protected static async Task<TimesheetPolicies?> TimesheetPoliciesAsync(ApiServer api, TenantId tenant, string employee, LocalDate day)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().GetTimesheetPoliciesAsync(EmployeeId.From(Guid.Parse(employee)), day, Token);
    }
}
