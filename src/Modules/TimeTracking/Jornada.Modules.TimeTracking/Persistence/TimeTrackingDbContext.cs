using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// The context of the <c>time</c> schema (06 §3.5), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the provisional
/// <c>time.Punch</c> of the walking skeleton (10 BLK-F0-012), which BLK-F1-006 replaces.
/// </summary>
internal sealed class TimeTrackingDbContext(DbContextOptions<TimeTrackingDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    internal DbSet<Punch> Punches => Set<Punch>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(TimeTrackingModule.Schema);
        modelBuilder.Entity<Punch>(entity =>
        {
            entity.ToTable("Punch", static table =>
            {
                table.HasCheckConstraint("CK_Punch_PunchType", $"[PunchType] IN ({Quoted(PunchVocabulary.PunchTypes)})");
                table.HasCheckConstraint(
                    "CK_Punch_BreakType",
                    $"[BreakType] IS NULL OR ([PunchType] = '{PunchVocabulary.BreakStart}' AND [BreakType] IN ({Quoted(PunchVocabulary.BreakTypes)}))");

                // What the skeleton records and nothing else: an online web punch whose time the server observed (RN-007). BLK-F1-006 brings the other
                // channels, the offline capture and the estimated times, in its own table.
                table.HasCheckConstraint("CK_Punch_Channel", $"[Channel] = '{PunchVocabulary.WebChannel}'");
                table.HasCheckConstraint("CK_Punch_Online", "[CapturedOffline] = 0");
                table.HasCheckConstraint("CK_Punch_TrustedTimeSource", $"[TrustedTimeSource] = '{PunchVocabulary.ServerReceipt}'");
                table.HasCheckConstraint("CK_Punch_TimeEvidenceStatus", $"[TimeEvidenceStatus] = '{PunchVocabulary.ServerObserved}'");
                table.HasCheckConstraint("CK_Punch_ServerReceipt", "[TrustedOccurredAtUtc] = [ReceivedAtUtc]");
            });

            // 06 ENT-Punch: the primary key is not clustered; the clustered index leads with the tenant and the worker, so the inserts of the peak spread
            // across workers and the history of a worker is one contiguous range.
            entity.HasKey(static punch => punch.Id).IsClustered(false);
            entity.HasIndex(static punch => new { punch.TenantId, punch.EmployeeId, punch.TrustedOccurredAtUtc, punch.Id })
                .HasDatabaseName("CIX_Punch")
                .IsUnique()
                .IsClustered()
                .HasFillFactor(90);

            // RN-023: the one source of the key of idempotency.
            entity.HasIndex(static punch => new { punch.TenantId, punch.ClientPunchId })
                .HasDatabaseName("UQ_Punch_TenantId_ClientPunchId")
                .IsUnique()
                .HasFillFactor(90);

            entity.Property(static punch => punch.Id).ValueGeneratedNever();
            entity.Property(static punch => punch.PunchType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.BreakType).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.Channel).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.TrustedTimeSource).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.TimeEvidenceStatus).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.CaptureTimeZone).HasMaxLength(PunchVocabulary.TimeZoneMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.AppVersion).HasMaxLength(PunchVocabulary.AppVersionMaxLength).IsUnicode(false);
            entity.Property(static punch => punch.DeviceWallClock).HasPrecision(3);
        });
    }

    // Binary collation: the codes and the zones are compared exactly, as the code does ('clockin' is not 'ClockIn').
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
