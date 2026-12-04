using System.Linq.Expressions;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.Application.Authorization;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// Authorization by permission end to end (05 §8.5): real tokens of Jornada.Identity, the roles of <c>org.RoleAssignment</c> and the endpoints of the probe
/// of <see cref="ApiServer"/>, mapped the way the host maps its own. Denied by default, a role that needs a second factor counts only after it (SEC-024),
/// and the roles of another tenant never count (TST-053).
/// </summary>
public sealed class PermissionAuthorizationTests(SqlServerFixture sql)
{
    private static readonly Guid TenantA = TestDatabase.TenantA.Value;
    private static readonly Guid TenantB = TestDatabase.TenantB.Value;

    [Fact]
    public async Task SEC_028_an_endpoint_answers_only_to_the_roles_that_the_matrix_gives_its_permission()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var nobody = await MemberAsync(identity, api);
        var worker = await MemberAsync(identity, api, ("Employee", "Self"));
        var hr = await MemberAsync(identity, api, ("HrGeneralist", "Employer"));
        var admin = await MemberAsync(identity, api, ("TenantAdmin", "Tenant"));

        using var anonymous = api.CreateClient();
        (await StatusAsync(anonymous, "/punch-view")).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(anonymous, "/undeclared")).ShouldBe(HttpStatusCode.Unauthorized, "denied by default");

        using var nobodyClient = api.CreateClient(await TokenAsync(identity, nobody));
        (await StatusAsync(nobodyClient, "/punch-view")).ShouldBe(HttpStatusCode.Forbidden, "a member without a role holds no permission");
        (await StatusAsync(nobodyClient, "/me-view")).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(nobodyClient, "/undeclared")).ShouldBe(HttpStatusCode.Forbidden, "an endpoint that declares nothing is denied even to a session");

        using var workerClient = api.CreateClient(await TokenAsync(identity, worker));
        (await StatusAsync(workerClient, "/punch-view")).ShouldBe(HttpStatusCode.Forbidden, "07 §2.3: a worker never reads the punches of others");
        (await StatusAsync(workerClient, "/me-view")).ShouldBe(HttpStatusCode.OK);

        using var hrClient = api.CreateClient(await TokenAsync(identity, hr));
        (await StatusAsync(hrClient, "/punch-view")).ShouldBe(HttpStatusCode.OK);
        (await StatusAsync(hrClient, "/roles")).ShouldBe(HttpStatusCode.Forbidden, "07 §2.3: roles are of the tenant administrator only, whatever other policy holds");

        using var adminClient = api.CreateClient(await TokenAsync(identity, admin));
        (await StatusAsync(adminClient, "/roles")).ShouldBe(HttpStatusCode.OK);
        (await StatusAsync(adminClient, "/undeclared")).ShouldBe(HttpStatusCode.Forbidden, "not even the administrator passes an undeclared endpoint");
    }

    [Fact]
    public async Task SEC_024_a_role_that_needs_a_second_factor_counts_only_after_it_and_the_session_says_which_count()
    {
        // The identity host lets this account in without a second factor (a worker who signs in with a code): its role of HR must not count then.
        await using var identity = await IdentityServer.StartAsync(sql, IdentityServer.WithoutRequiredMfa);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await MemberAsync(identity, api, ("Employee", "Self"), ("HrGeneralist", "Employer"));

        using var code = api.CreateClient(await TokenAsync(identity, user, methods: "email"));
        (await StatusAsync(code, "/punch-view")).ShouldBe(HttpStatusCode.Forbidden, "HR needs a second factor (06 ENT-Role RequiresMfa)");
        (await StatusAsync(code, "/me-view")).ShouldBe(HttpStatusCode.OK, "the worker needs none");
        var withoutFactor = await SessionAsync(code);
        withoutFactor.Roles.ShouldBe(["Employee"]);
        withoutFactor.Permissions.ShouldContain("Me.View");
        withoutFactor.Permissions.ShouldContain("Report.View", "the reports of the worker themselves");
        withoutFactor.Permissions.ShouldNotContain("Punch.View");
        withoutFactor.PermissionsOverOthers.ShouldBeEmpty("09 §3.5: nothing over others, so no section of the web of HR");

        using var factor = api.CreateClient(await TokenAsync(identity, user, methods: "pwd,otp,mfa"));
        (await StatusAsync(factor, "/punch-view")).ShouldBe(HttpStatusCode.OK);
        var withFactor = await SessionAsync(factor);
        withFactor.Roles.ShouldBe(["Employee", "HrGeneralist"], ignoreOrder: true);
        withFactor.Permissions.ShouldContain("Punch.View");
        withFactor.Permissions.ShouldContain("Me.View");
        withFactor.PermissionsOverOthers.ShouldContain("Punch.View");
        withFactor.PermissionsOverOthers.ShouldContain("Report.View");
        withFactor.PermissionsOverOthers.ShouldNotContain("Me.View");
    }

    [Fact]
    public async Task TST_053_a_role_in_another_tenant_never_counts_in_this_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await identity.AddMembershipAsync(user, TenantB);
        await ApiServer.GrantAsync(identity.Database, TenantB, user, "HrGeneralist", "Employer", Guid.CreateVersion7());

        using var inA = api.CreateClient(await TokenAsync(identity, user, TenantA));
        (await StatusAsync(inA, "/punch-view")).ShouldBe(HttpStatusCode.Forbidden);
        (await SessionAsync(inA)).Roles.ShouldBeEmpty();

        using var inB = api.CreateClient(await TokenAsync(identity, user, TenantB));
        (await StatusAsync(inB, "/punch-view")).ShouldBe(HttpStatusCode.OK);
        (await SessionAsync(inB)).Roles.ShouldBe(["HrGeneralist"]);
    }

    [Fact]
    public async Task SEC_028_one_employee_is_reached_only_inside_the_scope_of_the_assignment_and_otherwise_does_not_exist()
    {
        var inX = Guid.CreateVersion7();
        var inY = Guid.CreateVersion7();
        var employerX = Guid.CreateVersion7();
        await using var identity = await IdentityServer.StartAsync(sql);

        // The structure of the organization as a double (the real one is in StructureEndpointsTests.Scope): inX works for employer X, inY elsewhere.
        await using var api = await ApiServer.StartAsync(identity, services => services.AddScoped<IEmployeeScopeFilter>(_ => new OneEmployer(employerX, inX)));
        var hr = await MemberAsync(identity, api, employerX, ("HrGeneralist", "Employer"));
        var admin = await MemberAsync(identity, api, employerX, ("TenantAdmin", "Tenant"));
        var worker = await MemberAsync(identity, api, employerX, ("Employee", "Self"));

        using var hrClient = api.CreateClient(await TokenAsync(identity, hr));
        (await StatusAsync(hrClient, "/employees/" + inX)).ShouldBe(HttpStatusCode.OK);
        (await StatusAsync(hrClient, "/employees/" + inY)).ShouldBe(HttpStatusCode.NotFound, "outside its employer: as if the employee did not exist (07 §2.3)");
        using var adminClient = api.CreateClient(await TokenAsync(identity, admin));
        (await StatusAsync(adminClient, "/employees/" + inX)).ShouldBe(HttpStatusCode.OK);
        (await StatusAsync(adminClient, "/employees/" + inY)).ShouldBe(HttpStatusCode.OK, "the whole tenant");
        using var workerClient = api.CreateClient(await TokenAsync(identity, worker));
        (await StatusAsync(workerClient, "/employees/" + inX)).ShouldBe(HttpStatusCode.NotFound, "the worker reaches only their own records");

        // The real structure: inX is no worker of the tenant, so only the whole tenant reaches it (as any id of a probe).
        await using var real = await ApiServer.StartAsync(identity);
        using var hrToday = real.CreateClient(await TokenAsync(identity, hr));
        (await StatusAsync(hrToday, "/employees/" + inX)).ShouldBe(HttpStatusCode.NotFound, "no worker of the employer of HR");
        using var adminToday = real.CreateClient(await TokenAsync(identity, admin));
        (await StatusAsync(adminToday, "/employees/" + inX)).ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<Guid> MemberAsync(IdentityServer identity, ApiServer api, Guid unit, params (string Role, string Scope)[] roles)
    {
        _ = api;
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        foreach (var (role, scope) in roles)
        {
            await ApiServer.GrantAsync(identity.Database, TenantA, user, role, scope, scope is "Tenant" or "Self" ? null : unit);
        }

        return user;
    }

    /// <summary>A double of the structure of the organization: the only employee of a unit is <paramref name="employee"/>, of employer <paramref name="employer"/>.</summary>
    private sealed class OneEmployer(Guid employer, Guid employee) : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope)
        {
            var reached = Reaches(scope) ? EmployeeId.From(employee) : (EmployeeId?)null;
            return candidate => candidate == reached;
        }

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId candidate, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Reaches(scope) && candidate.Value == employee);

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>(Reaches(scope) ? [EmployeeId.From(employee)] : []);

        private bool Reaches(EmployeeScope scope) => scope.Units.Any(unit => unit.Type == AssignmentScope.Employer && unit.Id == employer);
    }

    private static async Task<Guid> MemberAsync(IdentityServer identity, ApiServer api, params (string Role, string Scope)[] roles)
    {
        _ = api;
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        foreach (var (role, scope) in roles)
        {
            await ApiServer.GrantAsync(identity.Database, TenantA, user, role, scope, scope is "Tenant" or "Self" ? null : Guid.CreateVersion7());
        }

        return user;
    }

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user, Guid? tenant = null, string methods = "pwd,otp,mfa")
    {
        using var browser = identity.CreateBrowser();
        var extra = tenant is { } hint ? new Dictionary<string, string?> { ["tenant_hint"] = hint.ToString() } : null;
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, extra, methods);
        return tokens.AccessToken!;
    }

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user, string methods) => await TokenAsync(identity, user, tenant: null, methods);

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string probe)
    {
        using var response = await client.GetAsync(ApiServer.PermissionProbePath + probe, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static async Task<(List<string> Roles, List<string> Permissions, List<string> PermissionsOverOthers)> SessionAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var session = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
        static List<string> Strings(JsonNode? node) => [.. node!.AsArray().Select(static item => (string)item!)];
        return (Strings(session["roles"]), Strings(session["permissions"]), Strings(session["permissionsOverOthers"]));
    }
}
