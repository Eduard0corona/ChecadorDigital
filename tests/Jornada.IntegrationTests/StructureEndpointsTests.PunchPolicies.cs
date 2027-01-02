using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The values of the policies that the punch path reads, in the context of a punch (BLK-F1-006 parts 6b and 6d; 03 §12.3, RN-220; 05 §3.4
/// <c>IOrganizationQueries.GetPunchContextAsync</c>), the name of the work site of the receipt (07 <c>WorkSiteRef</c>) and the window of RN-023 that the
/// web reads with <c>GET /me/punch-context</c> (part 6i-2).
/// </summary>
public sealed partial class StructureEndpointsPunchPoliciesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task The_context_of_a_punch_carries_the_values_of_the_punch_of_the_most_specific_level_and_the_name_of_the_work_site()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));

        // Without values of the tenant: the defaults of 03 §12.3.
        var (before, _) = await PunchAndDayAsync(api, ana, MidOctober);
        before.WorkSiteName.ShouldBe("Centro CDMX-01");
        before.Policies.ShouldBe(new PunchPolicies(
            Duration.FromSeconds(60), Duration.FromSeconds(300), RiskSeverities.Medium, 50, Duration.FromHours(4), Duration.FromHours(16), Duration.FromHours(72), 100, 0, 250));

        // From 1-oct: the tenant shortens the window, the work site shortens it more, and the worker reviews only High signals.
        await SaveAsync("Attendance/duplicate_window_seconds", Value("Tenant", null, "2026-10-01", 30));
        await SaveAsync("Attendance/duplicate_window_seconds", Value("WorkSite", centro, "2026-10-01", 10));
        await SaveAsync("Verification/clock_skew_threshold_seconds", Value("Employer", alfa, "2026-10-01", 120));
        await SaveAsync("Verification/review_min_severity", Value("Employee", ana, "2026-10-01", RiskSeverities.High));
        await SaveAsync("Verification/risk_score_threshold", Value("Tenant", null, "2026-10-01", 80));
        await SaveAsync("Attendance/missing_clockout_grace_hours", Value("Employer", alfa, "2026-10-01", 2));
        await SaveAsync("Attendance/open_workday_max_hours", Value("Employee", ana, "2026-10-01", 12));
        await SaveAsync("Verification/offline_max_window_hours", Value("WorkSite", centro, "2026-10-01", 24));
        await SaveAsync("Verification/max_accuracy_m", Value("WorkSite", centro, "2026-10-01", 50));
        await SaveAsync("Verification/margin_m", Value("Tenant", null, "2026-10-01", 15));

        var (october, _) = await PunchAndDayAsync(api, ana, MidOctober);
        october.Policies.ShouldBe(new PunchPolicies(
            Duration.FromSeconds(10), Duration.FromSeconds(120), RiskSeverities.High, 80, Duration.FromHours(2), Duration.FromHours(12), Duration.FromHours(24), 50, 15, 250));
        october.VerificationRule.RuleId.ShouldBeNull("the values of the punch do not name a rule: the rule by default stays");

        // The values are those of the day of the punch: in September none was in force yet.
        var (september, _) = await PunchAndDayAsync(api, ana, Instant.FromUtc(2026, 9, 15, 15, 0));
        september.Policies.ShouldBe(before.Policies);

        // The web reads the window of the person with the day of /me/punch-context, so it sends no second punch of the same type within it (RN-023,
        // RF-MAR-005 CA2): the 10 s of the work site.
        var person = await WorkerPersonAsync(identity, ana, workMode: null);
        await using (var server = await StartAtAsync(identity, MidOctober))
        {
            using var client = await ClientAsync(identity, server, person);
            var (read, context, _) = await SendAsync(client, HttpMethod.Get, MyPunchContextPath);
            read.ShouldBe(HttpStatusCode.OK, context.ToJsonString());
            ((int?)context["duplicateWindowSeconds"]).ShouldBe(10, context.ToJsonString());
        }

        async Task SaveAsync(string key, JsonObject value)
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/{key}", value);
            status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        }
    }
}
