using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The second line of defense (05 §4.3, §4.5): the "Tenant" query filter of EF Core on every tenant-owned entity, and the stamping interceptor that writes the
/// tenant of the scope and refuses another one. Each case also shows that row-level security alone would have stopped the same thing.
/// </summary>
public sealed class TenantDbContextTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-049")]
    public async Task The_tenant_filter_and_row_level_security_each_restrict_a_query_to_the_tenant_of_the_scope()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1", "a2");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1");

        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();

        (await context.Records.Select(r => r.Note).OrderBy(n => n).ToListAsync(TestContext.Current.CancellationToken)).ShouldBe(["a1", "a2"]);
        (await context.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(TestContext.Current.CancellationToken))
            .ShouldBe(2, "without the EF filter, row-level security still returns only the rows of A");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task On_a_database_without_row_level_security_the_tenant_filter_alone_restricts_a_query_to_the_tenant_of_the_scope()
    {
        // The EF layer on its own: no security policy in this database, so what restricts the query is the "Tenant" filter, and only it.
        await using var database = await TestDatabase.CreateAsync(sql, withRowLevelSecurity: false);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1", "a2");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1");

        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();

        (await context.Records.Select(r => r.Note).OrderBy(n => n).ToListAsync(TestContext.Current.CancellationToken)).ShouldBe(["a1", "a2"]);
        (await context.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(TestContext.Current.CancellationToken))
            .ShouldBe(3, "control: without the filter and without row-level security every row is visible");
        context.Model.FindEntityType(typeof(SampleRecord))!.GetDeclaredQueryFilters().Select(f => f.Key).ShouldBe([TenantDbContext.TenantFilterName]);
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task Outside_a_tenant_scope_a_query_returns_nothing()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1");

        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();

        (await context.Records.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        (await context.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(TestContext.Current.CancellationToken))
            .ShouldBe(0, "no SESSION_CONTEXT: row-level security fails closed");
    }

    [Fact]
    public async Task Saving_stamps_the_tenant_of_the_scope_on_a_new_entity()
    {
        await using var database = await TestDatabase.CreateAsync(sql);

        await database.AddRecordsAsync(TestDatabase.TenantB, "b1");

        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        (await TenantIsolationTests.TenantsInAsync(connection, "sample.SampleRecord")).ShouldBe([TestDatabase.TenantB.Value]);
    }

    [Fact]
    public async Task Saving_without_a_tenant_scope_or_for_another_tenant_throws_before_any_sql_runs()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1");

        await using (var scope = database.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
            context.Records.Add(new SampleRecord { Note = "orphan" });
            (await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken)))
                .Message.ShouldContain("needs a tenant scope");
        }

        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using (var scope = database.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
            var foreign = new SampleRecord { Note = "foreign" };
            context.Records.Add(foreign);
            context.Entry(foreign).Property(nameof(ITenantOwned.TenantId)).CurrentValue = TestDatabase.TenantB;
            (await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken)))
                .Message.ShouldContain("another tenant");
        }

        await using (var scope = database.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
            var own = await context.Records.SingleAsync(TestContext.Current.CancellationToken);
            context.Entry(own).Property(nameof(ITenantOwned.TenantId)).CurrentValue = TestDatabase.TenantB;
            (await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken)))
                .Message.ShouldContain("another tenant", customMessage: "a row is never moved into another tenant");
        }
    }

    [Fact]
    public void An_entity_with_a_tenant_id_that_is_not_tenant_owned_fails_the_model()
    {
        var options = new DbContextOptionsBuilder<UnownedDbContext>().UseSqlServer("Server=unused;Database=unused").Options;
        using var context = new UnownedDbContext(options, new FixedTenant());

        Should.Throw<InvalidOperationException>(() => context.Model).Message.ShouldContain("does not implement ITenantOwned");
    }

    private sealed class FixedTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }

    private sealed class Unowned
    {
        public Guid Id { get; set; }

        public TenantId TenantId { get; set; }
    }

    private sealed class UnownedDbContext(DbContextOptions<UnownedDbContext> options, ITenantContext tenantContext) : TenantDbContext(options, tenantContext, null)
    {
        protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.Entity<Unowned>().ToTable("Unowned", "sample");
    }
}
