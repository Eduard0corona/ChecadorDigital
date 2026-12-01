using System.Linq.Expressions;
using System.Security.Claims;
using Jornada.Api.Auth;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The scope of a permission over the employees (05 §4.6) as the host resolves it from the matrix and the assignments, and the authorization of a
/// permission about one employee (<c>AuthorizeAsync(user, employeeId, "Timesheet.View")</c>). The assignments and the structure of the organization are
/// doubles; no database.
/// </summary>
public sealed class ScopeAuthorizationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199a000-0000-7000-8000-00000000000a"));
    private static readonly UserId Person = UserId.From(Guid.Parse("0199d000-0000-7000-8000-000000000001"));
    private static readonly Guid EmployerX = Guid.Parse("0199d000-0000-7000-8000-0000000000e1");
    private static readonly Guid SiteY = Guid.Parse("0199d000-0000-7000-8000-0000000000e2");
    private static readonly EmployeeId InX = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000011"));
    private static readonly EmployeeId InY = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000012"));
    private static readonly EmployeeId OwnRecord = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000013"));

    [Fact]
    public async Task The_scope_of_a_permission_is_the_union_of_its_grants_each_bounded_by_its_assignment()
    {
        var worker = await ResolveAsync(Permissions.TimesheetView, Assigned(Roles.Employee, AssignmentScope.Self));
        worker.IncludesOwnRecords.ShouldBeTrue();
        worker.Person.ShouldBe(Person);
        worker.Units.ShouldBeEmpty();
        worker.IncludesTeam.ShouldBeFalse();

        var hr = await ResolveAsync(
            Permissions.TimesheetView,
            Assigned(Roles.Employee, AssignmentScope.Self),
            Assigned(Roles.HrGeneralist, AssignmentScope.Employer, EmployerX),
            Assigned(Roles.Payroll, AssignmentScope.WorkSite, SiteY));
        hr.IsWholeTenant.ShouldBeFalse();
        hr.IncludesOwnRecords.ShouldBeTrue("S of the worker");
        hr.Units.ShouldBe([new OrganizationUnit(AssignmentScope.Employer, EmployerX), new OrganizationUnit(AssignmentScope.WorkSite, SiteY)], "O of HR and of payroll");

        (await ResolveAsync(Permissions.TimesheetView, Assigned(Roles.HrGeneralist, AssignmentScope.Tenant))).IsWholeTenant.ShouldBeTrue("O assigned to the tenant");
        (await ResolveAsync(Permissions.TimesheetView, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).IsWholeTenant.ShouldBeTrue("A");
        (await ResolveAsync(Permissions.TimesheetView, Assigned(Roles.TenantAdmin, AssignmentScope.Employer, EmployerX))).Units
            .ShouldBe([new OrganizationUnit(AssignmentScope.Employer, EmployerX)], "even A is bounded by an assignment to one employer: the narrower of both");

        var bounded = await ResolveAsync(Permissions.TimesheetView, Assigned(Roles.HrGeneralist, AssignmentScope.Self));
        bounded.IncludesOwnRecords.ShouldBeTrue("O bounded by an assignment to the person: their own records");
        bounded.Units.ShouldBeEmpty();
        bounded.IsWholeTenant.ShouldBeFalse();

        // The direct manager and the delegate are derived (D38, BLK-F1-002), not assigned: whatever the source gives as their scope, T is their team.
        foreach (var assignment in new[] { Roles.Manager, Roles.Delegate }.SelectMany(static manager => new[]
        {
            Assigned(manager, AssignmentScope.Team, EmployerX), Assigned(manager, AssignmentScope.Tenant), Assigned(manager, AssignmentScope.Employer, EmployerX),
        }))
        {
            var because = $"{assignment.Role.Code} assigned to {assignment.Scope}";
            var team = await ResolveAsync(Permissions.TimesheetView, assignment);
            team.IncludesTeam.ShouldBeTrue(because);
            team.Person.ShouldBe(Person, because);
            team.IsWholeTenant.ShouldBeFalse(because);
            team.IncludesOwnRecords.ShouldBeFalse(because);
            team.Units.ShouldBeEmpty(because);
        }

        (await ResolveAsync(Permissions.TimesheetView, Assigned(Roles.PlatformSupport, AssignmentScope.Tenant))).IsNothing
            .ShouldBeTrue("RF-PLT-007: support reaches a tenant through its own grant, never through a role");

        var own = await ResolveAsync(Permissions.MeView, Assigned(Roles.HrGeneralist, AssignmentScope.Employer, EmployerX));
        own.IncludesOwnRecords.ShouldBeTrue("S of every role (API-Me), whatever the scope of the assignment");
        own.Units.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_second_factor_a_role_of_HR_reaches_nobody_and_neither_do_a_condition_aggregates_or_a_missing_tenant()
    {
        (await ResolveAsync(Permissions.TimesheetView, multiFactor: false, Assigned(Roles.HrGeneralist, AssignmentScope.Tenant))).IsNothing.ShouldBeTrue("SEC-024");
        (await ResolveAsync(Permissions.TimesheetView, multiFactor: false, Assigned(Roles.Employee, AssignmentScope.Self))).IncludesOwnRecords
            .ShouldBeTrue("the worker needs no second factor");

        (await ResolveAsync(Permissions.PunchViewSelfie, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).IsNothing
            .ShouldBeTrue("a grant of sensitive data is a condition no block stores yet: it fails closed");
        var location = await ResolveAsync(Permissions.PunchViewLocation, Assigned(Roles.Employee, AssignmentScope.Self), Assigned(Roles.HrGeneralist, AssignmentScope.Tenant));
        location.IsWholeTenant.ShouldBeFalse("HR sees the location of others only with the grant");
        location.IncludesOwnRecords.ShouldBeTrue("the worker sees their own without condition");

        (await ResolveAsync(Permissions.ReportView, Assigned(Roles.ExecutiveViewer, AssignmentScope.Tenant))).IsNothing.ShouldBeTrue("D40: aggregates, never one employee");
        (await ResolveAsync(Permissions.RoleManage, Assigned(Roles.HrGeneralist, AssignmentScope.Tenant))).IsNothing.ShouldBeTrue("HR does not hold it");
        (await ResolveAsync(new PermissionCode("Nowhere.ToBeFound"), Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).IsNothing.ShouldBeTrue();
        (await ResolveAsync(default, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).IsNothing.ShouldBeTrue();
        (await ResolveAsync(Permissions.TimesheetView, tenant: false, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).IsNothing.ShouldBeTrue("no tenant, no role");

        await using var provider = Services([Assigned(Roles.TenantAdmin, AssignmentScope.Tenant)]);
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = provider.CreateAsyncScope();
        var resolver = scope.ServiceProvider.GetRequiredService<IScopeResolver>();
        (await resolver.ResolveAsync(new ClaimsPrincipal(new ClaimsIdentity()), Permissions.TimesheetView, TestContext.Current.CancellationToken)).IsNothing
            .ShouldBeTrue("anonymous");
        resolver.ShouldBeSameAs(scope.ServiceProvider.GetRequiredService<EffectivePermissions>(), "one resolution of the roles per request");
    }

    [Fact]
    public async Task The_permissions_over_others_are_those_a_role_of_the_session_holds_beyond_the_person_themselves()
    {
        (await OverOthersAsync(multiFactor: true, Assigned(Roles.Employee, AssignmentScope.Self)))
            .ShouldBeEmpty("a worker holds Report.View and Export.Authority for themselves only (09 §3.5: the web of HR is not theirs)");

        var hr = await OverOthersAsync(multiFactor: true, Assigned(Roles.Employee, AssignmentScope.Self), Assigned(Roles.HrGeneralist, AssignmentScope.Employer, EmployerX));
        hr.ShouldContain(Permissions.ReportView);
        hr.ShouldContain(Permissions.PunchView);
        hr.ShouldNotContain(Permissions.MeView, "S of every role");
        hr.ShouldBe([.. PermissionMatrix.Definitions.Select(static definition => definition.Permission).Where(hr.Contains)], "in the order of the matrix");

        (await OverOthersAsync(multiFactor: false, Assigned(Roles.HrGeneralist, AssignmentScope.Tenant))).ShouldBeEmpty("SEC-024: HR counts only after a second factor");
        (await OverOthersAsync(multiFactor: true, Assigned(Roles.ExecutiveViewer, AssignmentScope.Tenant))).ShouldContain(Permissions.ReportView, "aggregates are over others");
    }

    [Fact]
    public async Task SEC_028_a_permission_about_one_employee_needs_the_employee_in_its_scope_not_only_the_permission()
    {
        var hr = await AuthorizerAsync(Assigned(Roles.HrGeneralist, AssignmentScope.Employer, EmployerX));
        (await hr(InX)).ShouldBeTrue();
        (await hr(InY)).ShouldBeFalse("HR holds Timesheet.View, but this employee is outside its employer");
        (await hr(null)).ShouldBeTrue("without an employee, holding the permission is enough");

        var admin = await AuthorizerAsync(Assigned(Roles.TenantAdmin, AssignmentScope.Tenant));
        (await admin(InX)).ShouldBeTrue();
        (await admin(InY)).ShouldBeTrue();

        var worker = await AuthorizerAsync(Assigned(Roles.Employee, AssignmentScope.Self));
        (await worker(OwnRecord)).ShouldBeTrue();
        (await worker(InX)).ShouldBeFalse();

        var nobody = await AuthorizerAsync();
        (await nobody(OwnRecord)).ShouldBeFalse();
        (await nobody(null)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_policy_is_named_after_each_permission_of_the_matrix_and_any_other_name_is_the_one_the_host_registered()
    {
        await using var provider = Services([], services => services.AddAuthorizationBuilder().AddPolicy("member", static policy => policy.RequireRole("x")));
        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();

        policies.ShouldBeOfType<PermissionPolicyProvider>();
        var timesheet = (await policies.GetPolicyAsync("Timesheet.View")).ShouldNotBeNull();
        timesheet.Requirements.OfType<DenyAnonymousAuthorizationRequirement>().ShouldHaveSingleItem();
        timesheet.Requirements.OfType<PermissionRequirement>().ShouldBe([new PermissionRequirement(Permissions.TimesheetView)]);
        foreach (var definition in PermissionMatrix.Definitions)
        {
            (await policies.GetPolicyAsync(definition.Permission.Value)).ShouldNotBeNull(definition.Permission.Value);
        }

        (await policies.GetPolicyAsync("Nowhere.ToBeFound")).ShouldBeNull();
        (await policies.GetPolicyAsync("timesheet.view")).ShouldBeNull("the names are exact");
        (await policies.GetPolicyAsync("member")).ShouldNotBeNull().Requirements.OfType<RolesAuthorizationRequirement>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_host_uses_the_permission_policies_and_its_structure_of_the_organization_fails_closed_until_it_has_one()
    {
        factory.Services.GetRequiredService<IAuthorizationPolicyProvider>().ShouldBeOfType<PermissionPolicyProvider>();
        await using var scope = factory.Services.CreateAsyncScope();
        var structure = scope.ServiceProvider.GetRequiredService<IEmployeeScopeFilter>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // BLK-F1-002 brings employees, adscriptions and closure tables; until then nobody is inside a unit, a team or the records of a person.
        foreach (var narrow in new[] { EmployeeScope.OwnRecordsOf(Person), EmployeeScope.TeamOf(Person), EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, EmployerX)) })
        {
            (await structure.ContainsAsync(narrow, InX, cancellationToken)).ShouldBeFalse();
            structure.InScope(narrow).Compile()(InX).ShouldBeFalse();
            (await narrow.IncludesAsync(InX, structure, cancellationToken)).ShouldBeFalse();
        }

        (await EmployeeScope.WholeTenant.IncludesAsync(InX, structure, cancellationToken)).ShouldBeTrue();
    }

    private static AssignedRole Assigned(Role role, AssignmentScope scope, Guid? scopeId = null) => new(role, scope, scopeId);

    private static async Task<IReadOnlyList<PermissionCode>> OverOthersAsync(bool multiFactor, params AssignedRole[] assigned)
    {
        await using var provider = Services(assigned);
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<EffectivePermissions>().PermissionsOverOthersAsync(User(multiFactor), TestContext.Current.CancellationToken);
    }

    private static Task<EmployeeScope> ResolveAsync(PermissionCode permission, params AssignedRole[] assigned) => ResolveAsync(permission, multiFactor: true, assigned);

    private static Task<EmployeeScope> ResolveAsync(PermissionCode permission, bool multiFactor, params AssignedRole[] assigned) =>
        ResolveAsync(permission, multiFactor, tenant: true, assigned);

    private static Task<EmployeeScope> ResolveAsync(PermissionCode permission, bool tenant, AssignedRole assigned) =>
        ResolveAsync(permission, multiFactor: true, tenant, [assigned]);

    private static async Task<EmployeeScope> ResolveAsync(PermissionCode permission, bool multiFactor, bool tenant, AssignedRole[] assigned)
    {
        await using var provider = Services(assigned);
        using var tenantScope = tenant ? TenantScope.Begin(Tenant) : null;
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IScopeResolver>().ResolveAsync(User(multiFactor), permission, TestContext.Current.CancellationToken);
    }

    /// <summary>Asks <c>AuthorizeAsync(user, employee, "Timesheet.View")</c> of the real authorization service of the host, with these assignments.</summary>
    private static Task<Func<EmployeeId?, Task<bool>>> AuthorizerAsync(params AssignedRole[] assigned)
    {
        Func<EmployeeId?, Task<bool>> authorize = async employee =>
        {
            await using var provider = Services(assigned);
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
            var result = await authorization.AuthorizeAsync(User(multiFactor: true), employee is { } id ? id : null, Permissions.TimesheetView.Value);
            return result.Succeeded;
        };
        return Task.FromResult(authorize);
    }

    private static ServiceProvider Services(AssignedRole[] assigned, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJornadaPermissions();
        services.AddScoped<IAssignedRoles>(_ => new FixedRoles(assigned));
        services.AddScoped<IEmployeeScopeFilter>(_ => new Structure());
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static ClaimsPrincipal User(bool multiFactor)
    {
        List<Claim> claims = [new("sub", Person.ToString())];
        claims.Add(new Claim("amr", "pwd"));
        if (multiFactor)
        {
            claims.Add(new Claim("amr", PermissionAuthorization.MultiFactor));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private sealed class FixedRoles(IReadOnlyList<AssignedRole> assigned) : IAssignedRoles
    {
        public ValueTask<IReadOnlyList<AssignedRole>> GetAsync(UserId user, CancellationToken cancellationToken) =>
            ValueTask.FromResult(user == Person ? assigned : []);
    }

    /// <summary>A double of the structure: <see cref="InX"/> in employer X, <see cref="InY"/> at site Y, <see cref="OwnRecord"/> the record of the person.</summary>
    private sealed class Structure : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope)
        {
            var reached = Reached(scope);
            return employee => reached.Contains(employee);
        }

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Reached(scope).Contains(employee));

        private static List<EmployeeId> Reached(EmployeeScope scope)
        {
            List<EmployeeId> reached = [];
            if (scope.IncludesOwnRecords && scope.Person == Person)
            {
                reached.Add(OwnRecord);
            }

            if (scope.Units.Any(static unit => unit.Id == EmployerX))
            {
                reached.Add(InX);
            }

            if (scope.Units.Any(static unit => unit.Id == SiteY))
            {
                reached.Add(InY);
            }

            return reached;
        }
    }
}
