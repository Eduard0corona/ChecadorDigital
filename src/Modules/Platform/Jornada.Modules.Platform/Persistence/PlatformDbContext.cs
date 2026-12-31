using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// The context of the <c>plat</c> schema (06 §3.1). The schema has no tenant, so it is a plain context, exempt from row-level security (06 §4.2): the
/// catalogue of roles (06 ENT-Role) and the regulatory catalogue (06 ENT-RegulatoryParameterSet, -Parameter, -StatutoryHoliday, -AuthorityExportTemplate,
/// BLK-F1-001), the tenants (06 ENT-Tenant, BLK-F1-002 part 2f) and the state of their provisioning (06 §9.3, BLK-F2-004 part 4h-2b-3a), the local base of the networks of anonymizers (05 §7.6, BLK-F1-007 part 7d), the
/// municipalities of the local reverse geocoding (06 ENT-Municipality, BLK-F1-010 part 10c-2) and the public registry of verification
/// (06 ENT-PublicVerificationRecord, BLK-F1-031 part 31d), which has a tenant but no row-level security, and the flags (06 ENT-FeatureFlag, brought forward
/// without their API by BLK-F2-004 part 4i-3b-1); the plans join with their block. Its migrations
/// live with it and the DbMigrator applies them first (06 §9.1). The legal catalogue is never seeded with <c>HasData</c>: it changes by validity, so
/// <c>db/seed/plat</c> merges it (06 §9.1).
/// </summary>
internal sealed class PlatformDbContext : DbContext
{
    /// <summary>The SRID of the <c>geography</c> of the boundaries: WGS84 (EPSG:4326), the datum of the GPS and of GeoJSON (RFC 7946).</summary>
    internal const int Wgs84 = 4326;

    /// <summary>A context of the scope: over the shared connection, it joins the transaction of the command (the writes of the platform, BLK-F1-001).</summary>
    /// <param name="options">The options.</param>
    /// <param name="unitOfWork">The connection and transaction of the scope, or <c>null</c> for a context used on its own (the migrator, the catalogue reader).</param>
    public PlatformDbContext(DbContextOptions<PlatformDbContext> options, UnitOfWorkConnection? unitOfWork = null)
        : base(WithGeography(options))
    {
        unitOfWork?.Enlist(this);
    }

    internal DbSet<RoleRecord> Roles => Set<RoleRecord>();

    internal DbSet<RolePermissionRecord> RolePermissions => Set<RolePermissionRecord>();

    internal DbSet<RegulatoryParameterSetRecord> RegulatoryParameterSets => Set<RegulatoryParameterSetRecord>();

    internal DbSet<RegulatoryParameterRecord> RegulatoryParameters => Set<RegulatoryParameterRecord>();

    internal DbSet<StatutoryHolidayRecord> StatutoryHolidays => Set<StatutoryHolidayRecord>();

    internal DbSet<AuthorityExportTemplateRecord> AuthorityExportTemplates => Set<AuthorityExportTemplateRecord>();

    internal DbSet<TenantRecord> Tenants => Set<TenantRecord>();

    internal DbSet<TenantProvisioningRecord> TenantProvisionings => Set<TenantProvisioningRecord>();

    internal DbSet<AnonymizerNetworkRecord> AnonymizerNetworks => Set<AnonymizerNetworkRecord>();

    internal DbSet<MunicipalityRecord> Municipalities => Set<MunicipalityRecord>();

    internal DbSet<PublicVerificationRow> PublicVerificationRecords => Set<PublicVerificationRow>();

    internal DbSet<FeatureFlagRecord> FeatureFlags => Set<FeatureFlagRecord>();

