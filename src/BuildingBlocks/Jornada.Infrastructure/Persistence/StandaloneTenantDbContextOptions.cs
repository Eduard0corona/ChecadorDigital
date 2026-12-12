using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// The options of a module context that works on a connection of its own, outside the unit of work of the scope (05 §3.5): each context created with them
/// opens its own connection, sets the tenant of the current scope in its session (the same <see cref="TenantSessionContextInterceptor"/>), stamps the tenant of
/// what it adds and commits each <c>SaveChanges</c> on its own. For writes that must survive the rollback of the command in progress, such as a data key that a
/// value encrypted in that command already uses (<c>compl.TenantDataKey</c>, ADR-004); everything else uses the shared connection of
/// <see cref="Microsoft.Extensions.DependencyInjection.PersistenceServiceCollectionExtensions.AddTenantDbContext{TContext}"/>.
/// </summary>
/// <typeparam name="TContext">The module context.</typeparam>
public sealed class StandaloneTenantDbContextOptions<TContext>
    where TContext : TenantDbContext
{
    private readonly Lazy<DbContextOptions<TContext>> _options;

    internal StandaloneTenantDbContextOptions(
        SqlConnectionStringSource connectionString,
        string schema,
        TenantSessionContextInterceptor session,
        TenantStampingInterceptor stamping) =>
        _options = new Lazy<DbContextOptions<TContext>>(() => new DbContextOptionsBuilder<TContext>()
            .UseSqlServer(connectionString.Get(), sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, schema))
            .AddInterceptors(session, stamping)
            .Options);

    /// <summary>The options, built on first use (the connection string is read then, as in the rest of the persistence).</summary>
    public DbContextOptions<TContext> Options => _options.Value;
}
