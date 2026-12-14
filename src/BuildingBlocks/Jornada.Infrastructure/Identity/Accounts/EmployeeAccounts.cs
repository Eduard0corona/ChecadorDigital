using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Identity.Accounts;

/// <summary>
/// The account of a worker in the tenant of the scope (06 ENT-TenantMembership: the link between the person and their employee record that the activation
/// of RF-ADM-008 sets): what the recipients of Organization read to tell a worker something (05 §3.4, <c>Organization.Contracts.Recipients</c>; BLK-F1-021
/// part 21e-1). The schema <c>identity</c> belongs to the identity, so a module asks through this port and never maps it (05 §3.2).
/// </summary>
public interface IEmployeeAccounts
{
    /// <summary>
    /// The user whose membership in the tenant of the scope is linked to <paramref name="employee"/> and is <see cref="MembershipStatus.Active"/>; null when
    /// the worker never activated an account, or their membership is invited, suspended or revoked.
    /// </summary>
    /// <param name="employee">The worker, of the tenant of the scope.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<UserId?> FindActiveUserAsync(EmployeeId employee, CancellationToken cancellationToken);

    /// <summary>
    /// The user whose membership in the tenant of the scope is linked to <paramref name="employee"/>, whatever its status; null when the worker never had
    /// an account. What the access and the suppression of the data of a worker read (D56; BLK-F1-033): a notification of theirs went to that user.
    /// </summary>
    /// <param name="employee">The worker, of the tenant of the scope.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<UserId?> FindUserAsync(EmployeeId employee, CancellationToken cancellationToken);
}

/// <summary>
/// The table <c>identity.TenantMembership</c> as a reader of the accounts of the workers sees it, over the shared connection of the scope, so a read inside a
/// command or the delivery of an integration event joins its transaction (05 §3.5). It maps only that table, read only, with the mapping of
/// <see cref="JornadaIdentityDbContext"/>, which owns its migrations; this context has none. The schema has no tenant: no interceptor of the tenant (06 §4.2),
/// and the reader filters by the tenant of the scope itself. <c>jornada_app_role</c> may read the table, and the worker is a member of it
/// (<c>db/security/050_identity.sql</c>).
/// </summary>
internal sealed class EmployeeAccountDbContext : DbContext
{
    /// <summary>A context of the scope, enlisted in the transaction of the command or the delivery in progress.</summary>
    /// <param name="options">The options, over <see cref="UnitOfWorkConnection.Connection"/>.</param>
    /// <param name="unitOfWork">The connection and transaction of the scope.</param>
    public EmployeeAccountDbContext(DbContextOptions<EmployeeAccountDbContext> options, UnitOfWorkConnection unitOfWork)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        unitOfWork.Enlist(this);
    }

    /// <summary>The memberships.</summary>
    public DbSet<TenantMembership> Memberships => Set<TenantMembership>();

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // 06 §1: an instant is datetime2(3) UTC, as in JornadaIdentityDbContext.
        configurationBuilder.Properties<DateTime>().HavePrecision(3);
        configurationBuilder.Properties<DateTime?>().HavePrecision(3);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(JornadaIdentityDbContext.Schema);
        modelBuilder.Entity<TenantMembership>(membership =>
        {
            membership.ToTable("TenantMembership");
            membership.HasKey(static m => new { m.UserId, m.TenantId });
            membership.Property(static m => m.Status).HasConversion<string>().HasMaxLength(16).IsUnicode(false);
        });
    }
}

/// <summary><see cref="IEmployeeAccounts"/> over <see cref="EmployeeAccountDbContext"/>, in the tenant of the scope (an explicit filter: no row-level security).</summary>
internal sealed class EmployeeAccounts(EmployeeAccountDbContext context, ITenantContext tenantContext) : IEmployeeAccounts
{
    public ValueTask<UserId?> FindActiveUserAsync(EmployeeId employee, CancellationToken cancellationToken) => FindAsync(employee, activeOnly: true, cancellationToken);

    public ValueTask<UserId?> FindUserAsync(EmployeeId employee, CancellationToken cancellationToken) => FindAsync(employee, activeOnly: false, cancellationToken);

    private async ValueTask<UserId?> FindAsync(EmployeeId employee, bool activeOnly, CancellationToken cancellationToken)
    {
        var tenant = (tenantContext.TenantId ?? throw new InvalidOperationException("The account of a worker is read inside the scope of a tenant.")).Value;
        var id = employee.Value;
        var users = await context.Memberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenant && membership.EmployeeId == id && (!activeOnly || membership.Status == MembershipStatus.Active))
            .Select(static membership => membership.UserId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return users switch
        {
            [] => null,
            [var user] => UserId.From(user),
            _ => throw new InvalidOperationException("A worker has one membership per tenant (UQ (TenantId, EmployeeId) of identity.TenantMembership)."),
        };
    }
}
