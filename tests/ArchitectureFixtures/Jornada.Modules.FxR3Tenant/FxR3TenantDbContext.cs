using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3Tenant;

/// <summary>Violates rule 3 from a context built on <see cref="TenantDbContext"/>: one table in the schema of the module (fine), one in "org".</summary>
internal sealed class FxR3TenantDbContext(DbContextOptions<FxR3TenantDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(FxR3TenantModule.Schema);
        modelBuilder.Entity<OwnTenantRow>().ToTable("own_rows");
        modelBuilder.Entity<ForeignTenantRow>().ToTable("people", "org");
    }
}

internal sealed class OwnTenantRow : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }
}

internal sealed class ForeignTenantRow : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }
}
