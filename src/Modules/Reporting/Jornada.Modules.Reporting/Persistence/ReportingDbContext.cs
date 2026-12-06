using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Reporting.Persistence;

/// <summary>
/// The context of the <c>rep</c> schema (06 §3.11), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the daily fact
/// of each worker (BLK-F1-017 part 17f-1). The facts are projections (06 §5.1): the attendance of each date rebuilds them (04 §2.7).
/// </summary>
internal sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>The minutes of a day: none is negative.</summary>
    private static readonly string[] MinuteColumns =
    [
        nameof(DailyEmployeeFact.ScheduledMinutes), nameof(DailyEmployeeFact.GrossMinutes), nameof(DailyEmployeeFact.ComputableBreakMinutes),
        nameof(DailyEmployeeFact.NonComputableBreakMinutes), nameof(DailyEmployeeFact.EarlyArrivalExcludedMinutes), nameof(DailyEmployeeFact.EffectiveMinutes),
        nameof(DailyEmployeeFact.ProvisionalMinutes), nameof(DailyEmployeeFact.DisputedMinutes),
    ];

    internal DbSet<DailyEmployeeFact> DailyEmployeeFacts => Set<DailyEmployeeFact>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(ReportingModule.Schema);
        ConfigureDailyEmployeeFact(modelBuilder);
    }

    // 06 ENT-DailyEmployeeFact: clustered by date (the reports read a period of the tenant), unique by worker and date (the upsert of each date reads it
    // so). The columnstore index comes with the other columns (BLK-F3-003).
    private static void ConfigureDailyEmployeeFact(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<DailyEmployeeFact>(entity =>
        {
            entity.ToTable("DailyEmployeeFact", static table =>
            {
                table.HasCheckConstraint("CK_DailyEmployeeFact_FactVersion", "[FactVersion] >= 1");
                table.HasCheckConstraint("CK_DailyEmployeeFact_DayKind", $"[DayKind] IN ({Quoted(ReportingVocabulary.DayKinds)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_EffectiveWorkMode", $"[EffectiveWorkMode] IN ({Quoted(ReportingVocabulary.WorkModes)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_WorkdayType", $"[WorkdayType] IN ({Quoted(ReportingVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_ActualWorkdayType", $"[ActualWorkdayType] IN ({Quoted(ReportingVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_Minutes", string.Join(" AND ", MinuteColumns.Select(static column => $"[{column}] >= 0")));

                // RN-026: W_d never exceeds what was worked, and what is provisional or disputed is part of W_d (RN-030, RN-162), as in att.WorkdayRecord.
                table.HasCheckConstraint("CK_DailyEmployeeFact_EffectiveMinutes", "[EffectiveMinutes] <= [GrossMinutes]");
                table.HasCheckConstraint("CK_DailyEmployeeFact_ProvisionalMinutes", "[ProvisionalMinutes] <= [EffectiveMinutes] AND [DisputedMinutes] <= [EffectiveMinutes]");
                table.HasCheckConstraint("CK_DailyEmployeeFact_DesignatedToWork", "[DesignatedToWork] = 0 OR [IsHoliday] = 1");
                table.HasCheckConstraint("CK_DailyEmployeeFact_Counts", "[WorkdayCount] >= 0 AND [MissingPunchOpenCount] >= 0");
                table.HasCheckConstraint("CK_DailyEmployeeFact_CalculationVersion", "[CalculationVersion] >= 1");

                // A date with workdays says what calculated them and how they classify; a date without them has none of that, nothing worked and nothing
                // open, provisional or missing (a rest day, a holiday or an absence: the dense row of 04 S-01). IsCorrected, IsDisputed and IsPostClose stay
                // free: a correction can leave a date without workdays (RN-162, RN-224).
                table.HasCheckConstraint(
                    "CK_DailyEmployeeFact_Workdays",
                    "([WorkdayCount] >= 1 AND [CalculationVersion] IS NOT NULL AND [RuleSetVersion] IS NOT NULL AND [WorkdayType] IS NOT NULL AND [ActualWorkdayType] IS NOT NULL)"
                    + " OR ([WorkdayCount] = 0 AND [CalculationVersion] IS NULL AND [RuleSetVersion] IS NULL AND [WorkdayType] IS NULL AND [ActualWorkdayType] IS NULL"
                    + " AND [GrossMinutes] = 0 AND [IsOpen] = 0 AND [IsIncomplete] = 0 AND [IsProvisional] = 0 AND [MissingPunchOpenCount] = 0)");
            });

            entity.HasKey(static fact => new { fact.TenantId, fact.WorkdayDate, fact.EmployeeId }).IsClustered();
            entity.HasIndex(static fact => new { fact.TenantId, fact.EmployeeId, fact.WorkdayDate }).IsUnique();

            entity.Property(static fact => fact.FactVersion).IsConcurrencyToken();
            entity.Property(static fact => fact.RuleSetVersion).HasMaxLength(ReportingVocabulary.RuleSetVersionMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.DayKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.WorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.ActualWorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.ReferenceTimeZone).HasMaxLength(ReportingVocabulary.TimeZoneMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.EffectiveWorkMode).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
        });

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
