using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-051, the part of the connection (05 §4.3, 06 §4.3 point 4): one physical connection (a pool of size one) handed to scopes of different tenants. The
/// pool resets the session (<c>sp_reset_connection</c>) and the interceptor sets the tenant of each new scope on each opening; no tenant leaks to the next.
/// </summary>
public sealed class ConnectionPoolTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-051")]
    public async Task SEC_002_alternating_tenants_on_the_same_pooled_connection_never_leaks_the_previous_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, "Max Pool Size=1");
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1", "b2");

        foreach (var (tenant, notes) in new[] { (TestDatabase.TenantA, new[] { "a1" }), (TestDatabase.TenantB, ["b1", "b2"]), (TestDatabase.TenantA, ["a1"]) })
        {
            using var tenantScope = TenantScope.Begin(tenant);
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();

            // Without the "Tenant" filter: what remains is what row-level security lets through for the session that the interceptor set.
            var seen = await context.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).Select(record => record.Note).OrderBy(note => note)
                .ToListAsync(TestContext.Current.CancellationToken);

            seen.ShouldBe(notes, ignoreOrder: false, customMessage: $"scope of {tenant}");
        }
    }

    [Fact]
    [Trait("TST", "TST-051")]
    public async Task SEC_002_the_interceptor_sets_the_tenant_on_synchronous_openings_too_and_read_only()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1", "b2");

        using var tenantScope = TenantScope.Begin(TestDatabase.TenantB);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();

        // A synchronous query opens the connection through ConnectionOpened (not ConnectionOpenedAsync).
#pragma warning disable CA1849 // The synchronous path is the one under test.
        context.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).Count().ShouldBe(2, "row-level security with the tenant that the interceptor set");
        context.Database.OpenConnection();
#pragma warning restore CA1849
        try
        {
            // The value that the interceptor set cannot be changed later on the same session.
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant;";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@tenant";
            parameter.Value = TestDatabase.TenantA.Value;
            command.Parameters.Add(parameter);
            (await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken)))
                .Number.ShouldBe(15664, "the interceptor sets the tenant with @read_only = 1");
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    [Fact]
    [Trait("TST", "TST-051")]
    public async Task SEC_002_a_connection_reopened_from_the_pool_outside_any_scope_carries_no_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, "Max Pool Size=1");
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1");

        await using (var scope = database.Services.CreateAsyncScope())
        {
            using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
            var connection = scope.ServiceProvider.GetRequiredService<UnitOfWorkConnection>().Connection;
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await SessionContextReader.SetTenantAsync(connection, TestDatabase.TenantA, TestContext.Current.CancellationToken);
            (await SessionContextReader.ReadTenantAsync(connection, TestContext.Current.CancellationToken)).ShouldBe(TestDatabase.TenantA.Value, "control");
        }

        await using var nextScope = database.Services.CreateAsyncScope();
        var context = nextScope.ServiceProvider.GetRequiredService<SampleDbContext>();
        var reused = context.Database.GetDbConnection();
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);

        (await SessionContextReader.ReadTenantAsync(reused, TestContext.Current.CancellationToken)).ShouldBeNull("the pool reset the session of the previous scope");
        (await context.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
    }
}
