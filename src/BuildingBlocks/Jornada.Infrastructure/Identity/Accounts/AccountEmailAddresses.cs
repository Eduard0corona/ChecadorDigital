using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Identity.Accounts;

/// <summary>
/// The e-mail address of the account of a user of the tenant of the scope (06 ENT-User <c>Email</c>, <b>DP</b>): where the e-mail of a notification goes
/// (05 §10.2 step 5; ADR-013 decision 3; BLK-F1-021 part 21f). The schema <c>identity</c> belongs to the identity, so the module Notifications asks through
/// this port and never maps it (05 §3.2), and reads the address only when it sends: it never stores it (06 ENT-NotificationDelivery).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c>: only a confirmed address (<c>EmailConfirmed</c>) of an account that is neither disabled nor deleted, with an active membership in the
/// tenant of the scope. An unconfirmed address may have a typo, and the e-mail would reach someone else; a disabled or deleted account, or a revoked
/// membership, is a person the tenant no longer notifies. A locked account (SEC-027) still gets it: the lock protects the sign-in, not the notices.
/// </para>
/// <para>
/// <c>PA-021-23</c>: <c>jornada_worker_role</c> cannot read <c>identity.User</c> today (<c>db/security/050_identity.sql</c> keeps the address, the phone and
/// the keys from the application). Until the owner decides how the worker reads the address (a grant of the columns, or a view of its own), a read fails in
/// a real database and nothing is sent; e-mail is off everywhere (D58) and the tests read as the owner of the database.
/// </para>
/// </remarks>
public interface IAccountEmailAddresses
{
    /// <summary>
    /// The confirmed addresses of <paramref name="users"/>, by user, in one read: a user without one, or without an active membership in the tenant of the
    /// scope, is not in the answer. At most <see cref="AccountEmailAddressBatch.MaxSize"/> users.
    /// </summary>
    /// <param name="users">The users; repeated ids count once.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">More than <see cref="AccountEmailAddressBatch.MaxSize"/> distinct users.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<IReadOnlyDictionary<UserId, string>> FindConfirmedAsync(IReadOnlyCollection<UserId> users, CancellationToken cancellationToken);
}

/// <summary>The bound of <see cref="IAccountEmailAddresses.FindConfirmedAsync"/>.</summary>
public static class AccountEmailAddressBatch
{
    /// <summary>The most users one read takes: a batch of the job of e-mail, well below the 2,100 parameters of a statement of SQL Server.</summary>
    public const int MaxSize = 200;
}

/// <summary>The columns of <c>identity.User</c> that the address of an account needs, and nothing else of the person.</summary>
internal sealed class AccountEmailRow
{
    public Guid Id { get; set; }

    public string? Email { get; set; }

    public bool EmailConfirmed { get; set; }

    public UserStatus Status { get; set; }
}

/// <summary>
/// The tables <c>identity.User</c> (four of its columns) and <c>identity.TenantMembership</c> as the reader of the addresses sees them, over the shared
/// connection of the scope (05 §3.5), read only, with the mapping of <see cref="JornadaIdentityDbContext"/>, which owns their migrations; this context has
/// none. The schema has no tenant: the reader filters by the tenant of the scope itself.
/// </summary>
internal sealed class AccountEmailDbContext : DbContext
{
    /// <summary>A context of the scope, enlisted in the connection of the scope.</summary>
    /// <param name="options">The options, over <see cref="UnitOfWorkConnection.Connection"/>.</param>
    /// <param name="unitOfWork">The connection and transaction of the scope.</param>
    public AccountEmailDbContext(DbContextOptions<AccountEmailDbContext> options, UnitOfWorkConnection unitOfWork)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        unitOfWork.Enlist(this);
    }

    /// <summary>The accounts.</summary>
    public DbSet<AccountEmailRow> Accounts => Set<AccountEmailRow>();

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
        modelBuilder.Entity<AccountEmailRow>(account =>
        {
            account.ToTable("User");
            account.HasKey(static a => a.Id);
            account.Property(static a => a.Email).HasMaxLength(254);
            account.Property(static a => a.Status).HasConversion<string>().HasMaxLength(16).IsUnicode(false);
        });
        modelBuilder.Entity<TenantMembership>(membership =>
        {
            membership.ToTable("TenantMembership");
            membership.HasKey(static m => new { m.UserId, m.TenantId });
            membership.Property(static m => m.Status).HasConversion<string>().HasMaxLength(16).IsUnicode(false);
        });
    }
}

/// <summary><see cref="IAccountEmailAddresses"/> over <see cref="AccountEmailDbContext"/>, in the tenant of the scope (an explicit filter: no row-level security).</summary>
internal sealed class AccountEmailAddresses(AccountEmailDbContext context, ITenantContext tenantContext) : IAccountEmailAddresses
{
    public async ValueTask<IReadOnlyDictionary<UserId, string>> FindConfirmedAsync(IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(users);
        List<Guid> ids = [.. users.Select(static user => user.Value).Distinct()];
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Count, AccountEmailAddressBatch.MaxSize, nameof(users));
        var tenant = (tenantContext.TenantId ?? throw new InvalidOperationException("The address of an account is read inside the scope of a tenant.")).Value;
        if (ids.Count == 0)
        {
            return new Dictionary<UserId, string>();
        }

        var rows = await context.Accounts.AsNoTracking()
            .Where(account => ids.Contains(account.Id) && account.EmailConfirmed && account.Email != null && account.Email != ""
                && account.Status != UserStatus.Disabled && account.Status != UserStatus.Deleted
                && context.Memberships.Any(membership => membership.UserId == account.Id && membership.TenantId == tenant && membership.Status == MembershipStatus.Active))
            .Select(static account => new { account.Id, Email = account.Email! })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToDictionary(static row => UserId.From(row.Id), static row => row.Email);
    }
}
