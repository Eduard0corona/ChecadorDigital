using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Scheduling.Schedules;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// The context of the <c>sched</c> schema (06 §3.5), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the schedule
/// templates and their versions (BLK-F1-004 part 4b).
/// </summary>
internal sealed class SchedulingDbContext(DbContextOptions<SchedulingDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    internal DbSet<WorkSchedule> WorkSchedules => Set<WorkSchedule>();

    internal DbSet<WorkScheduleVersion> WorkScheduleVersions => Set<WorkScheduleVersion>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(SchedulingModule.Schema);

        modelBuilder.Entity<WorkSchedule>(entity =>
        {
            entity.ToTable("WorkSchedule", static table =>
            {
                table.HasCheckConstraint("CK_WorkSchedule_Kind", $"[Kind] IN ({Quoted(ScheduleVocabulary.Kinds)})");
                table.HasCheckConstraint("CK_WorkSchedule_Status", $"[Status] IN ({Quoted(ScheduleVocabulary.Statuses)})");
            });
            entity.HasKey(static schedule => schedule.Id);

            // Binary collation: the codes are compared exactly, as the code does.
            entity.Property(static schedule => schedule.Code).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static schedule => schedule.Name).HasMaxLength(200);
            entity.Property(static schedule => schedule.Kind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static schedule => schedule.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue(ScheduleVocabulary.Active);
            entity.Property(static schedule => schedule.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static schedule => schedule.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static schedule => schedule.RowVersion).IsRowVersion();
            entity.HasIndex(static schedule => new { schedule.TenantId, schedule.Code }).IsUnique().HasDatabaseName("UQ_WorkSchedule_TenantId_Code");
            entity.HasIndex(static schedule => new { schedule.TenantId, schedule.Name, schedule.Id });
        });

        modelBuilder.Entity<WorkScheduleVersion>(entity =>
        {
            entity.ToTable("WorkScheduleVersion", static table =>
            {
                table.HasCheckConstraint("CK_WorkScheduleVersion_VersionNumber", "[VersionNumber] >= 1");
                table.HasCheckConstraint("CK_WorkScheduleVersion_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                table.HasCheckConstraint("CK_WorkScheduleVersion_DefinitionJson", "ISJSON([DefinitionJson]) = 1");
                table.HasCheckConstraint("CK_WorkScheduleVersion_ScheduledWorkdayType", $"[ScheduledWorkdayType] IN ({Quoted(ScheduleVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_WorkScheduleVersion_WeeklyScheduledMinutes", "[WeeklyScheduledMinutes] BETWEEN 0 AND 10080");
                table.HasCheckConstraint("CK_WorkScheduleVersion_ValidationResultJson", "[ValidationResultJson] IS NULL OR ISJSON([ValidationResultJson]) = 1");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_WorkScheduleVersion_ContentImmutable");
            });
            entity.HasKey(static version => version.Id);
            entity.Property(static version => version.DefinitionJson).IsRequired();
            entity.Property(static version => version.ScheduledWorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.HasOne<WorkSchedule>().WithMany().HasForeignKey(static version => version.WorkScheduleId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_WorkScheduleVersion_WorkSchedule");
            entity.HasIndex(static version => new { version.TenantId, version.WorkScheduleId, version.VersionNumber }).IsUnique()
                .HasDatabaseName("UQ_WorkScheduleVersion_TenantId_WorkScheduleId_VersionNumber");

            // RN-040 reads the version in force on a date: by template and first day.
            entity.HasIndex(static version => new { version.TenantId, version.WorkScheduleId, version.ValidFrom })
                .IncludeProperties(static version => new { version.ValidTo });
        });
    }

    private const string BinaryCollation = "Latin1_General_100_BIN2";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
