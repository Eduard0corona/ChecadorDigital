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

/// <summary>An append-only row of the sample module (evidence-like: inserted, never updated nor deleted).</summary>
public sealed class SampleEvent : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public TenantId TenantId { get; private set; }

    public string Note { get; set; } = string.Empty;
}

/// <summary>A content-immutable row of the sample module: only <see cref="Status"/> may change after insertion.</summary>
public sealed class SampleCorrection : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public TenantId TenantId { get; private set; }

    public string Status { get; set; } = "Pending";

    public string Note { get; set; } = string.Empty;
}

/// <summary>The context of the sample module: schema <c>sample</c>, one mutable, one append-only and one content-immutable tenant-owned table.</summary>
public sealed class SampleDbContext(DbContextOptions<SampleDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    public const string Schema = "sample";

    public DbSet<SampleRecord> Records => Set<SampleRecord>();

    public DbSet<SampleEvent> Events => Set<SampleEvent>();

    public DbSet<SampleCorrection> Corrections => Set<SampleCorrection>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<SampleRecord>(entity =>
        {
            entity.ToTable(nameof(SampleRecord));
            entity.HasKey(record => record.Id);
            entity.Property(record => record.Note).HasMaxLength(100);
        });
        modelBuilder.Entity<SampleEvent>(entity =>
        {
            entity.ToTable(nameof(SampleEvent));
            entity.HasKey(record => record.Id);
            entity.Property(record => record.Note).HasMaxLength(100);
        });
        modelBuilder.Entity<SampleCorrection>(entity =>
        {
            entity.ToTable(nameof(SampleCorrection));
            entity.HasKey(record => record.Id);
            entity.Property(record => record.Status).HasMaxLength(20);
            entity.Property(record => record.Note).HasMaxLength(100);
        });
    }
}
