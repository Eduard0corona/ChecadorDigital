using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// The context of the <c>compl</c> schema (06 §3.4), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the data keys of
/// the envelope encryption (06 ENT-TenantDataKey, BLK-F1-002 part 2c).
/// </summary>
internal sealed class ComplianceDbContext(DbContextOptions<ComplianceDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    /// <summary>The longest wrapped key the column keeps (06: vb(512); RSA-OAEP with RSA 4096 is 512 bytes).</summary>
    public const int WrappedDekMaxLength = 512;

    internal DbSet<TenantDataKey> TenantDataKeys => Set<TenantDataKey>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(ComplianceModule.Schema);
        modelBuilder.Entity<TenantDataKey>(entity =>
        {
            entity.ToTable("TenantDataKey", static table =>
            {
                table.HasCheckConstraint("CK_TenantDataKey_KeyYear", "[KeyYear] = 0 OR [KeyYear] BETWEEN 2000 AND 9999");
                table.HasCheckConstraint("CK_TenantDataKey_KeyVersion", "[KeyVersion] >= 1");
                table.HasCheckConstraint("CK_TenantDataKey_Algorithm", "[Algorithm] = 'A256GCM'");
                table.HasCheckConstraint("CK_TenantDataKey_WrappedDek", "DATALENGTH([WrappedDek]) > 0");
                table.HasCheckConstraint("CK_TenantDataKey_KekKeyVersion", "LEN([KekKeyVersion]) > 0");
            });
            entity.HasKey(static key => new { key.TenantId, key.KeyYear, key.KeyVersion });
            entity.Property(static key => key.WrappedDek).HasMaxLength(WrappedDekMaxLength);
            entity.Property(static key => key.KekKeyVersion).HasMaxLength(64).IsUnicode(false);
            entity.Property(static key => key.Algorithm).HasMaxLength(16).IsUnicode(false);
            entity.Property(static key => key.CreatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static key => key.RetiredAtUtc).HasColumnType("datetime2(3)");
        });
    }
}
