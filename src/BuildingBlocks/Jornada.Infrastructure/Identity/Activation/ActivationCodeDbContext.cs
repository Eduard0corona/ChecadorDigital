using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Identity.Activation;

/// <summary>
/// The table <c>identity.ActivationCode</c> as the API writes it (06 ENT-ActivationCode: "lo inserta <c>jornada_api</c>"; BLK-F1-009 part 9b): over the
/// shared connection of the scope, so a new code and the invitation that names it commit or roll back together (05 §3.5). It only maps that table, with
/// the mapping of <see cref="JornadaIdentityDbContext"/>, which owns its migrations; this context has none. The schema has no tenant: no interceptor of the
/// tenant (06 §4.2), and the issuer filters by the tenant of the scope itself.
/// </summary>
internal sealed class ActivationCodeDbContext : DbContext
{
    /// <summary>A context of the scope, enlisted in the transaction of the command.</summary>
    /// <param name="options">The options, over <see cref="UnitOfWorkConnection.Connection"/>.</param>
    /// <param name="unitOfWork">The connection and transaction of the scope.</param>
    public ActivationCodeDbContext(DbContextOptions<ActivationCodeDbContext> options, UnitOfWorkConnection unitOfWork)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        unitOfWork.Enlist(this);
    }

    /// <summary>The codes.</summary>
    public DbSet<ActivationCode> ActivationCodes => Set<ActivationCode>();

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
        modelBuilder.Entity<ActivationCode>(ActivationCodeMapping.Configure);
    }
}
