using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// What an export for the authority reads from Organization (BLK-F1-029 part 29f-1; RF-AUT-001 CA1): the employer with its RFC and its registrations
/// (<see cref="IOrganizationQueries.GetEmployerProfileAsync"/>), the code and the name of the work sites (<see cref="IOrganizationQueries.GetWorkSiteLabelsAsync"/>)
/// and, page by page, the labour relations that touch a period with their numbers and adscriptions, those that ended in it included
/// (<see cref="IOrganizationQueries.ListEmployerEmploymentsAsync"/>).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected static readonly DateInterval FebruaryToMarch = new(new LocalDate(2026, 2, 1), new LocalDate(2026, 3, 31));
}

public sealed partial class StructureEndpointsExportSourcesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task An_export_reads_the_employer_with_its_registrations_the_work_sites_and_the_relations_of_a_period_including_those_that_ended_in_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (norte, _) = await WorkSiteAsync(admin, "MTY-01", alfa);
        var (beta, gdl) = await StructureAsync(admin, "BBB990101AB1", "GDL-01");

        // The registrations: one of the whole employer, one of MTY-01, and one of CDMX-01 that went inactive.
        await RegistrationAsync(admin, alfa, "Y1234567890", null);
        await RegistrationAsync(admin, alfa, "Y2234567890", norte);
        var closed = await RegistrationAsync(admin, alfa, "Y3234567890", centro);
        (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{alfa}/registrations/{closed}/deactivate")).Status.ShouldBe(HttpStatusCode.OK);

        var profile = (await OrganizationAsync(
            api, TestDatabase.TenantA, static (queries, employer) => queries.GetEmployerProfileAsync(employer, Token), Guid.Parse(alfa))).ShouldNotBeNull();
        (profile.LegalName, profile.Rfc).ShouldBe(("Razón social CPR990101AB1", "CPR990101AB1"));
        profile.Registrations.Select(static registration => (registration.Number, registration.WorkSiteId, registration.Active))
            .ShouldBe([("Y1234567890", (Guid?)null, true), ("Y2234567890", Guid.Parse(norte), true), ("Y3234567890", Guid.Parse(centro), false)]);
        profile.RegistrationNumberFor(Guid.Parse(norte)).ShouldBe("Y2234567890");
        profile.RegistrationNumberFor(Guid.Parse(centro)).ShouldBe("Y1234567890", "the one of CDMX-01 is inactive");
        (await OrganizationAsync(api, TestDatabase.TenantB, static (queries, employer) => queries.GetEmployerProfileAsync(employer, Token), Guid.Parse(alfa)))
            .ShouldBeNull("another tenant does not see it");

        var labels = await OrganizationAsync(
            api,
            TestDatabase.TenantA,
            static (queries, sites) => queries.GetWorkSiteLabelsAsync(sites, Token),
            (IReadOnlyCollection<Guid>)[Guid.Parse(centro), Guid.Parse(norte), Guid.NewGuid()]);
        labels.Values.OrderBy(static label => label.Code, StringComparer.Ordinal).Select(static label => (label.Code, label.Name))
            .ShouldBe([("CDMX-01", "Centro CDMX-01"), ("MTY-01", "Centro MTY-01")]);

        // Ana moves to MTY-01 on 1-mar; Beto leaves on 15-feb and comes back on 10-mar with another number; Dani passes to Beta on 15-mar; Eva left
        // before February and Fer arrives after March; Gil works for Beta only. At the edges of the period (the last day worked is inclusive, RF-ADM-015):
        // Hugo's last day is 1-feb, the first of the period, and Iris's is 31-jan, the day before; Juan arrives on 31-mar, the last day.
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/assignments", Assignment("2026-03-01", norte))).Status.ShouldBe(HttpStatusCode.Created);
        var beto = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{beto}/terminate", Termination("2026-02-15"))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{beto}/rehire", Rehire(alfa, centro, "E-102", "2026-03-10"))).Status.ShouldBe(HttpStatusCode.OK);
        var dani = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));
        var (moved, transfer, _) = await SendAsync(hr, HttpMethod.Post, $"{Employees}/{dani}/transfer", Transfer("2026-03-15", beta, gdl, "B-004", keepSeniority: true));
        moved.ShouldBe(HttpStatusCode.OK, transfer.ToJsonString());
        var eva = await WorkerIdAsync(hr, Worker("E-005", alfa, centro, kioskOnly: true));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{eva}/terminate", Termination("2026-01-20"))).Status.ShouldBe(HttpStatusCode.OK);
        await WorkerIdAsync(hr, HiredOn(Worker("E-006", alfa, centro, kioskOnly: true), "2026-04-01"));
        var gil = await WorkerIdAsync(hr, Worker("B-007", beta, gdl, kioskOnly: true));
        var hugo = await WorkerIdAsync(hr, Worker("E-008", alfa, centro, kioskOnly: true));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{hugo}/terminate", Termination("2026-02-01"))).Status.ShouldBe(HttpStatusCode.OK);
        var iris = await WorkerIdAsync(hr, Worker("E-009", alfa, centro, kioskOnly: true));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{iris}/terminate", Termination("2026-01-31"))).Status.ShouldBe(HttpStatusCode.OK);
        var juan = await WorkerIdAsync(hr, HiredOn(Worker("E-010", alfa, centro, kioskOnly: true), "2026-03-31"));
        var codes = new Dictionary<Guid, string> { [Guid.Parse(centro)] = "CDMX-01", [Guid.Parse(norte)] = "MTY-01", [Guid.Parse(gdl)] = "GDL-01" };

        // One worker per page: every relation of the worker comes in the same page, and the pages cover each worker once.
        var pages = new List<IReadOnlyList<EmployerEmployment>>();
        EmployeeId? after = null;
        while (true)
        {
            var page = await RosterAsync(api, TestDatabase.TenantA, alfa, after, limit: 1);
            if (page.Count == 0)
            {
                break;
            }

            page.Select(static relation => relation.Employee).Distinct().Count().ShouldBe(1);
            pages.Add(page);
            after = page[^1].Employee;
        }

        var all = pages.SelectMany(static page => page).ToList();
        var whole = await RosterAsync(api, TestDatabase.TenantA, alfa, null, limit: 200);
        all.Select(static relation => relation.Employee).ShouldBe(whole.Select(static relation => relation.Employee), "one page of all says the same, in the same order");
        all.Select(static relation => relation.Employee.Value.ToString()).Distinct().ShouldBe([ana, beto, dani, hugo, juan], ignoreOrder: true);
        all.ShouldNotContain(relation => relation.Employee.Value.ToString() == iris, "her last day was the day before the period");
        Describe(all, ana).ShouldBe(["E-001 2026-01-05..open: CDMX-01 2026-01-05..2026-03-01, MTY-01 2026-03-01..open"]);
        Describe(all, beto).ShouldBe(["E-002 2026-01-05..2026-02-15: CDMX-01 2026-01-05..2026-02-16", "E-102 2026-03-10..open: CDMX-01 2026-03-10..open"]);
        Describe(all, dani).ShouldBe(["E-004 2026-01-05..2026-03-14: CDMX-01 2026-01-05..2026-03-15"]);
        Describe(all, hugo).ShouldBe(["E-008 2026-01-05..2026-02-01: CDMX-01 2026-01-05..2026-02-02"]);
        Describe(all, juan).ShouldBe(["E-010 2026-03-31..open: CDMX-01 2026-03-31..open"]);

        var atBeta = await RosterAsync(api, TestDatabase.TenantA, beta, null, limit: 200);
        atBeta.Select(static relation => relation.Employee.Value.ToString()).ShouldBe([dani, gil], ignoreOrder: true);
        Describe(atBeta, dani).ShouldBe(["B-004 2026-03-15..open: GDL-01 2026-03-15..open"]);
        (await RosterAsync(api, TestDatabase.TenantB, alfa, null, limit: 200)).ShouldBeEmpty("another tenant does not see them");

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => RosterAsync(api, TestDatabase.TenantA, alfa, null, limit: 0));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => RosterAsync(api, TestDatabase.TenantA, alfa, null, limit: IOrganizationQueries.MaxEmployerEmploymentWorkers + 1));

        List<string> Describe(IEnumerable<EmployerEmployment> relations, string employee) =>
        [
            .. relations.Where(relation => relation.Employee.Value.ToString() == employee).Select(relation =>
                $"{relation.EmployeeNumber} {Day(relation.HireDate)}..{Day(relation.TerminationDate)}: "
                + string.Join(
                    ", ",
                    relation.Adscriptions.Select(adscription => $"{codes[adscription.WorkSiteId]} {Day(adscription.ValidFrom)}..{Day(adscription.ValidTo)}"))),
        ];

        static string Day(LocalDate? date) => date is { } day ? LocalDatePattern.Iso.Format(day) : "open";
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<string> RegistrationAsync(HttpClient admin, string employer, string number, string? workSite)
    {
        var (status, registration, _) = await SendAsync(
            admin, HttpMethod.Post, $"{Employers}/{employer}/registrations", new JsonObject { ["registrationNumber"] = number, ["workSiteId"] = workSite });
        status.ShouldBe(HttpStatusCode.Created, registration.ToJsonString());
        return (string)registration["id"]!;
    }

    private protected static Task<IReadOnlyList<EmployerEmployment>> RosterAsync(ApiServer api, TenantId tenant, string employer, EmployeeId? after, int limit) =>
        OrganizationAsync(api, tenant, (queries, id) => queries.ListEmployerEmploymentsAsync(id, FebruaryToMarch, after, limit, Token), Guid.Parse(employer));

    /// <summary>A query of the public contract, in a tenant scope as Reporting reads it.</summary>
    private protected static async Task<TResult> OrganizationAsync<TInput, TResult>(
        ApiServer api,
        TenantId tenant,
        Func<IOrganizationQueries, TInput, ValueTask<TResult>> query,
        TInput input)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await query(scope.ServiceProvider.GetRequiredService<IOrganizationQueries>(), input);
    }
}
