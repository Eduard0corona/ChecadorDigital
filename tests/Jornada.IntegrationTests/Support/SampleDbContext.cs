using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.IntegrationTests.Support;

/// <summary>A tenant-owned row of the sample module of the tests (no personal data).</summary>
public sealed class SampleRecord : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public TenantId TenantId { get; private set; }

    public string Note { get; set; } = string.Empty;
}

/// <summary>The context of the sample module: schema <c>sample</c>, one tenant-owned table.</summary>
public sealed class SampleDbContext(DbContextOptions<SampleDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    public const string Schema = "sample";

    public DbSet<SampleRecord> Records => Set<SampleRecord>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<SampleRecord>(entity =>
        {
            entity.ToTable(nameof(SampleRecord));
            entity.HasKey(record => record.Id);
            entity.Property(record => record.Note).HasMaxLength(100);
        });
    }
}