    /// <summary>
    /// The options with the <c>geography</c> type of SQL Server (NetTopologySuite, BLK-F1-010 part 10c-2: <c>plat.Municipality.Boundary</c>), wherever the
    /// context is created: the hosts, the DbMigrator and <c>dotnet ef</c>. Adding it twice changes nothing.
    /// </summary>
    internal static DbContextOptions<PlatformDbContext> WithGeography(DbContextOptions<PlatformDbContext> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var builder = new DbContextOptionsBuilder<PlatformDbContext>(options);
        new SqlServerDbContextOptionsBuilder(builder).UseNetTopologySuite();
        return builder.Options;
    }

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
        ConfigureRegulatoryCatalog(modelBuilder);
        ConfigureTenants(modelBuilder);
        ConfigureTenantProvisioning(modelBuilder);
        ConfigureAnonymizerNetworks(modelBuilder);
        ConfigureMunicipalities(modelBuilder);
        ConfigurePublicVerificationRecords(modelBuilder);
        ConfigureFeatureFlags(modelBuilder);
    }

    // 06 ENT-FeatureFlag (BLK-F2-004 part 4i-3b-1, decision of the owner of 31 December 2026, option (a): the table of BLK-F3-007 without its API). The
    // closed vocabulary of the scope and the value as any JSON value (06 §2; VALUE also takes a string, the shape of the mark of the cutover). The unique
    // index has no filter: EF would add "[ScopeId] IS NOT NULL" to a unique index over a nullable column, and then two Global rows of one key (both with a
    // null ScopeId) would pass; SQL Server compares the nulls of a unique index as equal, so there is at most one row per key and scope, Global included.
    private static void ConfigureFeatureFlags(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<FeatureFlagRecord>(entity =>
        {
            entity.ToTable("FeatureFlag", static table =>
            {
                table.HasCheckConstraint("CK_FeatureFlag_ScopeType", "[ScopeType] IN ('Global', 'Ring', 'Plan', 'Tenant')");
                table.HasCheckConstraint("CK_FeatureFlag_ValueJson", "[ValueJson] IS NULL OR ISJSON([ValueJson], VALUE) = 1");
            });
            entity.HasKey(static flag => flag.Id).HasName("PK_FeatureFlag");
            entity.Property(static flag => flag.Id).ValueGeneratedNever();
            entity.Property(static flag => flag.Key).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static flag => flag.ScopeType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static flag => flag.ScopeId).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static flag => flag.UpdatedAtUtc).HasPrecision(3);
            entity.Property(static flag => flag.RowVersion).IsRowVersion();
            entity.HasIndex(static flag => new { flag.Key, flag.ScopeType, flag.ScopeId }).IsUnique().HasFilter(null)
                .HasDatabaseName("UQ_FeatureFlag_Key_ScopeType_ScopeId");
        });

    // 06 ENT-PublicVerificationRecord (BLK-F1-031 part 31d): the public registry of the codes of verification, one row per code, written once by
    // RegisterPublicVerificationConsumer and never changed (no role has UPDATE or DELETE, db/security/060_platform.sql). The code and the kind are compared
    // exactly (binary collation); a code has the form of today (PublicVerifications.IsCode: DATALENGTH, since LIKE on varchar ignores trailing blanks), and
    // the SHA-256 of a manifest belongs to one record only. The folio has an index, not a unique one (06): the consumer refuses a second code of a folio.
    private static void ConfigurePublicVerificationRecords(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PublicVerificationRow>(entity =>
        {
            entity.ToTable("PublicVerificationRecord", static table =>
            {
                const string Group = "[0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z]";
                table.HasCheckConstraint("CK_PublicVerificationRecord_Code", $"DATALENGTH([Code]) = 14 AND [Code] LIKE '{Group}-{Group}-{Group}'");
                table.HasCheckConstraint(
                    "CK_PublicVerificationRecord_Kind", "[Kind] IN ('AuthorityExport', 'EmployeeCertificate', 'VacationStatement', 'PayrollExport')");
                table.HasCheckConstraint("CK_PublicVerificationRecord_EmployerLegalName", "[EmployerLegalName] IS NULL OR LEN([EmployerLegalName]) > 0");
                table.HasCheckConstraint("CK_PublicVerificationRecord_RecordCount", "[RecordCount] >= 0");
                table.HasCheckConstraint("CK_PublicVerificationRecord_Validity", "[ExpiresAtUtc] IS NULL OR [ExpiresAtUtc] > [GeneratedAtUtc]");
            });
            entity.HasKey(static record => record.Code).HasName("PK_PublicVerificationRecord");
            entity.Property(static record => record.Code).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.Kind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.ManifestSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static record => record.EmployerLegalName).HasMaxLength(254);
            entity.Property(static record => record.GeneratedAtUtc).HasPrecision(3);
            entity.Property(static record => record.ExpiresAtUtc).HasPrecision(3);
            entity.Property(static record => record.RevokedAtUtc).HasPrecision(3);
            entity.HasIndex(static record => record.ManifestSha256).IsUnique().HasDatabaseName("UQ_PublicVerificationRecord_ManifestSha256");
            entity.HasIndex(static record => record.ExportJobId).HasDatabaseName("IX_PublicVerificationRecord_ExportJobId");
        });

    // 06 ENT-Municipality (05 §7.2, BLK-F1-010 part 10c-2): the municipalities of the Marco Geoestadístico of INEGI with their boundary. The code holds the
    // state, so the state is its first two digits; the spatial index of the boundary (06: "índice espacial") is in the migration, because EF Core does
    // not model it, and it needs the clustered key PK_Municipality.
    private static void ConfigureMunicipalities(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<MunicipalityRecord>(entity =>
        {
            entity.ToTable("Municipality", static table =>
            {
                table.HasCheckConstraint("CK_Municipality_Code", "[Code] LIKE '[0-3][0-9][0-9][0-9][0-9]'");
                table.HasCheckConstraint("CK_Municipality_StateCode", "[StateCode] = LEFT([Code], 2) AND [StateCode] BETWEEN '01' AND '32'");
            });
            entity.HasKey(static municipality => municipality.Code).HasName("PK_Municipality");
            entity.Property(static municipality => municipality.Code).HasMaxLength(5).IsFixedLength().IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static municipality => municipality.StateCode).HasMaxLength(2).IsFixedLength().IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static municipality => municipality.Name).HasMaxLength(150);
            entity.Property(static municipality => municipality.StateAbbrev).HasMaxLength(8).IsUnicode(false);
            entity.Property(static municipality => municipality.TimeZone).HasMaxLength(64).IsUnicode(false);
            entity.Property(static municipality => municipality.Boundary).HasColumnType("geography");
        });

    // 05 §7.6 (BLK-F1-007 part 7d): the local base of the networks of cloud, hosting, VPN and relay providers. The key is where a range starts in its family,
    // which is also the order of the lookup (the last range that starts at or before the address, then whether it ends at or after it); the ranges of a
    // family never overlap, because the job merges them before writing. Each row is a range of its family, in order, like org.AllowedIpRange.
    private static void ConfigureAnonymizerNetworks(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AnonymizerNetworkRecord>(entity =>
        {
            entity.ToTable("AnonymizerNetwork", static table =>
            {
                table.HasCheckConstraint("CK_AnonymizerNetwork_Family", "[Family] IN (4, 6)");
                table.HasCheckConstraint(
                    "CK_AnonymizerNetwork_Range",
                    "DATALENGTH([RangeStart]) = DATALENGTH([RangeEnd]) AND DATALENGTH([RangeStart]) = CASE [Family] WHEN 4 THEN 4 WHEN 6 THEN 16 END AND [RangeEnd] >= [RangeStart]");
                table.HasCheckConstraint("CK_AnonymizerNetwork_Asn", "[Asn] BETWEEN 1 AND 4294967295");
            });
            entity.HasKey(static network => new { network.Family, network.RangeStart }).HasName("PK_AnonymizerNetwork");
            entity.Property(static network => network.Family).HasColumnType("tinyint");
            entity.Property(static network => network.RangeStart).HasMaxLength(16);
            entity.Property(static network => network.RangeEnd).HasMaxLength(16);
        });

    // 06 ENT-Tenant and its DDL of 06 §10.1: the names of its constraints and defaults, and the closed values of its status, its KEK and its region (D12:
    // the data of a tenant lives in Mexico Central). The values are compared exactly (binary collation), as the code writes them.
    private static void ConfigureTenants(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TenantRecord>(entity =>
        {
            entity.ToTable("Tenant", static table =>
            {
                table.HasCheckConstraint("CK_Tenant_Status", "[Status] IN ('Trial', 'Active', 'Grace', 'Suspended', 'Cancelled', 'Offboarding', 'Purged')");
                table.HasCheckConstraint("CK_Tenant_KekStatus", "[KekStatus] IN ('Active', 'PendingDestruction', 'Destroyed')");
                table.HasCheckConstraint("CK_Tenant_DataRegion", "[DataRegion] = 'mexicocentral'");
            });
            entity.HasKey(static tenant => tenant.Id).HasName("PK_Tenant");
            entity.Property(static tenant => tenant.Id).ValueGeneratedNever();
            entity.Property(static tenant => tenant.ShortCode).HasMaxLength(8).IsUnicode(false);
            entity.HasIndex(static tenant => tenant.ShortCode).IsUnique().HasDatabaseName("UQ_Tenant_ShortCode");
            entity.Property(static tenant => tenant.DisplayName).HasMaxLength(200);
            entity.Property(static tenant => tenant.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static tenant => tenant.DefaultTimeZone).HasMaxLength(64).IsUnicode(false).HasDefaultValue("America/Mexico_City");
            entity.Property(static tenant => tenant.DataRegion).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("mexicocentral");
            entity.Property(static tenant => tenant.KekKeyName).HasMaxLength(127).IsUnicode(false);
            entity.Property(static tenant => tenant.KekStatus).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static tenant => tenant.TrialEndsAtUtc).HasPrecision(3);
            entity.Property(static tenant => tenant.OffboardingStartedAtUtc).HasPrecision(3);
            entity.Property(static tenant => tenant.PurgedAtUtc).HasPrecision(3);
            entity.Property(static tenant => tenant.DatabaseRef).HasMaxLength(128).IsUnicode(false);
            entity.Property(static tenant => tenant.CreatedAtUtc).HasPrecision(3).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static tenant => tenant.UpdatedAtUtc).HasPrecision(3);
            entity.Property(static tenant => tenant.RowVersion).IsRowVersion();
        });

    // The durable state of the provisioning of a tenant (06 §9.3; BLK-F2-004 part 4h-2b-3a, PA-F2-004-58): one row per tenant, written pending with the
    // tenant and marked done once by the provisioning step in the scope of the tenant. The filtered index is the read of the recurring fan-out.
    private static void ConfigureTenantProvisioning(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TenantProvisioningRecord>(entity =>
        {
            entity.ToTable("TenantProvisioning");
            entity.HasKey(static row => row.Id).HasName("PK_TenantProvisioning");
            entity.Property(static row => row.Id).ValueGeneratedNever();
            entity.Property(static row => row.RequestedAtUtc).HasPrecision(3);
            entity.Property(static row => row.CompletedAtUtc).HasPrecision(3);
            entity.HasOne<TenantRecord>().WithOne().HasForeignKey<TenantProvisioningRecord>(static row => row.Id)
                .HasConstraintName("FK_TenantProvisioning_Tenant").OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(static row => row.Id).HasFilter("[CompletedAtUtc] IS NULL").HasDatabaseName("IX_TenantProvisioning_Pending");
        });

    // 06 ENT-RegulatoryParameterSet, -Parameter, -StatutoryHoliday and -AuthorityExportTemplate: the JSON is nvarchar(max) with ISJSON (06 §2), the
    // codes are compared exactly (binary collation) and no foreign key cascades (a published set is never deleted).
    private static void ConfigureRegulatoryCatalog(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RegulatoryParameterSetRecord>(entity =>
        {
            entity.ToTable("RegulatoryParameterSet", static table =>
            {
                table.HasCheckConstraint("CK_RegulatoryParameterSet_Status", "[Status] IN ('Draft', 'PendingSecondApproval', 'Published', 'Withdrawn')");
                // Two approvals by different people, the second never without the first (RN-222, RF-PLT-008 CA2). SUPUESTO: a published set does not
                // require them in the table, because the seeds of the normative package (db/seed/plat) are approved in the review of their PR; every
                // set created afterwards goes through the workflow of the two approvals (BLK-F1-001 part 1b).
                table.HasCheckConstraint("CK_RegulatoryParameterSet_DistinctApprovers", "[SecondApprovedByUserId] IS NULL OR [SecondApprovedByUserId] <> [FirstApprovedByUserId]");
                table.HasCheckConstraint("CK_RegulatoryParameterSet_SecondAfterFirst", "[SecondApprovedByUserId] IS NULL OR [FirstApprovedByUserId] IS NOT NULL");
                table.HasCheckConstraint("CK_RegulatoryParameterSet_Published", "[Status] <> 'Published' OR [PublishedAtUtc] IS NOT NULL");
                // UX-121: whoever creates a version does not approve it; two other people do.
                table.HasCheckConstraint(
                    "CK_RegulatoryParameterSet_AuthorIsNotApprover",
                    "[CreatedByUserId] IS NULL OR (([FirstApprovedByUserId] IS NULL OR [FirstApprovedByUserId] <> [CreatedByUserId]) AND ([SecondApprovedByUserId] IS NULL OR [SecondApprovedByUserId] <> [CreatedByUserId]))");

                // The triggers of db/security/060_platform.sql (the workflow of the two approvals; rows only into a draft). Declared so that EF saves without
                // OUTPUT, which SQL Server refuses on a table with triggers.
                table.HasTrigger("TR_RegulatoryParameterSet_Workflow");
            });
            entity.HasKey(static set => set.Id);
            entity.Property(static set => set.Id).ValueGeneratedNever();
            entity.HasIndex(static set => set.Code).IsUnique().HasDatabaseName("UQ_RegulatoryParameterSet_Code");
            entity.Property(static set => set.Code).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static set => set.Description).HasMaxLength(400);
            entity.Property(static set => set.SourceRef).HasMaxLength(400);
            // 06 says vc(16), too short for its own 'PendingSecondApproval' (21): vc(24). Proposed change to 06 in the PR of the block.
            entity.Property(static set => set.Status).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static set => set.PublishedAtUtc).HasPrecision(3);
            entity.Property(static set => set.RowVersion).IsRowVersion();
        });

        modelBuilder.Entity<RegulatoryParameterRecord>(entity =>
        {
            entity.ToTable("RegulatoryParameter", static table =>
            {
                // VALUE: a parameter is any JSON value, a number, null or a string too (ISJSON without it accepts only objects and arrays).
                table.HasCheckConstraint("CK_RegulatoryParameter_ValueJson", "ISJSON([ValueJson], VALUE) = 1");
                table.HasCheckConstraint("CK_RegulatoryParameter_Level", "[Level] IN ('F', 'M', 'S', 'I')");
                table.HasCheckConstraint("CK_RegulatoryParameter_ImprovementDirection", "[ImprovementDirection] IS NULL OR [ImprovementDirection] IN ('Lower', 'Higher', 'None')");
                table.HasCheckConstraint("CK_RegulatoryParameter_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                table.HasTrigger("TR_RegulatoryParameter_DraftOnly");
            });
            entity.HasKey(static parameter => parameter.Id);
            entity.Property(static parameter => parameter.Id).ValueGeneratedNever();
            entity.Property(static parameter => parameter.Key).HasMaxLength(96).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static parameter => parameter.ValueJson);
            entity.Property(static parameter => parameter.Level).HasMaxLength(1).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static parameter => parameter.ImprovementDirection).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static parameter => parameter.LegalBasis).HasMaxLength(200);
            entity.Property(static parameter => parameter.SourceRef).HasMaxLength(400);

            // 06: resolve the version in force on a date.
            entity.HasIndex(static parameter => new { parameter.Key, parameter.ValidFrom })
                .HasDatabaseName("IX_RegulatoryParameter_Key_ValidFrom")
                .IncludeProperties(static parameter => new { parameter.ValidTo, parameter.ValueJson, parameter.Level });
            entity.HasIndex(static parameter => new { parameter.ParameterSetId, parameter.Key, parameter.ValidFrom })
                .IsUnique()
                .HasDatabaseName("UQ_RegulatoryParameter_Set_Key_ValidFrom");
            entity.HasOne<RegulatoryParameterSetRecord>().WithMany().HasForeignKey(static parameter => parameter.ParameterSetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StatutoryHolidayRecord>(entity =>
        {
            entity.ToTable("StatutoryHoliday", static table =>
            {
                table.HasCheckConstraint("CK_StatutoryHoliday_Scope", "([Scope] = 'National' AND [StateCode] IS NULL) OR ([Scope] = 'State' AND [StateCode] IS NOT NULL)");
                table.HasCheckConstraint("CK_StatutoryHoliday_StateOnlyForElections", "[StateCode] IS NULL OR [IsElection] = 1");
                table.HasTrigger("TR_StatutoryHoliday_DraftOnly");
            });
            entity.HasKey(static holiday => holiday.Id);
            entity.Property(static holiday => holiday.Id).ValueGeneratedNever();
            entity.Property(static holiday => holiday.Key).HasMaxLength(48).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static holiday => holiday.Scope).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static holiday => holiday.StateCode).HasMaxLength(2).IsUnicode(false).IsFixedLength().UseCollation(BinaryCollation);
            entity.Property(static holiday => holiday.LegalBasis).HasMaxLength(200);

            // 06 says UQ (HolidayDate, Key, StateCode). Across versions it would let a draft that is never published block its days forever (MAJOR of #99),
            // and the version published last already wins for each year, key and state (CatalogSnapshot): unique inside a version. NULL is one value for a
            // unique index in SQL Server, so a national holiday is unique per date and key. Proposed change to 06 in the PR of the block.
            entity.HasIndex(static holiday => new { holiday.ParameterSetId, holiday.HolidayDate, holiday.Key, holiday.StateCode })
                .IsUnique()
                .HasDatabaseName("UQ_StatutoryHoliday_Set_Date_Key_State")
                .HasFilter(null);
            entity.HasOne<RegulatoryParameterSetRecord>().WithMany().HasForeignKey(static holiday => holiday.ParameterSetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuthorityExportTemplateRecord>(entity =>
        {
            entity.ToTable("AuthorityExportTemplate", static table =>
            {
                table.HasCheckConstraint("CK_AuthorityExportTemplate_DefinitionJson", "ISJSON([DefinitionJson]) = 1");
                table.HasCheckConstraint("CK_AuthorityExportTemplate_Status", "[Status] IN ('Draft', 'Published', 'Retired')");
                table.HasCheckConstraint("CK_AuthorityExportTemplate_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                // Declared so that EF saves without OUTPUT, which SQL Server refuses on a table with triggers (db/security/060_platform.sql).
                table.HasTrigger("TR_AuthorityExportTemplate_Lifecycle");
            });
            entity.HasKey(static template => template.Id);
            entity.Property(static template => template.Id).ValueGeneratedNever();
            entity.Property(static template => template.Code).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static template => template.DefinitionJson);
            entity.Property(static template => template.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.HasIndex(static template => new { template.Code, template.Version }).IsUnique().HasDatabaseName("UQ_AuthorityExportTemplate_Code_Version");
            entity.HasOne<RegulatoryParameterSetRecord>().WithMany().HasForeignKey(static template => template.ParameterSetId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    // Binary collation: the codes and keys are compared exactly, as the code does.
    private const string BinaryCollation = "Latin1_General_100_BIN2";
}
