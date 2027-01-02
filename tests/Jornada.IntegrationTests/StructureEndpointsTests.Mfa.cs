extern alias Identity;

using System.Net;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The second factor by role (SEC-024, 05 §8.3; BLK-F1-009 part 9d-2): the identity host asks <c>[identity].AccountRequiresMfa</c> whether an account must
/// sign in with a second factor. Only a worker in each of its active memberships signs in with the password alone; a role over data of others, a team, a
/// membership without a worker or no membership at all ask for it. The host never reads <c>org</c> itself.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string MfaPassword = "Correcaminos-del-2026";
}

public sealed partial class StructureEndpointsMfaTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task SEC_024_only_a_worker_signs_in_without_a_second_factor_and_a_role_over_others_or_a_team_asks_for_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);

        // A database of the identity alone, without the schema of the organization: the procedure asks every account for the factor, as before.
        var early = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(early, TenantA, employeeId: Guid.CreateVersion7());
        (await RequiresMfaAsync(identity, early)).ShouldBeTrue();

        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, email: "bruno@example.com"), "Bruno", "Yáñez"));

        // Ana is only a worker: her membership names her worker and her role is Employee (Self). No factor, and the password alone opens her session:
        // the sign-in goes back to the authorization, which issues the code.
        var anaUser = await WorkerAccountAsync(identity, "ana@example.com", ana);
        (await RequiresMfaAsync(identity, anaUser)).ShouldBeFalse();
        using (var browser = identity.CreateBrowser())
        {
            var client = identity.Bff();
            var authorize = IdentityServer.AuthorizeUrl(client, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
            using var signIn = await IdentityServer.SubmitAsync(
                browser, SessionPaths.Login + "?ReturnUrl=" + Uri.EscapeDataString(authorize), new Dictionary<string, string> { ["Input.Email"] = "ana@example.com", ["Input.Password"] = MfaPassword });
            signIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            signIn.Headers.Location.ShouldNotBeNull().OriginalString.ShouldNotStartWith(SessionPaths.EnrollAuthenticator, Case.Sensitive);
            using var authorized = await browser.GetAsync(authorize, TestContext.Current.CancellationToken);
            authorized.Headers.Location.ShouldNotBeNull().GetLeftPart(UriPartial.Path).ShouldBe(IdentityServer.BffRedirectUri.ToString());
            authorized.Headers.Location.Query.ShouldContain("code=");
        }

        // No membership, or a membership without a worker (staff, platform, an account not activated yet): the factor.
        (await RequiresMfaAsync(identity, await identity.CreateUserAsync())).ShouldBeTrue();
        var staff = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(staff, TenantA);
        (await RequiresMfaAsync(identity, staff)).ShouldBeTrue();

        // Bruno is a worker who also holds a role over others: the factor while it counts. Revoked, it no longer does; one that ended two days ago neither.
        // One that ends today or starts tomorrow does, and so does one that ended yesterday by UTC: the day of slack of the procedure, because at 02:00 UTC
        // of a day it is still the day before in America/Mexico_City, where that role still counts.
        var brunoUser = await WorkerAccountAsync(identity, "bruno@example.com", bruno);
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();
        await ApiServer.GrantAsync(identity.Database, TenantA, brunoUser, Roles.HrGeneralist.Code);
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeTrue();
        await ExecuteAsync(identity.Database, $"UPDATE org.RoleAssignment SET RevokedAtUtc = SYSUTCDATETIME(), RevokedByUserId = UserId WHERE UserId = '{brunoUser}' AND Role = 'HrGeneralist';");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();
        await AssignmentAsync(identity.Database, brunoUser, Roles.Auditor.Code, "DATEADD(day, -10, CAST(SYSUTCDATETIME() AS date))", "DATEADD(day, -2, CAST(SYSUTCDATETIME() AS date))");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();
        await AssignmentAsync(identity.Database, brunoUser, Roles.Payroll.Code, "DATEADD(day, 1, CAST(SYSUTCDATETIME() AS date))", "NULL");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeTrue();
        await ExecuteAsync(identity.Database, $"UPDATE org.RoleAssignment SET RevokedAtUtc = SYSUTCDATETIME(), RevokedByUserId = UserId WHERE UserId = '{brunoUser}' AND Role = 'Payroll';");
        await AssignmentAsync(identity.Database, brunoUser, Roles.Auditor.Code, "DATEADD(day, -10, CAST(SYSUTCDATETIME() AS date))", "CAST(SYSUTCDATETIME() AS date)");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeTrue();
        await ExecuteAsync(identity.Database, $"UPDATE org.RoleAssignment SET RevokedAtUtc = SYSUTCDATETIME(), RevokedByUserId = UserId WHERE UserId = '{brunoUser}' AND Role = 'Auditor';");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();
        await AssignmentAsync(identity.Database, brunoUser, Roles.Auditor.Code, "DATEADD(day, -9, CAST(SYSUTCDATETIME() AS date))", "DATEADD(day, -1, CAST(SYSUTCDATETIME() AS date))");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeTrue();
        await ExecuteAsync(identity.Database, $"UPDATE org.RoleAssignment SET RevokedAtUtc = SYSUTCDATETIME(), RevokedByUserId = UserId WHERE UserId = '{brunoUser}' AND Role = 'Auditor';");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();

        // A worker who leads a team is a direct manager, a derived role over data of others (D38): Ana becomes the manager of Bruno and needs the factor.
        (await SendAsync(hr, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-03-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await RequiresMfaAsync(identity, anaUser)).ShouldBeTrue();
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();

        // An active membership in another tenant without a worker asks for it too; a suspended one does not count.
        var tenantB = TestDatabase.TenantB.Value;
        await identity.AddMembershipAsync(brunoUser, tenantB, MembershipStatus.Suspended);
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();
        await identity.SetMembershipStatusAsync(brunoUser, tenantB, MembershipStatus.Active);
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeTrue();

        // Bruno is a worker in both tenants: the procedure reads each one under its own tenant (RLS), so a role over others only in the second one asks
        // for the factor, for the whole account (SEC-024). A procedure that fixed the context once, or stopped after the first membership, would miss it.
        await ExecuteAsync(identity.Database, $"UPDATE [identity].TenantMembership SET EmployeeId = NEWID() WHERE UserId = '{brunoUser}' AND TenantId = '{tenantB}';");
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeFalse();
        await ApiServer.GrantAsync(identity.Database, tenantB, brunoUser, Roles.HrGeneralist.Code);
        (await RequiresMfaAsync(identity, brunoUser)).ShouldBeTrue();
    }

    [Fact]
    public async Task SEC_004_the_identity_host_learns_whether_an_account_needs_a_second_factor_through_its_procedure_and_never_reads_the_roles()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var staff = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(staff, TenantA);
        // Two workers, so the procedure goes through its loop and sets the tenant of the membership: one only a worker, one with a role over others.
        var worker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(worker, TenantA, employeeId: Guid.CreateVersion7());
        await ApiServer.GrantAsync(identity.Database, TenantA, worker, Roles.Employee.Code, "Self");
        var lead = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(lead, TenantA, employeeId: Guid.CreateVersion7());
        await ApiServer.GrantAsync(identity.Database, TenantA, lead, Roles.HrGeneralist.Code);

        await using var connection = new SqlConnection(identity.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        // Only EXECUTE: the procedure answers one bit, and leaves no tenant in the context of the session, whether it answers before its loop (a membership
        // without a worker) or after setting the tenant of each membership (06 §5: the context of RLS is set for the work and cleared).
        foreach (var (user, requiresMfa) in new[] { (staff, true), (worker, false), (lead, true) })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "EXEC [identity].AccountRequiresMfa @UserId = @user, @AtUtc = @at; SELECT CAST(SESSION_CONTEXT(N'TenantId') AS nvarchar(36));";
            command.Parameters.AddWithValue("@user", user);
            command.Parameters.AddWithValue("@at", TimeProvider.System.GetUtcNow().UtcDateTime);
            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            (await reader.ReadAsync(TestContext.Current.CancellationToken)).ShouldBeTrue();
            reader.FieldCount.ShouldBe(1);
            reader.GetName(0).ShouldBe("RequiresMfa");
            reader.GetBoolean(0).ShouldBe(requiresMfa);
            (await reader.NextResultAsync(TestContext.Current.CancellationToken)).ShouldBeTrue();
            (await reader.ReadAsync(TestContext.Current.CancellationToken)).ShouldBeTrue();
            (await reader.IsDBNullAsync(0, TestContext.Current.CancellationToken)).ShouldBeTrue("the procedure clears the tenant it set");
        }

        // Never the tables of the roles or of the chain of command, nor the catalogue of roles, even with a tenant in the context.
        foreach (var table in new[] { "org.RoleAssignment", "org.ManagerClosure", "plat.Role" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant; SELECT COUNT(*) FROM {table};";
            command.Parameters.AddWithValue("@tenant", TenantA);
            var denied = await Should.ThrowAsync<SqlException>(() => command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
            denied.Number.ShouldBe(229, table);
            await using var clear = connection.CreateCommand();
            clear.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = NULL;";
            await clear.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        // The API and the worker do not execute it: they load the roles with their own tenant.
        await using var app = new SqlConnection(api.ConnectionString);
        await app.OpenAsync(TestContext.Current.CancellationToken);
        await using var refused = app.CreateCommand();
        refused.CommandText = "EXEC [identity].AccountRequiresMfa @UserId = @user, @AtUtc = @at;";
        refused.Parameters.AddWithValue("@user", staff);
        refused.Parameters.AddWithValue("@at", TimeProvider.System.GetUtcNow().UtcDateTime);
        (await Should.ThrowAsync<SqlException>(() => refused.ExecuteScalarAsync(TestContext.Current.CancellationToken))).Number.ShouldBe(229);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>An account of a worker: its password, an active membership linked to its worker, and the role Employee over itself.</summary>
    private protected static async Task<Guid> WorkerAccountAsync(IdentityServer identity, string email, string employeeId)
    {
        var user = await identity.CreateUserAsync(email: email, password: MfaPassword, confirmed: true);
        await identity.AddMembershipAsync(user, TenantA, employeeId: Guid.Parse(employeeId));
        await ApiServer.GrantAsync(identity.Database, TenantA, user, Roles.Employee.Code, "Self");
        return user;
    }

    /// <summary>Whether the policy of the identity host asks the account for a second factor now.</summary>
    private protected static async Task<bool> RequiresMfaAsync(IdentityServer identity, Guid userId)
    {
        await using var scope = identity.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var user = await users.FindByIdAsync(userId.ToString()) ?? throw new InvalidOperationException("Unknown test account.");
        return await scope.ServiceProvider.GetRequiredService<IMfaPolicy>().IsRequiredAsync(user, TestContext.Current.CancellationToken);
    }

    /// <summary>A role over the whole tenant for the account, between two dates given as SQL expressions (the end may be <c>NULL</c>).</summary>
    private protected static Task AssignmentAsync(TestDatabase database, Guid userId, string role, string validFrom, string validTo) => ExecuteAsync(database, $"""
        INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
        VALUES (NEWID(), '{TenantA}', '{userId}', '{role}', 'Tenant', NULL, {validFrom}, {validTo}, '{userId}', SYSUTCDATETIME());
        """);
}
