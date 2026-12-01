using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// The context of the <c>plat</c> schema (06 §3.1). The schema has no tenant, so it is a plain context, exempt from row-level security (06 §4.2): today the
/// catalogue of roles (06 ENT-Role); the tenants, plans and the regulatory catalogue join with their blocks. Its migrations live with it and the DbMigrator
/// applies them first (06 §9.1).
/// </summary>
internal sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    internal DbSet<RoleRecord> Roles => Set<RoleRecord>();

    internal DbSet<RolePermissionRecord> RolePermissions => Set<RolePermissionRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(PlatformModule.Schema);
        modelBuilder.Entity<RoleRecord>(entity =>
        {
            entity.ToTable("Role");
            entity.HasKey(static role => role.Code);
            entity.Property(static role => role.Code).HasMaxLength(32).IsUnicode(false);
            entity.Property(static role => role.Name).HasMaxLength(100);
        });
        modelBuilder.Entity<RolePermissionRecord>(entity =>
        {
            entity.ToTable("RolePermission");
            entity.HasKey(static cell => new { cell.RoleCode, cell.Permission });
            entity.Property(static cell => cell.RoleCode).HasMaxLength(32).IsUnicode(false);
            entity.Property(static cell => cell.Permission).HasMaxLength(96).IsUnicode(false);
            entity.Property(static cell => cell.DefaultScope).HasMaxLength(16).IsUnicode(false);
            entity.HasOne<RoleRecord>().WithMany().HasForeignKey(static cell => cell.RoleCode).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
