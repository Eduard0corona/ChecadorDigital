using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Idempotency;

/// <summary>
/// The context of the <c>api</c> schema of the host <c>Jornada.Api</c> (06 §1.2, §3.12): <c>api.IdempotencyRecord</c>, with row-level security and the tenant
/// filter of <see cref="TenantDbContext"/>. Its migrations live with it and the DbMigrator applies them (06 §9.1).
/// </summary>
public sealed class ApiDbContext(DbContextOptions<ApiDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    /// <summary>The schema of the API host.</summary>
    public const string Schema = "api";

    internal DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<IdempotencyRecord>(entity =>
        {
            // The hash of the request is missing only while a reservation of POST /imports reads its file (06 ENT-IdempotencyRecord, BLK-F1-009 part 9f-2a).
            entity.ToTable("IdempotencyRecord", static table => table.HasCheckConstraint(
                "CK_IdempotencyRecord_RequestHash", $"[RequestHash] IS NOT NULL OR [Status] = {IdempotencyRecord.InProgress}"));
            entity.HasKey(record => new { record.TenantId, record.IdempotencyKey });
            entity.Property(record => record.RequestHash).HasMaxLength(32).IsFixedLength();
            entity.Property(record => record.ResponseHeadersJson);
            entity.HasIndex(record => record.ExpiresAtUtc);
        });
    }
}
