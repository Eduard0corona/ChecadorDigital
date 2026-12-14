using Jornada.Application;
using Jornada.Application.Authorization;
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

    /// <summary>
    /// The users of the <see cref="MembershipStatus.Active"/> memberships in the tenant of the scope linked to <paramref name="employees"/>, by worker, in one
    /// read: a worker without one is not in the answer (<see cref="FindActiveUserAsync"/> for each, at once). At most <see cref="EmployeeAccountBatch.MaxSize"/>
    /// workers, so the list of ids of the statement stays bounded (BLK-F1-021 part 21e-2: the workers of an employer, by pages).
    /// </summary>
    /// <param name="employees">The workers, of the tenant of the scope; repeated ids count once.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">More than <see cref="EmployeeAccountBatch.MaxSize"/> distinct workers.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<IReadOnlyDictionary<EmployeeId, UserId>> FindActiveUsersAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken);

    /// <summary>
    /// The state of the membership of <paramref name="user"/> in the tenant of the scope (<see cref="TenantMemberStatus.None"/> when they never belonged
    /// to it) and the worker it is linked to while it is <see cref="MembershipStatus.Active"/>, as <c>ITenantMembers</c> answers them in the API: what a
    /// job that acts for a person without a session reads of them (the asynchronous export of a report, BLK-F1-032 part 32i-1), in any host.
    /// </summary>
    /// <param name="user">The person.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<(TenantMemberStatus Status, EmployeeId? Employee)> FindMembershipAsync(UserId user, CancellationToken cancellationToken);
}

/// <summary>The bound of <see cref="IEmployeeAccounts.FindActiveUsersAsync"/>.</summary>
public static class EmployeeAccountBatch
{
    /// <summary>The most workers one read takes: the largest page of 07 §1.5, well below the 2,100 parameters of a statement of SQL Server.</summary>
    public const int MaxSize = 200;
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

    public async ValueTask<IReadOnlyDictionary<EmployeeId, UserId>> FindActiveUsersAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employees);
        List<Guid> ids = [.. employees.Select(static employee => employee.Value).Distinct()];
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Count, EmployeeAccountBatch.MaxSize, nameof(employees));
        var tenant = Tenant();
        if (ids.Count == 0)
        {
            return new Dictionary<EmployeeId, UserId>();
        }

        var rows = await context.Memberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenant && membership.EmployeeId != null && ids.Contains(membership.EmployeeId.Value)
                && membership.Status == MembershipStatus.Active)
            .Select(static membership => new { Employee = membership.EmployeeId!.Value, membership.UserId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var users = new Dictionary<EmployeeId, UserId>();
        foreach (var row in rows)
        {
            if (!users.TryAdd(EmployeeId.From(row.Employee), UserId.From(row.UserId)))
            {
                throw new InvalidOperationException("A worker has one membership per tenant (UQ (TenantId, EmployeeId) of identity.TenantMembership).");
            }
        }

        return users;
    }

    public async ValueTask<(TenantMemberStatus Status, EmployeeId? Employee)> FindMembershipAsync(UserId user, CancellationToken cancellationToken)
    {
        var tenant = Tenant();
        var id = user.Value;
        var rows = await context.Memberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenant && membership.UserId == id)
            .Select(static membership => new { membership.Status, membership.EmployeeId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows switch
        {
            [] => (TenantMemberStatus.None, null),
            [{ Status: MembershipStatus.Active } row] => (TenantMemberStatus.Active, row.EmployeeId is { } employee ? EmployeeId.From(employee) : null),
            [{ Status: MembershipStatus.Invited }] => (TenantMemberStatus.Invited, null),
            [{ Status: MembershipStatus.Suspended }] => (TenantMemberStatus.Suspended, null),
            [{ Status: MembershipStatus.Revoked }] => (TenantMemberStatus.Revoked, null),
            [_] => throw new InvalidOperationException("A membership is invited, active, suspended or revoked (CK_TenantMembership_Status)."),
            _ => throw new InvalidOperationException("A person has one membership per tenant (its key)."),
        };
    }

    private async ValueTask<UserId?> FindAsync(EmployeeId employee, bool activeOnly, CancellationToken cancellationToken)
    {
        var tenant = Tenant();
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

    // The schema identity has no row-level security (06 §4.2): every read filters by the tenant of the scope itself.
    private Guid Tenant() =>
        (tenantContext.TenantId ?? throw new InvalidOperationException("The account of a worker is read inside the scope of a tenant.")).Value;
}
