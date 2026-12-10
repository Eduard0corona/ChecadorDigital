using System.Linq.Expressions;
using System.Security.Claims;
using Jornada.Api.Auth;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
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
        worker.Employee.ShouldBe(OwnRecord, "the employee record of the person, the link of their membership");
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
            team.TeamReach.ShouldBe(ManagerReach.DirectReports, because + ": the policy of every tenant until BLK-F1-005");
            team.Employee.ShouldBe(OwnRecord, because);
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
    public async Task A_person_without_an_employee_record_has_neither_own_records_nor_a_team_and_the_record_is_read_once_per_request()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var members = new Members(employee: null);
        await using (var provider = Services([Assigned(Roles.Employee, AssignmentScope.Self), Assigned(Roles.HrGeneralist, AssignmentScope.Self)], members))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            var resolver = scope.ServiceProvider.GetRequiredService<IScopeResolver>();
            (await resolver.ResolveAsync(User(multiFactor: true), Permissions.TimesheetView, cancellationToken)).IsNothing
                .ShouldBeTrue("S, and O bounded to the person, need their employee record (an administrator who is no worker)");
        }

        await using (var provider = Services([Assigned(Roles.Manager, AssignmentScope.Self)], members))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IScopeResolver>().ResolveAsync(User(multiFactor: true), Permissions.TimesheetView, cancellationToken))
                .IsNothing.ShouldBeTrue("T is the team of an employee record");
        }

        var linked = new Members(OwnRecord);
        await using (var provider = Services([Assigned(Roles.Employee, AssignmentScope.Self), Assigned(Roles.HrGeneralist, AssignmentScope.Employer, EmployerX)], linked))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            var resolver = scope.ServiceProvider.GetRequiredService<IScopeResolver>();
            (await resolver.ResolveAsync(User(multiFactor: true), Permissions.TimesheetView, cancellationToken)).Employee.ShouldBe(OwnRecord);
            (await resolver.ResolveAsync(User(multiFactor: true), Permissions.MeView, cancellationToken)).Employee.ShouldBe(OwnRecord);
            (await resolver.ResolveAsync(User(multiFactor: true), Permissions.OrganizationManage, cancellationToken)).Employee
                .ShouldBeNull("HR manages its employer: nothing of the person, so the record is not needed");
            linked.Questions.ShouldBe(1, "the employee record of the person is read once per request, and only when a grant needs it");
        }
    }

    [Fact]
    public async Task The_team_of_a_manager_goes_as_far_as_the_policy_of_the_tenant_read_once_per_request_and_only_for_a_team()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ReachPolicy(ManagerReach.WholeChain);
        await using (var provider = Services([Assigned(Roles.Manager, AssignmentScope.Self)], services => services.AddSingleton<IManagerReachPolicy>(policy)))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            var resolver = scope.ServiceProvider.GetRequiredService<IScopeResolver>();
            var team = await resolver.ResolveAsync(User(multiFactor: true), Permissions.TimesheetView, cancellationToken);
            team.IncludesTeam.ShouldBeTrue();
            team.TeamReach.ShouldBe(ManagerReach.WholeChain, "02 §5.2: the whole chain when the company sets it");
            (await resolver.ResolveAsync(User(multiFactor: true), Permissions.TimesheetView, cancellationToken)).TeamReach.ShouldBe(ManagerReach.WholeChain);
            policy.Questions.ShouldBe(1, "the policy is read once per request");
        }

        var unused = new ReachPolicy(ManagerReach.WholeChain);
        await using (var provider = Services(
            [Assigned(Roles.Employee, AssignmentScope.Self), Assigned(Roles.HrGeneralist, AssignmentScope.Employer, EmployerX)],
            services => services.AddSingleton<IManagerReachPolicy>(unused)))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IScopeResolver>().ResolveAsync(User(multiFactor: true), Permissions.TimesheetView, cancellationToken))
                .IncludesTeam.ShouldBeFalse();
            unused.Questions.ShouldBe(0, "only a grant of T needs the policy");
        }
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
    public async Task The_reach_among_an_audience_counts_only_its_roles_and_is_null_when_no_role_of_the_session_in_it_holds_the_permission()
    {
        // 04 REP-019: "RH · Dir (agregado) · Aud" (and the TenantAdmin), narrower than the roles that hold Report.View.
        Role[] audience = [Roles.HrGeneralist, Roles.TenantAdmin, Roles.Auditor, Roles.ExecutiveViewer];

        // A manager who is also HR of employer X: what HR reaches, never their team nor their own records.
        var both = (await AmongAsync(
            Permissions.ReportView, audience, multiFactor: true,
            Assigned(Roles.Employee, AssignmentScope.Self), Assigned(Roles.Manager, AssignmentScope.Team, EmployerX),
            Assigned(Roles.HrGeneralist, AssignmentScope.Employer, EmployerX))).ShouldNotBeNull();
        both.Units.ShouldBe([new OrganizationUnit(AssignmentScope.Employer, EmployerX)]);
        both.IncludesTeam.ShouldBeFalse("the team of the manager is not of the audience");
        both.IncludesOwnRecords.ShouldBeFalse("S of the worker is not of the audience");
        (await AmongAsync(Permissions.ReportView, audience, multiFactor: true, Assigned(Roles.Auditor, AssignmentScope.Tenant))).ShouldNotBeNull().IsWholeTenant
            .ShouldBeTrue();
        (await AmongAsync(Permissions.ReportView, audience, multiFactor: true, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).ShouldNotBeNull().IsWholeTenant
            .ShouldBeTrue();

        // Payroll of the whole tenant, a manager, the worker and support hold Report.View, but none is of the audience: the read is not theirs.
        (await AmongAsync(
            Permissions.ReportView, audience, multiFactor: true,
            Assigned(Roles.Payroll, AssignmentScope.Tenant), Assigned(Roles.Manager, AssignmentScope.Team, EmployerX), Assigned(Roles.Employee, AssignmentScope.Self),
            Assigned(Roles.PlatformSupport, AssignmentScope.Tenant))).ShouldBeNull();

        // The executive is of it, but aggregates reach no employee (D40): an empty read, not a refused one.
        (await AmongAsync(Permissions.ReportView, audience, multiFactor: true, Assigned(Roles.ExecutiveViewer, AssignmentScope.Tenant))).ShouldNotBeNull().IsNothing
            .ShouldBeTrue();

        // Without a second factor HR does not count (SEC-024); a role of the audience that does not hold the permission is not enough either.
        (await AmongAsync(Permissions.ReportView, audience, multiFactor: false, Assigned(Roles.HrGeneralist, AssignmentScope.Tenant))).ShouldBeNull("SEC-024");
        (await AmongAsync(Permissions.RoleManage, audience, multiFactor: true, Assigned(Roles.HrGeneralist, AssignmentScope.Tenant))).ShouldBeNull("HR does not hold it");
        (await AmongAsync(new PermissionCode("Nowhere.ToBeFound"), audience, multiFactor: true, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).ShouldBeNull();

        // Anonymous: nobody.
        await using var provider = Services([Assigned(Roles.TenantAdmin, AssignmentScope.Tenant)]);
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = provider.CreateAsyncScope();
        var resolver = scope.ServiceProvider.GetRequiredService<IScopeResolver>();
        (await resolver.ResolveAmongAsync(new ClaimsPrincipal(new ClaimsIdentity()), Permissions.ReportView, audience, TestContext.Current.CancellationToken))
            .ShouldBeNull("anonymous");
        await Should.ThrowAsync<ArgumentNullException>(
            async () => await resolver.ResolveAmongAsync(User(multiFactor: true), Permissions.ReportView, null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_grant_with_a_condition_reaches_only_through_the_resolution_of_that_condition_and_never_through_the_plain_one()
    {
        // RN-161: the direct manager proposes a correction "si política" (Mgr(Team, CompanyPolicy) in the matrix); HR proposes without condition.
        await using (var provider = Services([Assigned(Roles.Manager, AssignmentScope.Self)]))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            var resolver = scope.ServiceProvider.GetRequiredService<IScopeResolver>();
            var cancellationToken = TestContext.Current.CancellationToken;
            (await resolver.ResolveAsync(User(multiFactor: true), Permissions.CorrectionPropose, cancellationToken)).IsNothing
                .ShouldBeTrue("a grant with a condition fails closed where the condition is not asked about");
            var team = await resolver.ResolveConditionalAsync(User(multiFactor: true), Permissions.CorrectionPropose, PermissionCondition.CompanyPolicy, cancellationToken);
            team.IncludesTeam.ShouldBeTrue("the caller checks the policy of each worker of the team");
            team.IsWholeTenant.ShouldBeFalse();
            (await resolver.ResolveConditionalAsync(User(multiFactor: true), Permissions.CorrectionPropose, PermissionCondition.SensitiveDataGrant, cancellationToken))
                .IsNothing.ShouldBeTrue("only the grants of that condition");
            await Should.ThrowAsync<ArgumentException>(async () =>
                await resolver.ResolveConditionalAsync(User(multiFactor: true), Permissions.CorrectionPropose, PermissionCondition.None, cancellationToken));
        }

        await using (var provider = Services([Assigned(Roles.HrGeneralist, AssignmentScope.Tenant)]))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = provider.CreateAsyncScope();
            var resolver = scope.ServiceProvider.GetRequiredService<IScopeResolver>();
            var cancellationToken = TestContext.Current.CancellationToken;
            (await resolver.ResolveAsync(User(multiFactor: true), Permissions.CorrectionPropose, cancellationToken)).IsWholeTenant.ShouldBeTrue();
            (await resolver.ResolveConditionalAsync(User(multiFactor: true), Permissions.CorrectionPropose, PermissionCondition.CompanyPolicy, cancellationToken))
                .IsNothing.ShouldBeTrue("HR holds it without condition, so nothing more comes through the policy");
        }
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
    public void The_host_uses_the_permission_policies_and_registers_the_structure_of_the_organization_its_queries_and_the_members_of_the_identity()
    {
        factory.Services.GetRequiredService<IAuthorizationPolicyProvider>().ShouldBeOfType<PermissionPolicyProvider>();

        // Both read SQL (the tables of org and identity.TenantMembership), which this host has not: the integration tests cover them (StructureEndpointsTests.Scope).
        var registered = factory.Services.GetRequiredService<IServiceProviderIsService>();
        registered.IsService(typeof(IEmployeeScopeFilter)).ShouldBeTrue();
        registered.IsService(typeof(ITenantMembers)).ShouldBeTrue();
        registered.IsService(typeof(IManagerReachPolicy)).ShouldBeTrue();
        registered.IsService(typeof(IOrganizationQueries)).ShouldBeTrue();
    }

    [Fact]
    public async Task The_role_a_permission_is_used_with_could_authorize_whatever_the_request_does_and_the_request_keeps_it_for_the_audit_log()
    {
        // Audit.View: O(HrGeneralist), A(TenantAdmin), O(Auditor), G(DeviceAdmin, Organization, DeviceEntriesOnly), in the order of the columns of 07 §2.3.
        (await AuthorizingRoleAsync(Permissions.AuditView, multiFactor: true, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant), Assigned(Roles.HrGeneralist, AssignmentScope.Tenant)))
            .ShouldBe(Roles.HrGeneralist, "both reach the whole tenant: the first grant of the matrix, whatever the order of the assignments");
        (await AuthorizingRoleAsync(Permissions.AuditView, multiFactor: true, Assigned(Roles.DeviceAdmin, AssignmentScope.Tenant), Assigned(Roles.Auditor, AssignmentScope.Tenant)))
            .ShouldBe(Roles.Auditor, "a grant with a condition reaches nobody yet");
        (await AuthorizingRoleAsync(Permissions.AuditView, multiFactor: true, Assigned(Roles.DeviceAdmin, AssignmentScope.Tenant))).ShouldBe(Roles.DeviceAdmin, "the only role that holds it");

        // Organization.Manage: O(HrGeneralist) before A(TenantAdmin). With a department of HR, only the administrator covers a work site outside it, and
        // the request could be about one: the administrator, whose reach covers anything the command did. The same with HR over the person themselves.
        var department = Guid.CreateVersion7();
        (await AuthorizingRoleAsync(Permissions.OrganizationManage, multiFactor: true, Assigned(Roles.HrGeneralist, AssignmentScope.Department, department), Assigned(Roles.TenantAdmin, AssignmentScope.Tenant)))
            .ShouldBe(Roles.TenantAdmin, "the first grant of the matrix is of a role that does not reach the whole tenant");
        (await AuthorizingRoleAsync(Permissions.OrganizationManage, multiFactor: true, Assigned(Roles.HrGeneralist, AssignmentScope.Self), Assigned(Roles.TenantAdmin, AssignmentScope.Tenant)))
            .ShouldBe(Roles.TenantAdmin);
        (await AuthorizingRoleAsync(Permissions.OrganizationManage, multiFactor: true, Assigned(Roles.HrGeneralist, AssignmentScope.Department, department)))
            .ShouldBe(Roles.HrGeneralist, "the only role that holds it authorized whatever the request did");

        // Audit.View again: HR of a department and an auditor of an employer. Which one covered the request depends on what it touched: neither is named.
        (await AuthorizingRoleAsync(Permissions.AuditView, multiFactor: true, Assigned(Roles.HrGeneralist, AssignmentScope.Department, department), Assigned(Roles.Auditor, AssignmentScope.Employer, Guid.CreateVersion7())))
            .ShouldBeNull("naming either could be false, and the entry is append-only");
        (await AuthorizingRoleAsync(Permissions.RoleManage, multiFactor: true, Assigned(Roles.HrGeneralist, AssignmentScope.Tenant))).ShouldBeNull("no role of the session holds it");
        (await AuthorizingRoleAsync(Permissions.RoleManage, multiFactor: false, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).ShouldBeNull("SEC-024: not without a second factor");
        (await AuthorizingRoleAsync(new PermissionCode("Nothing.Here"), multiFactor: true, Assigned(Roles.TenantAdmin, AssignmentScope.Tenant))).ShouldBeNull();

        // The authorization of the endpoint keeps it on the request, where the actor of the audit log reads it.
        await using var provider = Services([Assigned(Roles.Employee, AssignmentScope.Self), Assigned(Roles.TenantAdmin, AssignmentScope.Tenant)]);
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = provider.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var request = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        (await authorization.AuthorizeAsync(User(multiFactor: true), request, Permissions.RoleManage.Value)).Succeeded.ShouldBeTrue();
        request.Features.Get<AuthorizingRole>().ShouldBe(new AuthorizingRole(Roles.TenantAdmin));
        (await authorization.AuthorizeAsync(User(multiFactor: true), request, Permissions.MeView.Value)).Succeeded.ShouldBeTrue();
        request.Features.Get<AuthorizingRole>()!.Role.ShouldBe(Roles.TenantAdmin, "the first permission of the request decides it");

        var refused = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        (await authorization.AuthorizeAsync(User(multiFactor: false), refused, Permissions.RoleManage.Value)).Succeeded.ShouldBeFalse();
        refused.Features.Get<AuthorizingRole>().ShouldBeNull("a refused permission names no role");
    }

    private static async Task<Role?> AuthorizingRoleAsync(PermissionCode permission, bool multiFactor, params AssignedRole[] assigned)
    {
        await using var provider = Services(assigned);
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<EffectivePermissions>().AuthorizingRoleAsync(User(multiFactor), permission, TestContext.Current.CancellationToken);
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

    private static async Task<EmployeeScope?> AmongAsync(PermissionCode permission, Role[] audience, bool multiFactor, params AssignedRole[] assigned)
    {
        await using var provider = Services(assigned);
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IScopeResolver>()
            .ResolveAmongAsync(User(multiFactor), permission, audience, TestContext.Current.CancellationToken);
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

    private static ServiceProvider Services(AssignedRole[] assigned, Action<IServiceCollection>? configure = null) =>
        Services(assigned, new Members(OwnRecord), configure);

    private static ServiceProvider Services(AssignedRole[] assigned, Members members, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJornadaPermissions();
        services.AddScoped<IAssignedRoles>(_ => new FixedRoles(assigned));
        services.AddScoped<IEmployeeScopeFilter>(_ => new Structure());
        services.AddSingleton<ITenantMembers>(members);
        services.AddSingleton<IManagerReachPolicy>(new ReachPolicy(ManagerReach.DirectReports));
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

    /// <summary>The members of the tenant: the person is an active member whose employee record is the one given (or none).</summary>
    private sealed class Members(EmployeeId? employee) : ITenantMembers
    {
        public int Questions { get; private set; }

        public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) =>
            ValueTask.FromResult(user == Person ? TenantMemberStatus.Active : TenantMemberStatus.None);

        public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken)
        {
            Questions++;
            return ValueTask.FromResult(user == Person ? employee : null);
        }

        public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult<TenantMember?>(null);

        public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<TenantMember>>([]);
    }

    /// <summary>The reach of a manager in the tenant, counting how often it is read.</summary>
    private sealed class ReachPolicy(ManagerReach reach) : IManagerReachPolicy
    {
        public int Questions { get; private set; }

        public ValueTask<ManagerReach> GetAsync(CancellationToken cancellationToken)
        {
            Questions++;
            return ValueTask.FromResult(reach);
        }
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

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>(Reached(scope));

        private static List<EmployeeId> Reached(EmployeeScope scope)
        {
            List<EmployeeId> reached = [];
            if (scope.IncludesOwnRecords && scope.Employee == OwnRecord)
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
