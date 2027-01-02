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
/// What a report reads from Organization (<see cref="IReportStructure"/>, BLK-F1-032 part 32d-1): the subtree of a department, the memberships of teams
/// with their validity, the names of departments and teams, and the largest policies of the closing of the evaluation; each in its tenant only.
/// </summary>
public sealed partial class StructureEndpointsReportStructureTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task A_report_reads_the_subtree_of_a_department_the_memberships_of_teams_their_names_and_the_largest_closing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (ventas, _) = await DepartmentAsync(admin, "VTA", "Ventas");
        var (mostrador, _) = await DepartmentAsync(admin, "MOS", "Mostrador", ventas);
        var (compras, _) = await DepartmentAsync(admin, "COM", "Compras");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        var inventarios = await TeamIdAsync(admin, "Inventarios");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members", Member(ana, "2026-10-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members/{ana}/end", End("2026-11-01"))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(bruno, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);

        (await ReportStructureAsync(api, TestDatabase.TenantA, (structure, token) => structure.GetDepartmentSubtreeAsync(Guid.Parse(ventas), token)))
            .ShouldBe([Guid.Parse(ventas), Guid.Parse(mostrador)], ignoreOrder: true);
        (await ReportStructureAsync(api, TestDatabase.TenantB, (structure, token) => structure.GetDepartmentSubtreeAsync(Guid.Parse(ventas), token)))
            .ShouldBeEmpty("another tenant does not have it: a 404 for the report");

        // October and November: Ana in Cierre until 31-oct (ValidTo is the first day out); Bruno joins Inventarios in December, outside.
        var autumn = new DateInterval(new LocalDate(2026, 10, 1), new LocalDate(2026, 11, 30));
        var memberships = await ReportStructureAsync(api, TestDatabase.TenantA, (structure, token) => structure.ListTeamMembershipsAsync(null, autumn, token));
        memberships.ShouldBe([new TeamMembershipPeriod(Guid.Parse(cierre), EmployeeId.From(Guid.Parse(ana)), new LocalDate(2026, 10, 1), new LocalDate(2026, 11, 1))]);
        memberships[0].Covers(new LocalDate(2026, 10, 31)).ShouldBeTrue();
        memberships[0].Covers(new LocalDate(2026, 11, 1)).ShouldBeFalse();
        (await ReportStructureAsync(api, TestDatabase.TenantA, (structure, token) => structure.ListTeamMembershipsAsync([Guid.Parse(inventarios)], autumn, token)))
            .ShouldBeEmpty();
        (await ReportStructureAsync(api, TestDatabase.TenantB, (structure, token) => structure.ListTeamMembershipsAsync(null, autumn, token))).ShouldBeEmpty();

        var departments = await ReportStructureAsync(
            api, TestDatabase.TenantA, (structure, token) => structure.GetDepartmentNamesAsync([Guid.Parse(ventas), Guid.Parse(compras), Guid.NewGuid()], token));
        departments.Values.ShouldBe(["Ventas", "Compras"], ignoreOrder: true);
        (await ReportStructureAsync(api, TestDatabase.TenantA, (structure, token) => structure.GetTeamNamesAsync([Guid.Parse(cierre)], token)))
            .ShouldBe(new Dictionary<Guid, string> { [Guid.Parse(cierre)] = "Cierre de mes" });
        (await ReportStructureAsync(api, TestDatabase.TenantB, (structure, token) => structure.GetTeamNamesAsync([Guid.Parse(cierre)], token))).ShouldBeEmpty();

        // The defaults of 03 §12.3 (16 h and 6 h), and a larger value of a team in force in the range wins for the whole report (S5).
        (await ReportStructureAsync(api, TestDatabase.TenantA, (structure, token) => structure.GetLargestEvaluationClosingAsync(autumn, token)))
            .ShouldBe(new EvaluationClosingPolicies(Duration.FromHours(16), Duration.FromHours(6)));
        var (set, body, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Attendance/open_workday_max_hours", Value("Team", cierre, "2026-11-15", 20));
        set.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        (await ReportStructureAsync(api, TestDatabase.TenantA, (structure, token) => structure.GetLargestEvaluationClosingAsync(autumn, token)))
            .ShouldBe(new EvaluationClosingPolicies(Duration.FromHours(20), Duration.FromHours(6)));
        var october = new DateInterval(new LocalDate(2026, 10, 1), new LocalDate(2026, 10, 31));
        (await ReportStructureAsync(api, TestDatabase.TenantA, (structure, token) => structure.GetLargestEvaluationClosingAsync(october, token)))
            .OpenWorkdayMax.ShouldBe(Duration.FromHours(16), "the value is not in force in October");
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<TResult> ReportStructureAsync<TResult>(
        ApiServer api, TenantId tenant, Func<IReportStructure, CancellationToken, ValueTask<TResult>> query)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await query(scope.ServiceProvider.GetRequiredService<IReportStructure>(), Token);
    }
}
