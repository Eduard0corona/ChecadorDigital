using Jornada.Application.Authorization;
using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The catalogue of roles in <c>plat</c> (06 ENT-Role) and the roles with scope of <c>org.RoleAssignment</c> (06 ENT-RoleAssignment, 05 §4.6), read per
/// request with a cache of 60 seconds (05 §8.5). Real SQL Server 2022 with the migrator: row-level security and the permissions of the classes apply.
/// </summary>
public sealed class RoleAssignmentTests(SqlServerFixture sql)
{
    private static readonly Guid Employer = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    [Fact]
    public async Task The_catalogue_of_roles_in_plat_is_the_matrix_and_every_migration_restores_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        await ShouldMatchTheCodeAsync(connection);

        // Changes made by hand in SQL (a lost cell, another scope, an extra cell, a role that does not exist, a flag): the next migration undoes them.
        await RlsCoverageTests.ExecuteAsync(connection, """
            DELETE FROM plat.RolePermission WHERE Permission = 'Role.Manage';
            UPDATE plat.RolePermission SET DefaultScope = 'Tenant' WHERE RoleCode = 'Auditor' AND Permission = 'Punch.View';
            INSERT INTO plat.RolePermission (RoleCode, Permission, DefaultScope) VALUES ('Employee', 'Punch.View', 'Tenant');
            INSERT INTO plat.Role (Code, Name, RequiresMfa, IsDerived, AggregatesOnly) VALUES ('Superuser', N'Nadie', 0, 0, 0);
            INSERT INTO plat.RolePermission (RoleCode, Permission, DefaultScope) VALUES ('Superuser', 'Role.Manage', 'Tenant');
            UPDATE plat.Role SET RequiresMfa = 0 WHERE Code = 'TenantAdmin';
            """);
        await new DatabaseMigrator([new PlatformSchemaMigration(), new OrganizationSchemaMigration()], TestDatabase.Classification)
            .MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);

        await ShouldMatchTheCodeAsync(connection);
    }

    [Fact]
    public async Task The_constraints_of_role_assignment_refuse_what_06_and_the_catalogue_forbid()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var user = Guid.CreateVersion7();

        (await InsertAsync(connection, user, "Employee", "Self", null, "2026-01-01", null)).ShouldBe(1, "control: a worker");
        (await InsertAsync(connection, user, "Auditor", "Employer", Employer, "2026-01-01", "2026-12-31")).ShouldBe(1, "control: an auditor with an end");
        (await InsertAsync(connection, user, "ExecutiveViewer", "Department", Guid.CreateVersion7(), "2026-01-01", null)).ShouldBe(1, "control: D40");

        foreach (var (role, scope, scopeId, from, to, why) in new (string, string, Guid?, string, string?, string)[]
        {
            ("Manager", "Team", Guid.CreateVersion7(), "2026-01-01", null, "a derived role is never assigned (06)"),
            ("Delegate", "Team", Guid.CreateVersion7(), "2026-01-01", null, "a derived role is never assigned (06)"),
            ("PlatformAdmin", "Tenant", null, "2026-01-01", null, "a tenant never grants a role of the platform"),
            ("PlatformSupport", "Tenant", null, "2026-01-01", null, "a tenant never grants a role of the platform"),
            ("KioskDevice", "WorkSite", Guid.CreateVersion7(), "2026-01-01", null, "a kiosk is a device, not a person"),
            ("employee", "Self", null, "2026-01-01", null, "the codes are exact (binary collation)"),
            ("Superuser", "Tenant", null, "2026-01-01", null, "a role outside the catalogue"),
            ("Employee", "Company", Guid.CreateVersion7(), "2026-01-01", null, "a scope outside 06"),
            ("Employee", "self", null, "2026-01-01", null, "the scopes are exact (binary collation)"),
            ("TenantAdmin", "Tenant", Guid.CreateVersion7(), "2026-01-01", null, "the whole tenant has no scope id"),
            ("HrGeneralist", "Employer", null, "2026-01-01", null, "an employer scope names its employer"),
            ("Employee", "Self", null, "2026-02-01", "2026-01-31", "it ends before it starts"),
            ("Auditor", "Employer", Employer, "2026-01-01", null, "the auditor always has an end (06, 05 §8.5)"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => InsertAsync(connection, user, role, scope, scopeId, from, to))).Number.ShouldBe(547, why);
        }
    }

    [Fact]
    public async Task The_roles_of_a_person_are_those_of_the_tenant_of_the_scope_valid_today_in_the_zone_of_mexico_city()
    {
        // 12:00 in Mexico City (UTC-6) on 15-jun-2026.
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero));
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var user = Guid.CreateVersion7();
        await using (var a = await database.OpenAsync(TestDatabase.TenantA))
        {
            await InsertAsync(a, user, "Employee", "Self", null, "2026-01-01", null);
            await InsertAsync(a, user, "HrGeneralist", "Employer", Employer, "2026-06-16", null);
            await InsertAsync(a, user, "Payroll", "Employer", Employer, "2026-01-01", "2026-06-14");
            await InsertAsync(a, user, "TenantAdmin", "Tenant", null, "2026-06-15", "2026-06-15");
            await InsertAsync(a, user, "Auditor", "Employer", Employer, "2026-06-01", "2026-06-30");
            await InsertAsync(a, Guid.CreateVersion7(), "TenantAdmin", "Tenant", null, "2026-01-01", null);
        }

        await using (var b = await database.OpenAsync(TestDatabase.TenantB))
        {
            await InsertAsync(b, user, "Payroll", "Employer", Employer, "2026-01-01", null);
        }

        await using var services = Services(database, clock);
        (await RolesAsync(services, TestDatabase.TenantA, user)).ShouldBe(
            ["Employee Self", "TenantAdmin Tenant", $"Auditor Employer {Employer}"],
            ignoreOrder: true,
            "not before it starts nor after it ends, and never another person's");
        (await RolesAsync(services, TestDatabase.TenantB, user)).ShouldBe([$"Payroll Employer {Employer}"], "each tenant its own (row-level security)");

        // 23:59:30 of the 15th in Mexico City is already the 16th in UTC: the day of the role is the day of Mexico City. The rows are read again here (more
        // than 60 seconds since the first read) and stay cached for the next call.
        clock.SetUtcNow(new DateTimeOffset(2026, 6, 16, 5, 59, 30, TimeSpan.Zero));
        (await RolesAsync(services, TestDatabase.TenantA, user)).ShouldContain("TenantAdmin Tenant");

        // Midnight in Mexico City, 30 seconds later: the rows come from the cache, and the day is checked on every call.
        clock.SetUtcNow(new DateTimeOffset(2026, 6, 16, 6, 0, 0, TimeSpan.Zero));
        (await RolesAsync(services, TestDatabase.TenantA, user)).ShouldBe(
            ["Employee Self", $"HrGeneralist Employer {Employer}", $"Auditor Employer {Employer}"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task A_change_of_the_roles_is_effective_within_60_seconds()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero));
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var user = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await InsertAsync(connection, user, "Employee", "Self", null, "2026-01-01", null);
        await using var services = Services(database, clock);
        (await RolesAsync(services, TestDatabase.TenantA, user)).ShouldBe(["Employee Self"]);

        await InsertAsync(connection, user, "HrGeneralist", "Employer", Employer, "2026-01-01", null);
        (await RolesAsync(services, TestDatabase.TenantA, user)).ShouldBe(["Employee Self"], "05 §8.5: cached for 60 seconds");
        (await RolesAsync(services, TestDatabase.TenantB, user)).ShouldBeEmpty("the key of the cache carries the tenant");

        clock.Advance(TimeSpan.FromSeconds(59));
        (await RolesAsync(services, TestDatabase.TenantA, user)).ShouldBe(["Employee Self"], "still within the minute");
        clock.Advance(TimeSpan.FromSeconds(2));
        (await RolesAsync(services, TestDatabase.TenantA, user)).ShouldBe(["Employee Self", $"HrGeneralist Employer {Employer}"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_caller_that_joins_the_load_of_another_gets_the_roles_even_when_the_first_is_cancelled_and_its_scope_ends()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var user = Guid.CreateVersion7();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await InsertAsync(connection, user, "Employee", "Self", null, "2026-01-01", null);
        }

        await using var services = Services(database, new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero)));

        // A schema lock held by another connection blocks the load (also under read committed snapshot) until it is released.
        await using var blocker = await database.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using (var command = blocker.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "ALTER TABLE org.RoleAssignment ADD BlockerProbe int NULL;";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        using var cancelFirst = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var firstScope = services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IAssignedRoles>().GetAsync(UserId.From(user), cancelFirst.Token).AsTask();
        await using var secondScope = services.CreateAsyncScope();
        var second = secondScope.ServiceProvider.GetRequiredService<IAssignedRoles>().GetAsync(UserId.From(user), TestContext.Current.CancellationToken).AsTask();

        // The first caller leaves and its scope (its context, its connection) ends while the load is still waiting.
        await cancelFirst.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => first);
        await firstScope.DisposeAsync();
        await transaction.RollbackAsync(TestContext.Current.CancellationToken);

        (await second).Select(static role => $"{role.Role.Code} {role.Scope}").ShouldBe(["Employee Self"], "the load does not belong to the first request");
    }

    [Fact]
    public async Task Outside_a_tenant_the_roles_of_a_person_are_never_read()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var services = Services(database, new FakeTimeProvider());
        await using var scope = services.CreateAsyncScope();

        await Should.ThrowAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IAssignedRoles>().GetAsync(UserId.From(Guid.CreateVersion7()), TestContext.Current.CancellationToken).AsTask());
    }

    private static ServiceProvider Services(TestDatabase database, TimeProvider clock) => TestDatabase.BuildServices(database.ConnectionString, services =>
    {
        services.AddSingleton(clock);
        services.AddJornadaTime();
        services.AddLogging();
        services.AddMetrics();

        // The values of the policies compare an improvement of a legal parameter with the catalogue of Platform (RN-221): Organization consumes its contract.
        services.AddPlatformModule();
        services.AddOrganizationModule();

        // The handlers of the workers of the module encrypt CURP, RFC and NSS: the encryption of the host, with the local keys of Development.
        services.AddComplianceModule();
        services.AddAuditLogOfTheHost();
        services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });

        // The local cache of HybridCache (a MemoryCache) reads its own clock: it follows the fake one here, so the 60 seconds pass without waiting.
        services.Configure<MemoryCacheOptions>(options => options.Clock = new CacheClock(clock));
    });

    /// <summary>The clock of the memory cache over the clock of the test.</summary>
    private sealed class CacheClock(TimeProvider clock) : ISystemClock
    {
        public DateTimeOffset UtcNow => clock.GetUtcNow();
    }

    private static async Task<List<string>> RolesAsync(ServiceProvider services, TenantId tenant, Guid user)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = services.CreateAsyncScope();
        var roles = await scope.ServiceProvider.GetRequiredService<IAssignedRoles>().GetAsync(UserId.From(user), TestContext.Current.CancellationToken);
        return [.. roles.Select(static role => $"{role.Role.Code} {role.Scope}{(role.ScopeId is { } id ? " " + id : string.Empty)}")];
    }

    private static async Task<int> InsertAsync(SqlConnection connection, Guid user, string role, string scope, Guid? scopeId, string from, string? to)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
            VALUES (NEWID(), CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier), @user, @role, @scope, @scopeId, @from, @to, @user, SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@role", role);
        command.Parameters.AddWithValue("@scope", scope);
        command.Parameters.AddWithValue("@scopeId", (object?)scopeId ?? DBNull.Value);
        command.Parameters.AddWithValue("@from", DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@to", to is null ? DBNull.Value : DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture));
        return await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task ShouldMatchTheCodeAsync(SqlConnection connection)
    {
        (await ReadAsync(connection, "SELECT CONCAT(Code, '|', Name, '|', RequiresMfa, '|', IsDerived, '|', AggregatesOnly) FROM plat.Role")).ShouldBe(
            Roles.All.Select(static role => $"{role.Code}|{role.Name}|{(role.RequiresMfa ? 1 : 0)}|{(role.IsDerived ? 1 : 0)}|{(role.AggregatesOnly ? 1 : 0)}"),
            ignoreOrder: true);
        (await ReadAsync(connection, "SELECT CONCAT(RoleCode, '|', Permission, '|', DefaultScope) FROM plat.RolePermission")).ShouldBe(
            PermissionMatrix.Definitions.SelectMany(static definition => definition.Grants.Select(grant => $"{grant.Role.Code}|{definition.Permission}|{grant.Scope}")),
            ignoreOrder: true);
    }

    private static async Task<List<string>> ReadAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}
