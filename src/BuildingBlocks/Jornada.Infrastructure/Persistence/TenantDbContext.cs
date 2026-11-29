using System.Reflection;
using Jornada.Application;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// Base of every module <c>DbContext</c> (05 §4.3, ADR-002). The second line of defense after row-level security: every entity that implements
/// <see cref="ITenantOwned"/> gets the query filter named <see cref="TenantFilterName"/> (EF Core 10 named filters), which compares its <c>TenantId</c> with
/// the tenant of the context on every query; without a tenant the filter is false, so the query returns nothing even before the database does the same.
/// The filter is applied after the module's model, in a sealed <see cref="OnModelCreating"/>: a module configures its model in <see cref="ConfigureModel"/>
/// and cannot forget it. An entity with a <c>TenantId</c> property that does not implement <see cref="ITenantOwned"/> fails the model (no filter, no
/// stamping: a hole the database would still close, but not this layer).
/// </summary>
/// <remarks>
/// Strongly typed ids (<see cref="TenantId"/>, <see cref="EmployeeId"/>, <see cref="UserId"/>) are stored as <c>uniqueidentifier</c>; a module adds its own
/// with <see cref="StronglyTypedIdConverter{TId}"/> in <see cref="ConfigureConventions"/>. When a <see cref="UnitOfWorkConnection"/> is given (the hosts
/// register one per scope), the context shares its connection and joins the transaction of the current command (05 §3.5).
/// </remarks>
public abstract class TenantDbContext : DbContext
{
    /// <summary>The name of the query filter that restricts every tenant-owned entity to the tenant of the context.</summary>
    public const string TenantFilterName = "Tenant";

    /// <summary>The table of EF Core migrations that every module keeps in its own schema (06 §9.1); it belongs to the migrator, not to the application.</summary>
    public const string MigrationsHistoryTableName = "__EFMigrationsHistory";

    private static readonly MethodInfo ApplyTenantFilterMethod =
        typeof(TenantDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private readonly ITenantContext _tenantContext;

    /// <summary>Creates the context.</summary>
    /// <param name="options">The options (with the shared connection of the unit of work, in the hosts).</param>
    /// <param name="tenantContext">The tenant of the current scope.</param>
    /// <param name="unitOfWork">The connection and transaction of the current scope, or <c>null</c> for a context used on its own (the migrator, design time).</param>
    protected TenantDbContext(DbContextOptions options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        _tenantContext = tenantContext;
        unitOfWork?.Enlist(this);
    }

    // Read by the "Tenant" filter on every query: EF turns the members of the context instance that a filter uses into parameters of the query.
    private bool HasTenant => _tenantContext.TenantId.HasValue;

    private TenantId FilterTenant => _tenantContext.TenantId ?? default;

    /// <summary>
    /// Sealed: a module context is configured by <c>AddTenantDbContext</c> (provider, shared connection, interceptors, history table), never here. A context
    /// created inside a command joins its transaction from the base constructor (<see cref="UnitOfWorkConnection.Enlist"/>), which initializes the context and
    /// runs <c>OnConfiguring</c> before the body of the derived constructor: an override reading fields of the module would see them unassigned.
    /// </summary>
    /// <param name="optionsBuilder">The options builder.</param>
    protected sealed override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => base.OnConfiguring(optionsBuilder);

    /// <summary>Configures the model of the module. The tenant filters are added after it.</summary>
    /// <param name="modelBuilder">The model builder.</param>
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<TenantId>().HaveConversion<StronglyTypedIdConverter<TenantId>>();
        configurationBuilder.Properties<EmployeeId>().HaveConversion<StronglyTypedIdConverter<EmployeeId>>();
        configurationBuilder.Properties<UserId>().HaveConversion<StronglyTypedIdConverter<UserId>>();

        // 06 §1: an instant is datetime2(3) UTC, in every module.
        configurationBuilder.Properties<DateTime>().HavePrecision(3);
        configurationBuilder.Properties<DateTime?>().HavePrecision(3);
    }

    /// <inheritdoc />
    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ConfigureModel(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(static e => !e.IsOwned()).ToList())
        {
            var tenantOwned = typeof(ITenantOwned).IsAssignableFrom(entityType.ClrType);
            if (!tenantOwned)
            {
                if (entityType.FindProperty(nameof(ITenantOwned.TenantId)) is not null)
                {
                    throw new InvalidOperationException(
                        $"{entityType.DisplayName()} has a TenantId property but does not implement ITenantOwned: it would get no tenant filter and no tenant "
                        + "stamping (05 §4.3). Implement ITenantOwned, or rename the property if it is not the owner of the row.");
                }

                continue;
            }

            // EF Core puts query filters on the root of a hierarchy only; the derived types inherit it.
            if (entityType.BaseType is null)
            {
                ApplyTenantFilterMethod.MakeGenericMethod(entityType.ClrType).Invoke(this, [modelBuilder]);
            }
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ITenantOwned =>
        modelBuilder.Entity<TEntity>().HasQueryFilter(
            TenantFilterName,
            entity => HasTenant && EF.Property<TenantId>(entity, nameof(ITenantOwned.TenantId)) == FilterTenant);
}
