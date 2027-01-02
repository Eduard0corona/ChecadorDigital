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
/// The values of the <c>Correction</c> policies that the corrections read (BLK-F1-019 part 19c-1; 03 §12.3, RN-161, RN-163, RN-166, RN-220, RN-222; 05 §3.4
/// <c>IOrganizationQueries.GetCorrectionPoliciesAsync</c>): each one of the most specific level where the worker is on the date of the workday, or the default.
/// </summary>
public sealed partial class StructureEndpointsCorrectionPoliciesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task The_correction_policies_of_a_workday_come_from_the_most_specific_level_on_its_date_and_a_worker_not_placed_on_it_has_none()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var october = new LocalDate(2026, 10, 15);

        // Without values of the tenant: the defaults of 03 §12.3.
        var defaults = new CorrectionPolicies(true, 5, [3, 1], 30, "direct_manager", false);
        (await CorrectionPoliciesAsync(api, TestDatabase.TenantA, ana, october)).ShouldBe(defaults);

        // From 1-oct, at every level of the worker.
        await SaveAsync("Correction/manager_can_propose", Value("Employer", alfa, "2026-10-01", false));
        await SaveAsync("Correction/employee_response_days", Value("Tenant", null, "2026-10-01", 7));
        await SaveAsync("Correction/employee_response_days", Value("WorkSite", centro, "2026-10-01", 4));
        await SaveAsync("Correction/reminders_days_before", Value("Employee", ana, "2026-10-01", new JsonArray(2)));
        await SaveAsync("Correction/employee_request_window_days", Value("Tenant", null, "2026-10-01", 10));
        await SaveAsync("Correction/employee_request_approver", Value("Employer", alfa, "2026-10-01", "hr_of_scope"));
        await SaveAsync("Correction/reauth_on_accept", Value("Employee", ana, "2026-10-01", true));

        (await CorrectionPoliciesAsync(api, TestDatabase.TenantA, ana, october)).ShouldBe(new CorrectionPolicies(false, 4, [2], 10, "hr_of_scope", true));

        // The values of the date of the workday (RN-222): on 30-sep none was in force yet. Before the hire (5-jan-2026) and in another tenant, nothing.
        (await CorrectionPoliciesAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 9, 30))).ShouldBe(defaults);
        (await CorrectionPoliciesAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 1, 4))).ShouldBeNull();
        (await CorrectionPoliciesAsync(api, TestDatabase.TenantB, ana, october)).ShouldBeNull();

        async Task SaveAsync(string key, JsonObject value)
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/{key}", value);
            status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The correction policies through the public contract, in a tenant scope as TimeTracking reads them.</summary>
    private protected static async Task<CorrectionPolicies?> CorrectionPoliciesAsync(ApiServer api, TenantId tenant, string employee, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().GetCorrectionPoliciesAsync(EmployeeId.From(Guid.Parse(employee)), date, Token);
    }
}
