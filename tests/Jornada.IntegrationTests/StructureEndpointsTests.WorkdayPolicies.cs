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
/// The values of the <c>Attendance</c> policies that the calculation of a workday and the escalation of its missing punches read (BLK-F1-017 part 17a-3; 03 §12.3, RN-220, RN-222; 05 §3.4
/// <c>IOrganizationQueries.GetWorkdayPoliciesAsync</c>): each one of the most specific level where the worker is on the date of the workday, or the default.
/// </summary>
public sealed partial class StructureEndpointsWorkdayPoliciesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task The_policies_of_a_workday_come_from_the_most_specific_level_on_its_date_and_a_worker_not_placed_on_it_has_none()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var october = new LocalDate(2026, 10, 15);

        // Without values of the tenant: the defaults of 03 §12.3.
        var defaults = new WorkdayPolicies(
            Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Duration.FromSeconds(60), Duration.Zero, true,
            null, Duration.FromMinutes(10), Duration.FromDays(2));
        (await WorkdayPoliciesAsync(api, TestDatabase.TenantA, ana, october)).ShouldBe(defaults);

        // From 1-oct, at every level of the worker.
        await SaveAsync("Attendance/workday_association_window_minutes", Value("Tenant", null, "2026-10-01", 180));
        await SaveAsync("Attendance/segment_merge_gap_hours", Value("Tenant", null, "2026-10-01", 5));
        await SaveAsync("Attendance/segment_merge_gap_hours", Value("WorkSite", centro, "2026-10-01", 4));
        await SaveAsync("Attendance/missing_clockout_grace_hours", Value("Employer", alfa, "2026-10-01", 2));
        await SaveAsync("Attendance/open_workday_max_hours", Value("Employee", ana, "2026-10-01", 12));
        await SaveAsync("Attendance/duplicate_window_seconds", Value("Tenant", null, "2026-10-01", 30));
        await SaveAsync("Attendance/break_overrun_grace_minutes", Value("WorkSite", centro, "2026-10-01", 10));
        var notCounting = Value("Employee", ana, "2026-10-01", false);
        notCounting["acceptLegalWarning"] = true; // RN-071: not counting the early arrival needs the legal warning accepted
        await SaveAsync("Attendance/early_arrival_counts", notCounting);
        await SaveAsync("Attendance/grace_in_minutes", Value("Employer", alfa, "2026-10-01", 5)); // BLK-F1-032: MET-005 reads it
        await SaveAsync("Attendance/reminder_in_minutes", Value("Tenant", null, "2026-10-01", 15));
        await SaveAsync("Attendance/missing_punch_escalation_days", Value("Employer", alfa, "2026-10-01", 3)); // BLK-F1-017 part 17d-3b: RN-025

        (await WorkdayPoliciesAsync(api, TestDatabase.TenantA, ana, october)).ShouldBe(new WorkdayPolicies(
            Duration.FromMinutes(180), Duration.FromHours(4), Duration.FromHours(2), Duration.FromHours(12), Duration.FromSeconds(30), Duration.FromMinutes(10), false,
            Duration.FromMinutes(5), Duration.FromMinutes(15), Duration.FromDays(3)));

        // The values of the date of the workday (RN-222): on 30-sep none was in force yet. Before the hire (5-jan-2026) and in another tenant, nothing.
        (await WorkdayPoliciesAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 9, 30))).ShouldBe(defaults);
        (await WorkdayPoliciesAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 1, 4))).ShouldBeNull();
        (await WorkdayPoliciesAsync(api, TestDatabase.TenantB, ana, october)).ShouldBeNull();

        async Task SaveAsync(string key, JsonObject value)
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/{key}", value);
            status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The policies of the workday through the public contract, in a tenant scope as Attendance reads them.</summary>
    private protected static async Task<WorkdayPolicies?> WorkdayPoliciesAsync(ApiServer api, TenantId tenant, string employee, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().GetWorkdayPoliciesAsync(EmployeeId.From(Guid.Parse(employee)), date, Token);
    }
}
