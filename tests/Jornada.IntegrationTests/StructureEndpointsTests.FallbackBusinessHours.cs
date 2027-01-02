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
/// <c>Approval.fallback_business_hours</c> for whoever a step waits for (03 §12.3 and RN-203, S-18; RN-220; <c>PA-F2-004-49</c>; BLK-F2-004 part 4j-2;
/// <see cref="IFallbackBusinessHours"/>): the value of the approver at their levels, and only the value of the tenant for a group or nobody in particular.
/// </summary>
public sealed partial class StructureEndpointsFallbackBusinessHoursTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RN_203_the_fallback_of_an_approver_comes_from_their_levels_and_the_one_of_a_group_only_from_the_tenant_even_with_the_key_set_at_one_employer()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var october = new LocalDate(2026, 10, 15);

        // Without values: the default of 03 §12.3, Monday to Friday 09:00–18:00 without breaks, for both.
        var byDefault = await ForApproverAsync(api, TestDatabase.TenantA, ana, october);
        (byDefault!.Days.Count, byDefault.Start, byDefault.End, byDefault.Breaks.Count, byDefault.ValueId).ShouldBe((5, new LocalTime(9, 0), new LocalTime(18, 0), 0, (Guid?)null));
        (await OfTenantAsync(api, TestDatabase.TenantA, october)).ValueId.ShouldBeNull();

        // A value that is not of its kind is refused when it is saved (the end before the start).
        var (refused, _, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Approval/fallback_business_hours", Value("Tenant", null, "2026-10-01", Hours("18:00", "09:00")));
        refused.ShouldBe(HttpStatusCode.BadRequest);
        var (unnamed, _, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Approval/fallback_business_hours", Value("Tenant", null, "2026-10-01", new JsonObject
        {
            ["days"] = new JsonArray("Mon"),
            ["start"] = "09:00",
            ["end"] = "18:00",
            ["breaks"] = new JsonArray(),
            ["zone"] = "America/Tijuana",
        }));
        unnamed.ShouldBe(HttpStatusCode.BadRequest, "an unknown property is refused (PA-F2-004-76)");

        // Only whoever configures the policies saves it (Policy.Configure, TenantAdmin; 07: PUT /policies/{policy}/{key} "ADM"): HR reads, never writes.
        var (forbidden, _, _) = await SendAsync(hr, HttpMethod.Put, $"{Policies}/Approval/fallback_business_hours", Value("Tenant", null, "2026-10-01", Hours("08:00", "17:00")));
        forbidden.ShouldBe(HttpStatusCode.Forbidden);

        // From 1-oct: 08:00–17:00 for the tenant and 10:00–14:00 with a break for the employer of Ana only.
        await SaveAsync(Value("Tenant", null, "2026-10-01", Hours("08:00", "17:00")));
        await SaveAsync(Value("Employer", alfa, "2026-10-01", Hours("10:00", "14:00", new JsonObject { ["start"] = "12:00", ["end"] = "12:30" })));

        var approver = await ForApproverAsync(api, TestDatabase.TenantA, ana, october);
        var group = await OfTenantAsync(api, TestDatabase.TenantA, october);

        (approver!.Start, approver.End, approver.Breaks.Single()).ShouldBe((new LocalTime(10, 0), new LocalTime(14, 0), new FallbackBreak(new LocalTime(12, 0), new LocalTime(12, 30))));
        (group.Start, group.End).ShouldBe((new LocalTime(8, 0), new LocalTime(17, 0)), "the group never takes the value of one employer (PA-F2-004-49)");
        approver.ValueId.ShouldNotBe(group.ValueId);

        // Before the hire (5-jan-2026) and from another tenant, Ana is not placed; the tenant B has none of the values of A.
        (await ForApproverAsync(api, TestDatabase.TenantA, ana, new LocalDate(2026, 1, 4))).ShouldBeNull();
        (await ForApproverAsync(api, TestDatabase.TenantB, ana, october)).ShouldBeNull();
        (await OfTenantAsync(api, TestDatabase.TenantB, october)).ValueId.ShouldBeNull();

        async Task SaveAsync(JsonObject value)
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Approval/fallback_business_hours", value);
            status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Hours(string start, string end, params JsonObject[] breaks) => new()
    {
        ["days"] = new JsonArray("Mon", "Tue", "Wed", "Thu", "Fri"),
        ["start"] = start,
        ["end"] = end,
        ["breaks"] = new JsonArray([.. breaks]),
    };

    /// <summary>The fallback of an approver through the public contract, in a tenant scope as Requests reads it.</summary>
    private protected static async Task<FallbackBusinessHours?> ForApproverAsync(ApiServer api, TenantId tenant, string employee, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<IFallbackBusinessHours>().GetForApproverAsync(EmployeeId.From(Guid.Parse(employee)), date, Token);
    }

    /// <summary>The fallback of the level <c>Tenant</c> through the public contract.</summary>
    private protected static async Task<FallbackBusinessHours> OfTenantAsync(ApiServer api, TenantId tenant, LocalDate date)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<IFallbackBusinessHours>().GetOfTenantAsync(date, Token);
    }
}
