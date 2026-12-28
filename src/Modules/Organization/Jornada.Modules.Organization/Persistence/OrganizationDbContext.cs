using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Organization.Domain.Invitations;
using Jornada.Modules.Organization.Domain.Kiosks;
using Jornada.Modules.Organization.Domain.Network;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Importing;
using Jornada.Modules.Organization.Kiosks;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// The context of the <c>org</c> schema (06 §3.3), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the roles with
/// scope (06 ENT-RoleAssignment) and the structure of the organization of BLK-F1-002: employers, their registrations and work sites (part 2a), the tree
/// of departments and the teams (part 2b), and the workers with their labour relations and adscriptions (part 2d).
/// </summary>
/// <remarks>
/// The context maps <c>geography</c> itself (<see cref="WithGeography"/>), wherever it is created: the hosts, the DbMigrator, <c>dotnet ef</c> and the
/// tests that build its model with a bare <c>UseSqlServer</c> all get the same model.
/// </remarks>
internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(WithGeography(options), tenantContext, unitOfWork)
{
    /// <summary>
    /// The roles that an assignment may name: the catalogue of <c>plat.Role</c> without the derived roles (06), and without the roles of the platform and of
    /// the kiosk, which a tenant never grants (SUPUESTO: a tenant administrator who could assign <c>PlatformAdmin</c> would escalate out of the tenant).
    /// </summary>
    public static IReadOnlyList<Role> AssignableRoles { get; } =
        [.. Roles.All.Where(static role => !role.IsDerived && !role.IsPlatform && role != Roles.KioskDevice)];

    internal DbSet<RoleAssignment> RoleAssignments => Set<RoleAssignment>();

    internal DbSet<Employer> Employers => Set<Employer>();

    internal DbSet<EmployerRegistration> EmployerRegistrations => Set<EmployerRegistration>();

    internal DbSet<WorkSite> WorkSites => Set<WorkSite>();

    internal DbSet<WorkSiteEmployer> WorkSiteEmployers => Set<WorkSiteEmployer>();

    internal DbSet<Department> Departments => Set<Department>();

    internal DbSet<DepartmentClosure> DepartmentClosures => Set<DepartmentClosure>();

    internal DbSet<Team> Teams => Set<Team>();

    internal DbSet<Employee> Employees => Set<Employee>();

    internal DbSet<Employment> Employments => Set<Employment>();

    internal DbSet<EmployeeAssignment> EmployeeAssignments => Set<EmployeeAssignment>();

    internal DbSet<TeamMembership> TeamMemberships => Set<TeamMembership>();

    internal DbSet<ManagerAssignment> ManagerAssignments => Set<ManagerAssignment>();

    internal DbSet<ManagerClosure> ManagerClosures => Set<ManagerClosure>();

    internal DbSet<VerificationRule> VerificationRules => Set<VerificationRule>();

    internal DbSet<PolicyGroup> PolicyGroups => Set<PolicyGroup>();

    internal DbSet<PolicyGroupMembership> PolicyGroupMemberships => Set<PolicyGroupMembership>();

    internal DbSet<PolicyValue> PolicyValues => Set<PolicyValue>();

    internal DbSet<AllowedIpRange> AllowedIpRanges => Set<AllowedIpRange>();

    internal DbSet<Invitation> Invitations => Set<Invitation>();

    internal DbSet<Geofence> Geofences => Set<Geofence>();

    internal DbSet<GeofenceVersion> GeofenceVersions => Set<GeofenceVersion>();

    internal DbSet<Kiosk> Kiosks => Set<Kiosk>();

    internal DbSet<KioskStatus> KioskStatuses => Set<KioskStatus>();

    internal DbSet<KioskPairingCode> KioskPairingCodes => Set<KioskPairingCode>();

    internal DbSet<ImportJob> ImportJobs => Set<ImportJob>();

    internal DbSet<ImportJobRow> ImportJobRows => Set<ImportJobRow>();

    internal DbSet<ImportUpload> ImportUploads => Set<ImportUpload>();

    internal DbSet<ImportReceipt> ImportReceipts => Set<ImportReceipt>();

    internal DbSet<ImportAdmissionCounter> ImportAdmissionCounters => Set<ImportAdmissionCounter>();

    /// <summary>
    /// The options with the <c>geography</c> type of SQL Server (NetTopologySuite, BLK-F1-010 part 10b-1: <c>org.GeofenceVersion.Area</c>). Adding it twice
    /// changes nothing.
    /// </summary>
    internal static DbContextOptions<OrganizationDbContext> WithGeography(DbContextOptions<OrganizationDbContext> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var builder = new DbContextOptionsBuilder<OrganizationDbContext>(options);
        new SqlServerDbContextOptionsBuilder(builder).UseNetTopologySuite();
        return builder.Options;
    }

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(OrganizationModule.Schema);
        modelBuilder.Entity<RoleAssignment>(entity =>
        {
            entity.ToTable("RoleAssignment", static table =>
            {
                table.HasCheckConstraint("CK_RoleAssignment_Role", $"[Role] IN ({Quoted(AssignableRoles.Select(static role => role.Code))})");
                table.HasCheckConstraint("CK_RoleAssignment_ScopeType", $"[ScopeType] IN ({Quoted(Enum.GetNames<AssignmentScope>())})");
                table.HasCheckConstraint(
                    "CK_RoleAssignment_ScopeId",
                    "([ScopeType] IN ('Tenant', 'Self') AND [ScopeId] IS NULL) OR ([ScopeType] NOT IN ('Tenant', 'Self') AND [ScopeId] IS NOT NULL)");
                table.HasCheckConstraint("CK_RoleAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] >= [ValidFrom]");
                table.HasCheckConstraint("CK_RoleAssignment_AuditorEnds", "[Role] <> 'Auditor' OR [ValidTo] IS NOT NULL");
                table.HasCheckConstraint("CK_RoleAssignment_Revoked", "([RevokedAtUtc] IS NULL AND [RevokedByUserId] IS NULL) OR ([RevokedAtUtc] IS NOT NULL AND [RevokedByUserId] IS NOT NULL)");
            });
            entity.HasKey(static assignment => assignment.Id);

            // Binary collation: the codes are compared exactly, as the code does ('auditor' is not 'Auditor').
            entity.Property(static assignment => assignment.Role).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static assignment => assignment.ScopeType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static assignment => assignment.RowVersion).IsRowVersion();
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.UserId })
                .IncludeProperties(static assignment => new { assignment.Role, assignment.ScopeType, assignment.ScopeId, assignment.ValidFrom, assignment.ValidTo });
        });

        ConfigureStructure(modelBuilder);
        ConfigureEmployees(modelBuilder);
        ConfigureTeamMembers(modelBuilder);
        ConfigureManagers(modelBuilder);
        ConfigurePolicies(modelBuilder);
        ConfigureNetwork(modelBuilder);
        ConfigureInvitations(modelBuilder);
        ConfigureGeofences(modelBuilder);
        ConfigureKiosks(modelBuilder);
        ConfigureImports(modelBuilder);
    }

    /// <summary>Employers, their registrations with the IMSS, work sites and the employers of each work site (06 §3.3 and the DDL of §10.1).</summary>
    private static void ConfigureStructure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Employer>(entity =>
        {
            entity.ToTable("Employer", static table =>
            {
                table.HasCheckConstraint("CK_Employer_PersonType", "[PersonType] IN ('Moral', 'Physical')");

                // 06 §10.1: three letters (moral) or four (physical), the date of constitution or birth, and the homoclave. Binary collation: the letters
                // are upper case, as the validator requires.
                table.HasCheckConstraint(
                    "CK_Employer_Rfc",
                    "([PersonType] = 'Moral' AND [Rfc] LIKE '[A-ZÑ&][A-ZÑ&][A-ZÑ&][0-9][0-9][0-9][0-9][0-9][0-9][A-Z0-9][A-Z0-9][A-Z0-9]') "
                    + "OR ([PersonType] = 'Physical' AND [Rfc] LIKE '[A-ZÑ&][A-ZÑ&][A-ZÑ&][A-ZÑ&][0-9][0-9][0-9][0-9][0-9][0-9][A-Z0-9][A-Z0-9][A-Z0-9]')");
                table.HasCheckConstraint("CK_Employer_Jurisdiction", "[Jurisdiction] IN ('Federal', 'Local')");
                table.HasCheckConstraint("CK_Employer_Status", "[Status] IN ('Active', 'Inactive')");
                table.HasCheckConstraint("CK_Employer_FiscalAddressJson", "ISJSON([FiscalAddressJson]) = 1");
            });
            entity.HasKey(static employer => employer.Id);
            entity.Property(static employer => employer.LegalName).HasMaxLength(254);
            entity.Property(static employer => employer.Rfc).HasMaxLength(13).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static employer => employer.PersonType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static employer => employer.TaxRegime).HasMaxLength(8).IsUnicode(false);
            entity.Property(static employer => employer.FiscalAddressJson).IsRequired();
            entity.Property(static employer => employer.LegalRepresentativeName).HasMaxLength(200);
            entity.Property(static employer => employer.LogoBlobPath).HasMaxLength(200).IsUnicode(false);
            entity.Property(static employer => employer.CompanySizeBand).HasMaxLength(16).IsUnicode(false);
            entity.Property(static employer => employer.ScianCode).HasMaxLength(8).IsUnicode(false);
            entity.Property(static employer => employer.Jurisdiction).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static employer => employer.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static employer => employer.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static employer => employer.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static employer => employer.RowVersion).IsRowVersion();
            entity.HasIndex(static employer => new { employer.TenantId, employer.Rfc }).IsUnique().HasDatabaseName("UQ_Employer_TenantId_Rfc");
        });

        modelBuilder.Entity<EmployerRegistration>(entity =>
        {
            entity.ToTable("EmployerRegistration", static table =>
            {
                table.HasCheckConstraint("CK_EmployerRegistration_Status", "[Status] IN ('Active', 'Inactive')");
                table.HasCheckConstraint("CK_EmployerRegistration_Number", "[RegistrationNumber] LIKE '[A-Z0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'");
            });
            entity.HasKey(static registration => registration.Id);
            entity.Property(static registration => registration.RegistrationNumber).HasMaxLength(11).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static registration => registration.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static registration => registration.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static registration => registration.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static registration => registration.RowVersion).IsRowVersion();
            entity.HasOne<Employer>().WithMany().HasForeignKey(static registration => registration.EmployerId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_EmployerRegistration_Employer");
            entity.HasOne<WorkSite>().WithMany().HasForeignKey(static registration => registration.WorkSiteId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_EmployerRegistration_WorkSite");
            entity.HasIndex(static registration => new { registration.TenantId, registration.RegistrationNumber }).IsUnique()
                .HasDatabaseName("UQ_EmployerRegistration_TenantId_RegistrationNumber");
            entity.HasIndex(static registration => new { registration.TenantId, registration.EmployerId });
        });

        modelBuilder.Entity<WorkSite>(entity =>
        {
            entity.ToTable("WorkSite", static table =>
            {
                table.HasCheckConstraint("CK_WorkSite_Kind", "[Kind] IN ('Office', 'Plant', 'Store', 'Warehouse', 'Site', 'Other')");
                table.HasCheckConstraint("CK_WorkSite_Status", "[Status] IN ('Active', 'Inactive')");

                // 06 §10.1: the approximate territory of Mexico.
                table.HasCheckConstraint(
                    "CK_WorkSite_Coords",
                    "([Latitude] IS NULL AND [Longitude] IS NULL) OR ([Latitude] BETWEEN 14.0 AND 33.0 AND [Longitude] BETWEEN -119.0 AND -86.0)");
                table.HasCheckConstraint("CK_WorkSite_AddressJson", "ISJSON([AddressJson]) = 1");
            });
            entity.HasKey(static site => site.Id);
            entity.Property(static site => site.Code).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static site => site.Name).HasMaxLength(200);
            entity.Property(static site => site.Kind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static site => site.AddressJson).IsRequired();
            entity.Property(static site => site.MunicipalityCode).HasMaxLength(5).IsUnicode(false).IsFixedLength();
            entity.Property(static site => site.Latitude).HasPrecision(9, 6);
            entity.Property(static site => site.Longitude).HasPrecision(9, 6);
            entity.Property(static site => site.TimeZone).HasMaxLength(64).IsUnicode(false);
            entity.Property(static site => site.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static site => site.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static site => site.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static site => site.RowVersion).IsRowVersion();
            entity.HasIndex(static site => new { site.TenantId, site.Code }).IsUnique().HasDatabaseName("UQ_WorkSite_TenantId_Code");
        });

        modelBuilder.Entity<WorkSiteEmployer>(entity =>
        {
            entity.ToTable("WorkSiteEmployer", static table =>
                table.HasCheckConstraint("CK_WorkSiteEmployer_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]"));
            entity.HasKey(static link => new { link.TenantId, link.WorkSiteId, link.EmployerId });
            entity.HasOne<WorkSite>().WithMany().HasForeignKey(static link => link.WorkSiteId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_WorkSiteEmployer_WorkSite");
            entity.HasOne<Employer>().WithMany().HasForeignKey(static link => link.EmployerId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_WorkSiteEmployer_Employer");
            entity.HasIndex(static link => new { link.TenantId, link.EmployerId });
        });

        modelBuilder.Entity<Department>(entity =>
        {
            entity.ToTable("Department", static table => table.HasCheckConstraint("CK_Department_Status", "[Status] IN ('Active', 'Inactive')"));
            entity.HasKey(static department => department.Id);
            entity.Property(static department => department.Code).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static department => department.Name).HasMaxLength(200);
            entity.Property(static department => department.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static department => department.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static department => department.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static department => department.RowVersion).IsRowVersion();
            entity.HasOne<Department>().WithMany().HasForeignKey(static department => department.ParentId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Department_Parent");
            entity.HasIndex(static department => new { department.TenantId, department.Code }).IsUnique().HasDatabaseName("UQ_Department_TenantId_Code");
        });

        modelBuilder.Entity<DepartmentClosure>(entity =>
        {
            // 06: depth 10 at most (RF-ADM-005 recommends 6; the database keeps the hard limit).
            entity.ToTable("DepartmentClosure", static table =>
                table.HasCheckConstraint("CK_DepartmentClosure_Depth", $"[Depth] BETWEEN 0 AND {DepartmentTreeMaxDepth}"));
            entity.HasKey(static row => new { row.TenantId, row.AncestorId, row.DescendantId });
            entity.HasOne<Department>().WithMany().HasForeignKey(static row => row.AncestorId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_DepartmentClosure_Ancestor");
            entity.HasOne<Department>().WithMany().HasForeignKey(static row => row.DescendantId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_DepartmentClosure_Descendant");

            // The ancestors of a node (its scope and its path), as the primary key gives its descendants.
            entity.HasIndex(static row => new { row.TenantId, row.DescendantId }).IncludeProperties(static row => new { row.Depth });
        });

        modelBuilder.Entity<Team>(entity =>
        {
            entity.ToTable("Team", static table => table.HasCheckConstraint("CK_Team_Status", "[Status] IN ('Active', 'Inactive')"));
            entity.HasKey(static team => team.Id);
            entity.Property(static team => team.Name).HasMaxLength(200);
            entity.Property(static team => team.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static team => team.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static team => team.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static team => team.RowVersion).IsRowVersion();
        });
    }

    /// <summary>
    /// The members of the teams with their validity (06 ENT-Team, D38) and the leader of a team. They need the workers, so they live apart from the tree.
    /// </summary>
    private static void ConfigureTeamMembers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Team>()
            .HasOne<Employee>().WithMany().HasForeignKey(static team => team.LeaderEmployeeId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Team_Leader");

        modelBuilder.Entity<TeamMembership>(entity =>
        {
            entity.ToTable("TeamMembership", static table =>
                table.HasCheckConstraint("CK_TeamMembership_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]"));
            entity.HasKey(static membership => new { membership.TenantId, membership.TeamId, membership.EmployeeId, membership.ValidFrom });
            entity.Property(static membership => membership.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static membership => membership.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static membership => membership.RowVersion).IsRowVersion();
            entity.HasOne<Team>().WithMany().HasForeignKey(static membership => membership.TeamId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_TeamMembership_Team");
            entity.HasOne<Employee>().WithMany().HasForeignKey(static membership => membership.EmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_TeamMembership_Employee");

            // The teams of a worker at a date (06; the bridge of the reports, 04 §2.5); and at most one open row of a pair, which the overlap check
            // of the command relies on.
            entity.HasIndex(static membership => new { membership.TenantId, membership.EmployeeId, membership.ValidFrom })
                .IncludeProperties(static membership => new { membership.TeamId, membership.ValidTo })
                .HasDatabaseName("IX_TeamMembership_TenantId_EmployeeId_ValidFrom");
            entity.HasIndex(static membership => new { membership.TenantId, membership.TeamId, membership.EmployeeId }).IsUnique().HasFilter("[ValidTo] IS NULL")
                .HasDatabaseName("UQ_TeamMembership_TenantId_TeamId_EmployeeId_Open");
        });
    }

    /// <summary>
    /// The direct managers with their validity (06 ENT-ManagerAssignment, O-5, D38) and the closure of the open ones. The overlap of two validities
    /// and the cycles are the job of the command, under the lock of the worker and of the tree (06 §1.4); the database keeps what it can hold.
    /// </summary>
    private static void ConfigureManagers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ManagerAssignment>(entity =>
        {
            entity.ToTable("ManagerAssignment", static table =>
            {
                table.HasCheckConstraint("CK_ManagerAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                table.HasCheckConstraint("CK_ManagerAssignment_NotSelf", "[EmployeeId] <> [ManagerEmployeeId]");
            });
            entity.HasKey(static assignment => assignment.Id);
            entity.Property(static assignment => assignment.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static assignment => assignment.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static assignment => assignment.RowVersion).IsRowVersion();
            entity.HasOne<Employee>().WithMany().HasForeignKey(static assignment => assignment.EmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_ManagerAssignment_Employee");
            entity.HasOne<Employee>().WithMany().HasForeignKey(static assignment => assignment.ManagerEmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_ManagerAssignment_Manager");

            // The manager of a worker at a date (RN-200: the route of a request); two rows of a worker never start the same day, and at most one is
            // open (06: the filtered UQ, the second barrier of the check of the command).
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.EmployeeId, assignment.ValidFrom }).IsUnique()
                .IncludeProperties(static assignment => new { assignment.ManagerEmployeeId, assignment.ValidTo })
                .HasDatabaseName("UQ_ManagerAssignment_TenantId_EmployeeId_ValidFrom");
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.EmployeeId }).IsUnique().HasFilter("[ValidTo] IS NULL")
                .HasDatabaseName("UQ_ManagerAssignment_TenantId_EmployeeId_Open");

            // The reports of a manager: the termination of a manager ends them, and the history of a manager reads them.
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.ManagerEmployeeId, assignment.ValidFrom })
                .IncludeProperties(static assignment => new { assignment.EmployeeId, assignment.ValidTo })
                .HasDatabaseName("IX_ManagerAssignment_TenantId_ManagerEmployeeId_ValidFrom");
        });

        modelBuilder.Entity<ManagerClosure>(entity =>
        {
            entity.ToTable("ManagerClosure", static table => table.HasCheckConstraint("CK_ManagerClosure_Depth", "[Depth] >= 1"));
            entity.HasKey(static row => new { row.TenantId, row.AncestorEmployeeId, row.DescendantEmployeeId });
            entity.HasOne<Employee>().WithMany().HasForeignKey(static row => row.AncestorEmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_ManagerClosure_Ancestor");
            entity.HasOne<Employee>().WithMany().HasForeignKey(static row => row.DescendantEmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_ManagerClosure_Descendant");

            // The managers of a worker (06: IX (TenantId, DescendantEmployeeId)), as the primary key gives the reports of a manager.
            entity.HasIndex(static row => new { row.TenantId, row.DescendantEmployeeId }).IncludeProperties(static row => new { row.Depth });
        });
    }

    /// <summary>
    /// The workers (06 ENT-Employee), their labour relations (ENT-Employment) and their adscriptions with validity (ENT-EmployeeAssignment). The
    /// constraints the database can hold live here; the overlap of two validities is the job of the command, under the lock of the worker (06 §1.4).
    /// </summary>
    private static void ConfigureEmployees(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Employee>(entity =>
        {
            entity.ToTable("Employee", static table =>
            {
                // Provenance (06 ENT-ImportJob, Procedencia de los efectos): the trigger that keeps SourceImportJobId immutable comes in a later step, once
                // every writer runs this model (review 8139477909 of #566). Declared now so that EF already saves without OUTPUT, which SQL Server refuses on a
                // table with triggers: a binary of this model works with and without the trigger.
                table.HasTrigger("TR_Employee_SourceImportJobId");
                table.HasCheckConstraint("CK_Employee_DataLifecycleState", "[DataLifecycleState] IN ('Active', 'Blocked', 'Dissociated')");

                // RN-051, D36: the day of 16 only for whom has not turned 16, and then the day of 18 comes after it.
                table.HasCheckConstraint("CK_Employee_MinorDates", "[Age16Date] IS NULL OR ([MajorityDate] IS NOT NULL AND [MajorityDate] > [Age16Date])");

                // RF-ADM-006 CA1: without email nor phone, the kiosk only; with either, not only the kiosk. A dissociated worker keeps neither.
                table.HasCheckConstraint(
                    "CK_Employee_Channel",
                    "[DataLifecycleState] = 'Dissociated' "
                    + "OR ([UsesKioskOnly] = 1 AND [Email] IS NULL AND [Phone] IS NULL) "
                    + "OR ([UsesKioskOnly] = 0 AND ([Email] IS NOT NULL OR [Phone] IS NOT NULL))");

                // A value and its blind index come and go together (06 §6): an index without a value would find a person whose datum no one can read.
                foreach (var column in EncryptedIdentifiers)
                {
                    table.HasCheckConstraint(
                        $"CK_Employee_{column}Pair",
                        $"([{column}Cipher] IS NULL AND [{column}BlindIndex] IS NULL) OR ([{column}Cipher] IS NOT NULL AND [{column}BlindIndex] IS NOT NULL)");
                }
            });
            entity.HasKey(static employee => employee.Id);
            entity.Property(static employee => employee.GivenNames).HasMaxLength(PersonNameMaxLength);
            entity.Property(static employee => employee.FamilyName).HasMaxLength(PersonNameMaxLength);
            entity.Property(static employee => employee.SecondFamilyName).HasMaxLength(PersonNameMaxLength);
            entity.Property(static employee => employee.DisplayName).HasMaxLength(PersonNameMaxLength);
            entity.Property(static employee => employee.Email).HasMaxLength(254);
            entity.Property(static employee => employee.Phone).HasMaxLength(16).IsUnicode(false);
            entity.Property(static employee => employee.CurpCipher).HasMaxLength(CipherMaxLength);
            entity.Property(static employee => employee.RfcCipher).HasMaxLength(CipherMaxLength);
            entity.Property(static employee => employee.NssCipher).HasMaxLength(CipherMaxLength);
            entity.Property(static employee => employee.CurpBlindIndex).HasMaxLength(BlindIndexLength).IsFixedLength();
            entity.Property(static employee => employee.RfcBlindIndex).HasMaxLength(BlindIndexLength).IsFixedLength();
            entity.Property(static employee => employee.NssBlindIndex).HasMaxLength(BlindIndexLength).IsFixedLength();
            entity.Property(static employee => employee.DataLifecycleState).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static employee => employee.BlockedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static employee => employee.DissociatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static employee => employee.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static employee => employee.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static employee => employee.RowVersion).IsRowVersion();

            // The search of human resources by name, and one person per CURP in the tenant (a rehire is a new relation of the same worker, RF-ADM-015).
            entity.HasIndex(static employee => new { employee.TenantId, employee.FamilyName, employee.GivenNames });
            entity.HasIndex(static employee => new { employee.TenantId, employee.CurpBlindIndex }).IsUnique().HasFilter("[CurpBlindIndex] IS NOT NULL")
                .HasDatabaseName("UQ_Employee_TenantId_CurpBlindIndex");

            // The rows an import created (06 ENT-ImportJob, Procedencia de los efectos): its zero-effects proof and its reconciliation.
            entity.HasIndex(static employee => new { employee.TenantId, employee.SourceImportJobId }).HasFilter("[SourceImportJobId] IS NOT NULL");
        });

        modelBuilder.Entity<Employment>(entity =>
        {
            entity.ToTable("Employment", static table =>
            {
                // Provenance (06 ENT-ImportJob, Procedencia de los efectos): the trigger that keeps SourceImportJobId immutable comes in a later step, once
                // every writer runs this model (review 8139477909 of #566). Declared now so that EF already saves without OUTPUT, which SQL Server refuses on a
                // table with triggers: a binary of this model works with and without the trigger.
                table.HasTrigger("TR_Employment_SourceImportJobId");
                table.HasCheckConstraint("CK_Employment_Termination", "[TerminationDate] IS NULL OR [TerminationDate] >= [HireDate]");
                table.HasCheckConstraint("CK_Employment_PayPeriodFrequency", "[PayPeriodFrequency] IN ('Weekly', 'Biweekly14', 'Semimonthly', 'Monthly')");

                // A closed relation says why, an open one has no reason (RF-ADM-015): a reason of the catalog or the one of a transfer (O-1). The
                // reason is NOT NULL in its own term: NULL IN (...) is UNKNOWN, and a CHECK refuses only FALSE.
                table.HasCheckConstraint(
                    "CK_Employment_TerminationReason",
                    "([TerminationDate] IS NULL AND [TerminationReasonCode] IS NULL) OR ([TerminationDate] IS NOT NULL AND [TerminationReasonCode] IS NOT NULL AND "
                    + "[TerminationReasonCode] IN "
                    + $"({Quoted([.. EmployeeVocabulary.TerminationReasons, EmployeeVocabulary.EmployerTransfer])}))");
            });
            entity.HasKey(static employment => employment.Id);
            entity.Property(static employment => employment.EmployeeNumber).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static employment => employment.TerminationReasonCode).HasMaxLength(32).IsUnicode(false);
            entity.Property(static employment => employment.PayPeriodFrequency).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static employment => employment.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static employment => employment.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static employment => employment.RowVersion).IsRowVersion();
            entity.HasOne<Employee>().WithMany().HasForeignKey(static employment => employment.EmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Employment_Employee");
            entity.HasOne<Employer>().WithMany().HasForeignKey(static employment => employment.EmployerId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Employment_Employer");

            // RF-ADM-006 CA2: one number per employer among the relations in force; and one relation in force per worker (O-1), which the command also checks.
            entity.HasIndex(static employment => new { employment.TenantId, employment.EmployerId, employment.EmployeeNumber }).IsUnique()
                .HasFilter("[TerminationDate] IS NULL").HasDatabaseName("UQ_Employment_TenantId_EmployerId_EmployeeNumber");
            entity.HasIndex(static employment => new { employment.TenantId, employment.EmployeeId }).IsUnique()
                .HasFilter("[TerminationDate] IS NULL").HasDatabaseName("UQ_Employment_TenantId_EmployeeId_Open");
            entity.HasIndex(static employment => new { employment.TenantId, employment.EmployeeId, employment.HireDate });
            entity.HasIndex(static employment => new { employment.TenantId, employment.SourceImportJobId }).HasFilter("[SourceImportJobId] IS NOT NULL");
        });

        modelBuilder.Entity<EmployeeAssignment>(entity =>
        {
            entity.ToTable("EmployeeAssignment", static table =>
            {
                // Provenance (06 ENT-ImportJob, Procedencia de los efectos): the trigger that keeps SourceImportJobId immutable comes in a later step, once
                // every writer runs this model (review 8139477909 of #566). Declared now so that EF already saves without OUTPUT, which SQL Server refuses on a
                // table with triggers: a binary of this model works with and without the trigger.
                table.HasTrigger("TR_EmployeeAssignment_SourceImportJobId");
                table.HasCheckConstraint("CK_EmployeeAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
            });
            entity.HasKey(static assignment => assignment.Id);
            entity.Property(static assignment => assignment.Position).HasMaxLength(PositionMaxLength);
            entity.Property(static assignment => assignment.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static assignment => assignment.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static assignment => assignment.RowVersion).IsRowVersion();
            entity.HasOne<Employee>().WithMany().HasForeignKey(static assignment => assignment.EmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_EmployeeAssignment_Employee");
            entity.HasOne<WorkSite>().WithMany().HasForeignKey(static assignment => assignment.WorkSiteId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_EmployeeAssignment_WorkSite");
            entity.HasOne<Department>().WithMany().HasForeignKey(static assignment => assignment.DepartmentId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_EmployeeAssignment_Department");

            // The context of a punch and the dimensions of the reports "in force at a date" (06); two rows of a worker never start the same day, and at
            // most one is open.
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.EmployeeId, assignment.ValidFrom }).IsUnique()
                .IncludeProperties(static assignment => new { assignment.ValidTo, assignment.WorkSiteId, assignment.DepartmentId })
                .HasDatabaseName("UQ_EmployeeAssignment_TenantId_EmployeeId_ValidFrom");
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.EmployeeId }).IsUnique().HasFilter("[ValidTo] IS NULL")
                .HasDatabaseName("UQ_EmployeeAssignment_TenantId_EmployeeId_Open");

            // The export of a work site (RF-AUT-001 CA1).
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.WorkSiteId, assignment.ValidFrom });
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.SourceImportJobId }).HasFilter("[SourceImportJobId] IS NOT NULL");
        });
    }

    /// <summary>The names of a person (06 ENT-Employee: <c>nvarchar(100)</c>).</summary>
    public const int PersonNameMaxLength = 100;

    /// <summary>The position of an adscription (06 ENT-EmployeeAssignment: <c>nvarchar(120)</c>).</summary>
    public const int PositionMaxLength = 120;

    /// <summary>An encrypted value of 06 §6 (<c>varbinary(128)</c>): 5 bytes of header, 12 of nonce, the text and 16 of tag.</summary>
    public const int CipherMaxLength = 128;

    /// <summary>A blind index: an HMAC-SHA256 (<c>binary(32)</c>).</summary>
    public const int BlindIndexLength = 32;

    // The official identifiers of a worker, each in a pair of columns: {name}Cipher and {name}BlindIndex (06 §6).
    private static readonly string[] EncryptedIdentifiers = ["Curp", "Rfc", "Nss"];

    /// <summary>The most levels between a department and its root (06: <c>CK</c> of the depth of <c>DepartmentClosure</c>).</summary>
    public const int DepartmentTreeMaxDepth = 10;

    /// <summary>The highest priority of a group of policies (<c>SUPUESTO</c> of BLK-F1-005 part 5c: 06 gives an <c>int</c> without a range).</summary>
    public const int PolicyGroupMaxPriority = 1000;

    /// <summary>The reason of a change of a value of a policy (06 ENT-PolicyValue: <c>nvarchar(400)</c>).</summary>
    public const int PolicyValueReasonMaxLength = 400;

    private const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>
    /// The rules of verification (06 ENT-VerificationRule). <c>SUPUESTO</c> (BLK-F1-005 part 5b): one row per rule whose version goes up with each change, so
    /// <c>Verification.rule_id</c> keeps naming it; the name is unique in the tenant (stricter than the <c>(TenantId, Name, Version)</c> of 06, which a single
    /// row per rule makes the same).
    /// </summary>
    private static void ConfigurePolicies(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VerificationRule>(entity =>
        {
            entity.ToTable("VerificationRule", static table =>
            {
                table.HasCheckConstraint("CK_VerificationRule_FailureAction", "[FailureAction] = 'Flag'");
                table.HasCheckConstraint("CK_VerificationRule_Status", "[Status] IN ('Active', 'Inactive')");
                table.HasCheckConstraint("CK_VerificationRule_Version", "[Version] >= 1");
                table.HasCheckConstraint("CK_VerificationRule_ExpressionJson", "ISJSON([ExpressionJson]) = 1");
            });
            entity.HasKey(static rule => rule.Id);
            entity.Property(static rule => rule.Name).HasMaxLength(100);
            entity.Property(static rule => rule.ExpressionJson).IsRequired();
            entity.Property(static rule => rule.FailureAction).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static rule => rule.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static rule => rule.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static rule => rule.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static rule => rule.RowVersion).IsRowVersion();
            entity.HasIndex(static rule => new { rule.TenantId, rule.Name }).IsUnique().HasDatabaseName("UQ_VerificationRule_TenantId_Name");
        });

        // The groups of policies (06 ENT-PolicyGroup). SUPUESTO (part 5c): only the Manual membership, without RuleJson, which arrives with Rule; the
        // name is unique in the tenant, as the names of the rules; the priority goes from 0 to the maximum of the API.
        modelBuilder.Entity<PolicyGroup>(entity =>
        {
            entity.ToTable("PolicyGroup", static table =>
            {
                table.HasCheckConstraint("CK_PolicyGroup_MembershipMode", "[MembershipMode] = 'Manual'");
                table.HasCheckConstraint("CK_PolicyGroup_Status", "[Status] IN ('Active', 'Inactive')");
                table.HasCheckConstraint("CK_PolicyGroup_Priority", $"[Priority] BETWEEN 0 AND {PolicyGroupMaxPriority}");
            });
            entity.HasKey(static group => group.Id);
            entity.Property(static group => group.Name).HasMaxLength(200);
            entity.Property(static group => group.MembershipMode).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Manual");
            entity.Property(static group => group.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static group => group.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static group => group.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static group => group.RowVersion).IsRowVersion();
            entity.HasIndex(static group => new { group.TenantId, group.Name }).IsUnique().HasDatabaseName("UQ_PolicyGroup_TenantId_Name");
        });

        // The members of a group, like those of a team: the groups of a worker at a date (06, and the bridge of the reports, 04 §2.5); and at most one open
        // row of a pair, which the overlap check of the command relies on.
        modelBuilder.Entity<PolicyGroupMembership>(entity =>
        {
            entity.ToTable("PolicyGroupMembership", static table =>
            {
                table.HasCheckConstraint("CK_PolicyGroupMembership_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                table.HasCheckConstraint("CK_PolicyGroupMembership_Source", "[Source] = 'Manual'");
            });
            entity.HasKey(static membership => new { membership.TenantId, membership.PolicyGroupId, membership.EmployeeId, membership.ValidFrom });
            entity.Property(static membership => membership.Source).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Manual");
            entity.Property(static membership => membership.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static membership => membership.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static membership => membership.RowVersion).IsRowVersion();
            entity.HasOne<PolicyGroup>().WithMany().HasForeignKey(static membership => membership.PolicyGroupId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_PolicyGroupMembership_PolicyGroup");
            entity.HasOne<Employee>().WithMany().HasForeignKey(static membership => membership.EmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_PolicyGroupMembership_Employee");
            entity.HasIndex(static membership => new { membership.TenantId, membership.EmployeeId, membership.ValidFrom })
                .IncludeProperties(static membership => new { membership.PolicyGroupId, membership.ValidTo })
                .HasDatabaseName("IX_PolicyGroupMembership_TenantId_EmployeeId_ValidFrom");
            entity.HasIndex(static membership => new { membership.TenantId, membership.PolicyGroupId, membership.EmployeeId }).IsUnique()
                .HasFilter("[ValidTo] IS NULL").HasDatabaseName("UQ_PolicyGroupMembership_TenantId_PolicyGroupId_EmployeeId_Open");
        });

        // The values of the policies (06 ENT-PolicyValue): a series of versions per key, level and target. Only its end changes (ContentImmutable, closed by
        // the next version). The unique key of 06 leads with (TenantId, Policy, Key), so it is also the index of the resolution by key that 06 lists apart
        // (SUPUESTO: one index, not two with the same prefix); and a series has at most one open row, which the command relies on under its lock.
        modelBuilder.Entity<PolicyValue>(entity =>
        {
            entity.ToTable("PolicyValue", static table =>
            {
                table.HasCheckConstraint("CK_PolicyValue_Policy", $"[Policy] IN ({Quoted(Enum.GetNames<PolicyArea>())})");
                table.HasCheckConstraint("CK_PolicyValue_ScopeType", $"[ScopeType] IN ({Quoted(Enum.GetNames<PolicyScopeType>())})");
                table.HasCheckConstraint(
                    "CK_PolicyValue_ScopeId",
                    "([ScopeType] = 'Tenant' AND [ScopeId] IS NULL) OR ([ScopeType] <> 'Tenant' AND [ScopeId] IS NOT NULL)");
                table.HasCheckConstraint("CK_PolicyValue_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                table.HasCheckConstraint("CK_PolicyValue_ValueJson", "ISJSON([ValueJson], VALUE) = 1");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_PolicyValue_ContentImmutable");
            });
            entity.HasKey(static value => value.Id);

            // Binary collation: the policies, keys and levels are compared exactly, as the catalogue does.
            entity.Property(static value => value.Policy).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static value => value.Key).HasMaxLength(96).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static value => value.ScopeType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static value => value.ValueJson).IsRequired();
            entity.Property(static value => value.ChangeReason).HasMaxLength(PolicyValueReasonMaxLength);
            entity.Property(static value => value.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static value => value.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static value => value.RowVersion).IsRowVersion();
            entity.HasIndex(static value => new { value.TenantId, value.Policy, value.Key, value.ScopeType, value.ScopeId, value.ValidFrom }).IsUnique()
                .IncludeProperties(static value => new { value.ValidTo })

                // Without the filter EF adds to a unique index on a nullable column: the values of the whole organization (ScopeId null) are unique too.
                .HasFilter(null)
                .HasDatabaseName("UQ_PolicyValue_TenantId_Policy_Key_ScopeType_ScopeId_ValidFrom");
            entity.HasIndex(static value => new { value.TenantId, value.Policy, value.Key, value.ScopeType, value.ScopeId }).IsUnique()
                .HasFilter("[ValidTo] IS NULL").HasDatabaseName("UQ_PolicyValue_TenantId_Policy_Key_ScopeType_ScopeId_Open");
        });
    }

    /// <summary>
    /// The allowed ranges of a web punch (06 ENT-AllowedIpRange, BLK-F1-007 part 7b). The CHECKs keep each row one network: its level with or without a
    /// work site, its family, its two addresses of 4 or 16 bytes in order, and its period. Without a foreign key to the work site, because the level says
    /// what <c>ScopeId</c> names, as in the values of a policy.
    /// </summary>
    private static void ConfigureNetwork(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AllowedIpRange>(entity =>
        {
            entity.ToTable("AllowedIpRange", static table =>
            {
                table.HasCheckConstraint("CK_AllowedIpRange_ScopeType", $"[ScopeType] IN ({Quoted(Enum.GetNames<IpRangeScope>())})");
                table.HasCheckConstraint(
                    "CK_AllowedIpRange_ScopeId",
                    "([ScopeType] = 'Tenant' AND [ScopeId] IS NULL) OR ([ScopeType] <> 'Tenant' AND [ScopeId] IS NOT NULL)");
                table.HasCheckConstraint("CK_AllowedIpRange_Family", "[Family] IN (4, 6)");
                table.HasCheckConstraint(
                    "CK_AllowedIpRange_Range",
                    "DATALENGTH([RangeStart]) = CASE [Family] WHEN 4 THEN 4 ELSE 16 END AND DATALENGTH([RangeEnd]) = DATALENGTH([RangeStart]) "
                    + "AND [RangeStart] <= [RangeEnd]");
                table.HasCheckConstraint("CK_AllowedIpRange_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                table.HasCheckConstraint("CK_AllowedIpRange_Status", "[Status] IN ('Active', 'Inactive')");
            });
            entity.HasKey(static range => range.Id);
            entity.Property(static range => range.ScopeType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static range => range.Cidr).HasMaxLength(IpRange.MaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static range => range.RangeStart).HasMaxLength(16);
            entity.Property(static range => range.RangeEnd).HasMaxLength(16);
            entity.Property(static range => range.Label).HasMaxLength(100);
            entity.Property(static range => range.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static range => range.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static range => range.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static range => range.RowVersion).IsRowVersion();
            entity.HasIndex(static range => new { range.TenantId, range.ScopeType, range.ScopeId, range.Status })
                .HasDatabaseName("IX_AllowedIpRange_TenantId_ScopeType_ScopeId_Status");
        });
    }

    /// <summary>
    /// The invitations of the workers (06 ENT-Invitation, BLK-F1-009 part 9a). The CHECKs keep each row one invitation: its channel and state, the 7 days
    /// of its code after the sending, the moment of activation only once activated, and the reminders never negative. The code is named without a foreign
    /// key, because it lives in <c>identity</c>.
    /// </summary>
    private static void ConfigureInvitations(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Invitation>(entity =>
        {
            entity.ToTable("Invitation", static table =>
            {
                table.HasCheckConstraint("CK_Invitation_Channel", $"[Channel] IN ({Quoted(Enum.GetNames<ActivationChannel>())})");
                table.HasCheckConstraint("CK_Invitation_Status", $"[Status] IN ({Quoted(Enum.GetNames<InvitationStatus>())})");
                table.HasCheckConstraint("CK_Invitation_Expires", "[ExpiresAtUtc] > [SentAtUtc]");
                table.HasCheckConstraint(
                    "CK_Invitation_Activated",
                    "([Status] = 'Activated' AND [ActivatedAtUtc] IS NOT NULL) OR ([Status] <> 'Activated' AND [ActivatedAtUtc] IS NULL)");
                table.HasCheckConstraint("CK_Invitation_ReminderCount", "[ReminderCount] >= 0");
            });
            entity.HasKey(static invitation => invitation.Id);

            // Binary collation: the values are compared exactly, as the code does ('sent' is not 'Sent').
            entity.Property(static invitation => invitation.Channel).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static invitation => invitation.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static invitation => invitation.SentAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static invitation => invitation.ExpiresAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static invitation => invitation.ActivatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static invitation => invitation.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static invitation => invitation.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static invitation => invitation.RowVersion).IsRowVersion();
            entity.HasOne<Employee>().WithMany().HasForeignKey(static invitation => invitation.EmployeeId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Invitation_Employee");

            // The workers without activating after N days, with the end of their code (06: IX (TenantId, Status, ExpiresAtUtc); RF-ADM-008 CA2).
            entity.HasIndex(static invitation => new { invitation.TenantId, invitation.Status, invitation.ExpiresAtUtc })
                .HasDatabaseName("IX_Invitation_TenantId_Status_ExpiresAtUtc");

            // The invitations of a worker, and at most one open (SUPUESTO: a new sending replaces the open one, and the activation of the worker closes
            // the only one it can be).
            // Two indexes over the same columns, hence named: EF would otherwise take the second for the first.
            entity.HasIndex(static invitation => new { invitation.TenantId, invitation.EmployeeId }, "IX_Invitation_TenantId_EmployeeId");
            entity.HasIndex(static invitation => new { invitation.TenantId, invitation.EmployeeId }, "UQ_Invitation_TenantId_EmployeeId_Sent").IsUnique()
                .HasFilter("[Status] = 'Sent'");

            // A code belongs to one invitation.
            entity.HasIndex(static invitation => new { invitation.TenantId, invitation.ActivationCodeId }, "UQ_Invitation_TenantId_ActivationCodeId").IsUnique();
        });
    }

    /// <summary>The name of a geofence (06 ENT-Geofence: <c>nvarchar(100)</c>).</summary>
    public const int GeofenceNameMaxLength = 100;

    /// <summary>The smallest radius the table admits (06 ENT-GeofenceVersion: <c>CK ≥ 30</c>); the API asks for 50 (RF-VER-002).</summary>
    public const int GeofenceMinRadiusM = 30;

    /// <summary>The SRID of the <c>geography</c> of the geofences: WGS84 (EPSG:4326), the datum of the GPS and of GeoJSON (RFC 7946).</summary>
    public const int Wgs84Srid = 4326;

    /// <summary>
    /// The geofences of a work site and their versions (06 ENT-Geofence, ENT-GeofenceVersion; BLK-F1-010 part 10b-1). The CHECKs keep each version one
    /// shape: a circle with its center and radius and nothing else, or a polygon without them; its GeoJSON a JSON document; its period in order. At most one
    /// version of a geofence is open, and the name is unique among the active geofences of a work site (<c>SUPUESTO</c>, as the codes of the work sites).
    /// The spatial index of <c>Area</c> is written by the migration: EF Core does not model it.
    /// </summary>
    private static void ConfigureGeofences(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Geofence>(entity =>
        {
            entity.ToTable("Geofence", static table => table.HasCheckConstraint("CK_Geofence_Status", "[Status] IN ('Active', 'Inactive')"));
            entity.HasKey(static geofence => geofence.Id);
            entity.Property(static geofence => geofence.Name).HasMaxLength(GeofenceNameMaxLength);
            entity.Property(static geofence => geofence.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue("Active");
            entity.Property(static geofence => geofence.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static geofence => geofence.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static geofence => geofence.RowVersion).IsRowVersion();
            entity.HasOne<WorkSite>().WithMany().HasForeignKey(static geofence => geofence.WorkSiteId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Geofence_WorkSite");

            // The geofences of a work site by name (GET /work-sites/{id}/geofences), and one active name per work site.
            entity.HasIndex(static geofence => new { geofence.TenantId, geofence.WorkSiteId, geofence.Name }, "IX_Geofence_TenantId_WorkSiteId_Name");
            entity.HasIndex(static geofence => new { geofence.TenantId, geofence.WorkSiteId, geofence.Name }, "UQ_Geofence_TenantId_WorkSiteId_Name_Active")
                .IsUnique().HasFilter("[Status] = 'Active'");
        });

        modelBuilder.Entity<GeofenceVersion>(entity =>
        {
            entity.ToTable("GeofenceVersion", static table =>
            {
                table.HasCheckConstraint("CK_GeofenceVersion_Shape", "[Shape] IN ('Circle', 'Polygon')");
                table.HasCheckConstraint(
                    "CK_GeofenceVersion_Circle",
                    "([Shape] = 'Circle' AND [CenterLatitude] IS NOT NULL AND [CenterLongitude] IS NOT NULL AND [RadiusM] IS NOT NULL) "
                    + "OR ([Shape] = 'Polygon' AND [CenterLatitude] IS NULL AND [CenterLongitude] IS NULL AND [RadiusM] IS NULL)");
                table.HasCheckConstraint("CK_GeofenceVersion_RadiusM", $"[RadiusM] IS NULL OR [RadiusM] >= {GeofenceMinRadiusM}");
                table.HasCheckConstraint(
                    "CK_GeofenceVersion_Center",
                    "[CenterLatitude] IS NULL OR ([CenterLatitude] BETWEEN -90 AND 90 AND [CenterLongitude] BETWEEN -180 AND 180)");
                table.HasCheckConstraint("CK_GeofenceVersion_GeoJson", "ISJSON([GeoJson], OBJECT) = 1");
                table.HasCheckConstraint("CK_GeofenceVersion_Validity", "[ValidToUtc] IS NULL OR [ValidToUtc] >= [ValidFromUtc]");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_GeofenceVersion_ContentImmutable");
            });
            entity.HasKey(static version => version.Id);
            entity.Property(static version => version.Shape).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static version => version.CenterLatitude).HasPrecision(9, 6);
            entity.Property(static version => version.CenterLongitude).HasPrecision(9, 6);
            entity.Property(static version => version.Area).HasColumnType("geography");
            entity.Property(static version => version.GeoJson).IsRequired();
            entity.Property(static version => version.ValidFromUtc).HasColumnType("datetime2(3)");
            entity.Property(static version => version.ValidToUtc).HasColumnType("datetime2(3)");
            entity.Property(static version => version.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.HasOne<Geofence>().WithMany().HasForeignKey(static version => version.GeofenceId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_GeofenceVersion_Geofence");

            // 06: IX (TenantId, GeofenceId, ValidFromUtc), the history of a geofence and the version in force at a moment; and one open version.
            entity.HasIndex(static version => new { version.TenantId, version.GeofenceId, version.ValidFromUtc })
                .IncludeProperties(static version => new { version.ValidToUtc })
                .HasDatabaseName("IX_GeofenceVersion_TenantId_GeofenceId_ValidFromUtc");
            entity.HasIndex(static version => new { version.TenantId, version.GeofenceId }).IsUnique().HasFilter("[ValidToUtc] IS NULL")
                .HasDatabaseName("UQ_GeofenceVersion_TenantId_GeofenceId_Open");
        });
    }

    /// <summary>The name of a kiosk (06 ENT-Kiosk: <c>nvarchar(100)</c>).</summary>
    public const int KioskNameMaxLength = 100;

    /// <summary>The public key of a kiosk as a JWK (06 ENT-Kiosk: <c>nvarchar(1000)</c>).</summary>
    public const int KioskPublicKeyJwkMaxLength = 1000;

    /// <summary>The reason of the revocation of a kiosk (06 ENT-Kiosk: <c>nvarchar(200)</c>).</summary>
    public const int KioskRevokedReasonMaxLength = 200;

    /// <summary>A SHA-256 (06: <c>binary(32)</c>): the thumbprint of the key of a kiosk and the hash of a pairing code.</summary>
    public const int Sha256Length = 32;

    // What the pairing writes on a kiosk, all at once (ADR-006: "generado por el servidor al emparejar"; 05 §7.4): before it, none; after it, all.
    private static readonly string[] KioskPairingColumns =
        ["PairedAtUtc", "PublicKeyJwk", "PublicKeyThumbprint", "KeyStorage", "QrSecretCipher", "QrSecretVersion", "QrSecretRotatedAtUtc", "OidcClientId"];

    /// <summary>
    /// The kiosks of the work sites, their heartbeat and their pairing codes (06 ENT-Kiosk, ENT-KioskStatus, ENT-KioskPairingCode; BLK-F1-024 part 24b).
    /// The CHECKs keep each kiosk one: its words from <see cref="KioskVocabulary"/>, its short code 4 symbols of Crockford's base32 unique in the tenant, its
    /// step from 15 to 120 seconds (the bounds of <see cref="RotatingQrKiosk"/>), what the pairing writes present all together or not at all, and its status
    /// agreeing with its pairing and revocation. A pairing code lives at most 10 minutes from its creation and is redeemed inside them. The heartbeat and the
    /// codes hang from the kiosk by a key that includes the tenant, so a row of one tenant never names the kiosk of another.
    /// </summary>
    private static void ConfigureKiosks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Kiosk>(entity =>
        {
            entity.ToTable("Kiosk", static table =>
            {
                table.HasCheckConstraint("CK_Kiosk_Mode", $"[Mode] IN ({Quoted(KioskVocabulary.Modes)})");
                table.HasCheckConstraint(
                    "CK_Kiosk_ShortCode",
                    $"DATALENGTH([ShortCode]) = {RotatingQrKiosk.ShortCodeLength} AND [ShortCode] NOT LIKE '%[^{RotatingQrKiosk.Crockford}]%'");
                table.HasCheckConstraint("CK_Kiosk_IdentificationMethods", $"[IdentificationMethods] IN ({Quoted(KioskVocabulary.IdentificationMethodSets)})");
                table.HasCheckConstraint("CK_Kiosk_KeyStorage", $"[KeyStorage] IS NULL OR [KeyStorage] IN ({Quoted(KioskVocabulary.KeyStorages)})");
                table.HasCheckConstraint("CK_Kiosk_PublicKeyJwk", "[PublicKeyJwk] IS NULL OR ISJSON([PublicKeyJwk], OBJECT) = 1");
                table.HasCheckConstraint("CK_Kiosk_QrSecretVersion", "[QrSecretVersion] IS NULL OR [QrSecretVersion] >= 1");
                table.HasCheckConstraint(
                    "CK_Kiosk_QrStepSeconds", $"[QrStepSeconds] BETWEEN {RotatingQrKiosk.MinStepSeconds} AND {RotatingQrKiosk.MaxStepSeconds}");
                table.HasCheckConstraint(
                    "CK_Kiosk_OidcClientId",
                    $"[OidcClientId] IS NULL OR [OidcClientId] = CONCAT('{KioskVocabulary.OidcClientIdPrefix}', LOWER(CONVERT(char(36), [Id])))");
                table.HasCheckConstraint("CK_Kiosk_Status", $"[Status] IN ({Quoted(KioskVocabulary.Statuses)})");
                table.HasCheckConstraint(
                    "CK_Kiosk_Paired",
                    $"({string.Join(" AND ", KioskPairingColumns.Select(static column => $"[{column}] IS NULL"))}) "
                    + $"OR ({string.Join(" AND ", KioskPairingColumns.Select(static column => $"[{column}] IS NOT NULL"))} "
                    + "AND [QrSecretRotatedAtUtc] >= [PairedAtUtc])");

                // A pending kiosk was neither paired nor revoked; an active one was paired and not revoked; a revoked one says when, paired or not. Each
                // status is an implication, so a word outside the list is refused by CK_Kiosk_Status alone.
                table.HasCheckConstraint(
                    "CK_Kiosk_Lifecycle",
                    $"([Status] <> '{KioskVocabulary.Pending}' OR ([PairedAtUtc] IS NULL AND [RevokedAtUtc] IS NULL)) "
                    + $"AND ([Status] <> '{KioskVocabulary.Active}' OR ([PairedAtUtc] IS NOT NULL AND [RevokedAtUtc] IS NULL)) "
                    + $"AND ([Status] <> '{KioskVocabulary.Revoked}' OR [RevokedAtUtc] IS NOT NULL)");
                table.HasCheckConstraint("CK_Kiosk_RevokedReason", "[RevokedReason] IS NULL OR [RevokedAtUtc] IS NOT NULL");
                table.HasCheckConstraint("CK_Kiosk_RevokedAtUtc", "[RevokedAtUtc] IS NULL OR [PairedAtUtc] IS NULL OR [RevokedAtUtc] >= [PairedAtUtc]");
            });
            entity.HasKey(static kiosk => kiosk.Id);

            // The key with the tenant that the heartbeat and the pairing codes refer to.
            entity.HasAlternateKey(static kiosk => new { kiosk.TenantId, kiosk.Id }).HasName("UQ_Kiosk_TenantId_Id");
            entity.Property(static kiosk => kiosk.Name).HasMaxLength(KioskNameMaxLength);

            // Binary collation: the words and codes are compared exactly, as the code does ('rotatingQr' is not 'RotatingQr', 'k7q3' is not 'K7Q3').
            entity.Property(static kiosk => kiosk.Mode).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static kiosk => kiosk.ShortCode).HasMaxLength(6).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static kiosk => kiosk.IdentificationMethods).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static kiosk => kiosk.PublicKeyJwk).HasMaxLength(KioskPublicKeyJwkMaxLength);
            entity.Property(static kiosk => kiosk.PublicKeyThumbprint).HasMaxLength(Sha256Length).IsFixedLength();
            entity.Property(static kiosk => kiosk.KeyStorage).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static kiosk => kiosk.QrSecretCipher).HasMaxLength(KioskSecrets.CipherMaxLength);
            entity.Property(static kiosk => kiosk.QrSecretRotatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static kiosk => kiosk.QrStepSeconds).HasDefaultValue((short)KioskVocabulary.DefaultQrStepSeconds);
            entity.Property(static kiosk => kiosk.OidcClientId).HasMaxLength(100).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static kiosk => kiosk.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue(KioskVocabulary.Pending);
            entity.Property(static kiosk => kiosk.PairedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static kiosk => kiosk.RevokedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static kiosk => kiosk.RevokedReason).HasMaxLength(KioskRevokedReasonMaxLength);
            entity.Property(static kiosk => kiosk.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static kiosk => kiosk.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static kiosk => kiosk.RowVersion).IsRowVersion();
            entity.HasOne<WorkSite>().WithMany().HasForeignKey(static kiosk => kiosk.WorkSiteId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Kiosk_WorkSite");

            // 06: UQ (TenantId, ShortCode), the kiosk a QR names; and the kiosks of a work site (UX-093).
            entity.HasIndex(static kiosk => new { kiosk.TenantId, kiosk.ShortCode }).IsUnique().HasDatabaseName("UQ_Kiosk_TenantId_ShortCode");
            entity.HasIndex(static kiosk => new { kiosk.TenantId, kiosk.WorkSiteId }).HasDatabaseName("IX_Kiosk_TenantId_WorkSiteId");
        });

        modelBuilder.Entity<KioskStatus>(entity =>
        {
            entity.ToTable("KioskStatus", static table =>
            {
                table.HasCheckConstraint("CK_KioskStatus_QueueLength", "[QueueLength] >= 0");
                table.HasCheckConstraint("CK_KioskStatus_BatteryPct", "[BatteryPct] IS NULL OR [BatteryPct] <= 100");
            });

            // 06: PK (TenantId, KioskId), one heartbeat per kiosk, updated in place; no RowVersion on purpose (05 §7.4).
            entity.HasKey(static status => new { status.TenantId, status.KioskId });
            entity.Property(static status => status.LastHeartbeatAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static status => status.AppVersion).HasMaxLength(32).IsUnicode(false);
            entity.Property(static status => status.LastSyncAtUtc).HasColumnType("datetime2(3)");
            entity.HasOne<Kiosk>().WithMany().HasForeignKey(static status => new { status.TenantId, status.KioskId })
                .HasPrincipalKey(static kiosk => new { kiosk.TenantId, kiosk.Id }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_KioskStatus_Kiosk");
        });

        modelBuilder.Entity<KioskPairingCode>(entity =>
        {
            entity.ToTable("KioskPairingCode", static table =>
            {
                // The 10 minutes are held against the creation, which the command writes from the same clock as the expiry (a clock of the database a
                // little behind the one of the application would otherwise shorten them).
                table.HasCheckConstraint(
                    "CK_KioskPairingCode_ExpiresAtUtc",
                    "[ExpiresAtUtc] > [CreatedAtUtc] "
                    + $"AND [ExpiresAtUtc] <= DATEADD(MINUTE, {KioskVocabulary.PairingCodeLifetimeMinutes}, [CreatedAtUtc])");
                table.HasCheckConstraint(
                    "CK_KioskPairingCode_UsedAtUtc", "[UsedAtUtc] IS NULL OR ([UsedAtUtc] >= [CreatedAtUtc] AND [UsedAtUtc] <= [ExpiresAtUtc])");

                // One use (db/security/070_org_kiosk.sql): once written, UsedAtUtc never changes nor goes back to NULL (51006). Declared so that EF saves
                // without OUTPUT, which SQL Server refuses on a table with triggers.
                table.HasTrigger("TR_KioskPairingCode_SingleUse");
            });
            entity.HasKey(static code => code.Id);
            entity.Property(static code => code.CodeHash).HasMaxLength(Sha256Length).IsFixedLength();
            entity.Property(static code => code.ExpiresAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static code => code.UsedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static code => code.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.HasOne<Kiosk>().WithMany().HasForeignKey(static code => new { code.TenantId, code.KioskId })
                .HasPrincipalKey(static kiosk => new { kiosk.TenantId, kiosk.Id }).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_KioskPairingCode_Kiosk");

            // The redemption finds the code by its hash once the tenant of its short code is in SESSION_CONTEXT (06 ENT-KioskPairingCode); the codes of a
            // kiosk, which a new one closes.
            entity.HasIndex(static code => new { code.TenantId, code.CodeHash }).IsUnique().HasDatabaseName("UQ_KioskPairingCode_TenantId_CodeHash");
            entity.HasIndex(static code => new { code.TenantId, code.KioskId }).HasDatabaseName("IX_KioskPairingCode_TenantId_KioskId");
        });
    }

    /// <summary>
    /// The CHECK of a path of the container <c>imports</c>: the prefix of its tenant and then exactly one UUID in lower case, with no further segment, no
    /// ".." and no trailing blank (DATALENGTH, since LIKE on varchar ignores trailing blanks; 05 §4.5 (6), TST-052).
    /// </summary>
    private const string ImportBlobPathCheck =
        "DATALENGTH([BlobPath]) = 73 AND [BlobPath] LIKE LOWER(CONVERT(char(36), [TenantId])) + '/' + "
        + "REPLICATE('[0-9a-f]', 8) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + "
        + "REPLICATE('[0-9a-f]', 12)";

    /// <summary>
    /// The imports (06 ENT-ImportJob: <c>ImportJob</c>, <c>ImportJobRow</c>, the reservation <c>ImportUpload</c>, the receipt <c>ImportReceipt</c> and the
    /// counter <c>ImportAdmissionCounter</c>; D57, BLK-F1-009 part 9f-2a). The whole schema of 06 at once, so the validation (9f-2b) and the confirmation
    /// (9g) add no migration of it. The CHECKs keep each row in its domain: the values of each enumeration (binary collation, case-sensitive), counts never
    /// negative, the path of the blob under the tenant, a completed reservation with its job and only then, and JSON documents in the JSON columns.
    /// </summary>
    private static void ConfigureImports(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ImportJob>(entity =>
        {
            entity.ToTable("ImportJob", static table =>
            {
                // Coverage (06 ENT-ImportJob, Procedencia de los efectos): the trigger that keeps ProvenanceVersion set once comes in a later step, after the
                // barrier of versions (review 8139477909 of #566). Declared now so that EF already saves without OUTPUT.
                table.HasTrigger("TR_ImportJob_ProvenanceVersion");
                table.HasCheckConstraint("CK_ImportJob_Kind", $"[Kind] IN ({Quoted(ImportVocabulary.Kinds)})");
                table.HasCheckConstraint("CK_ImportJob_Status", $"[Status] IN ({Quoted(ImportVocabulary.Statuses)})");
                table.HasCheckConstraint("CK_ImportJob_CommitMode", $"[CommitMode] IS NULL OR [CommitMode] IN ({Quoted(ImportVocabulary.CommitModes)})");
                table.HasCheckConstraint(
                    "CK_ImportJob_Counts", "[TotalRows] >= 0 AND [ValidRows] >= 0 AND [ErrorRows] >= 0 AND [AppliedRows] >= 0 AND [RetakeCount] >= 0 AND [FileCleanupAttempts] >= 0");
                table.HasCheckConstraint("CK_ImportJob_BlobPath", ImportBlobPathCheck);
            });
            entity.HasKey(static job => job.Id);
            entity.Property(static job => job.Kind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.FileSha256).HasMaxLength(Sha256Length).IsFixedLength();
            entity.Property(static job => job.BlobPath).HasMaxLength(ImportBlobPaths.MaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.CommitMode).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.HaltReason).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);

            // 9f-2b-2 (resolution of the owner 8073872451): nullable and bounded, added by an expand compatible with N-1. No CHECK yet: the CHECK of the codes
            // and of "Failed has a code" arrives once no producer of the earlier version remains.
            entity.Property(static job => job.FailureCode).HasMaxLength(ImportFailureCodes.MaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.CommitRequestedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static job => job.HaltedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static job => job.LastProgressAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static job => job.QueuedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static job => job.FileDeletedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static job => job.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static job => job.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static job => job.RowVersion).IsRowVersion();

            // Importing the same file twice does not duplicate (06, RF-ADM-007 CA2): one live or confirmed job per kind and hash; Failed and Expired, which
            // 06 reaches only with zero rows applied, free it.
            entity.HasIndex(static job => new { job.TenantId, job.Kind, job.FileSha256 }, "UQ_ImportJob_TenantId_Kind_FileSha256_Live").IsUnique()
                .HasFilter($"[Status] IN ({Quoted(ImportVocabulary.Live)})");

            // One position per admission in the tenant (06, decision of the owner of 22-dic-2026).
            entity.HasIndex(static job => new { job.TenantId, job.AdmissionSequence }, "UQ_ImportJob_TenantId_AdmissionSequence").IsUnique()
                .HasFilter("[AdmissionSequence] IS NOT NULL");

            // The turn of the tenant between classes (06: IX (TenantId, Status, QueuedAtUtc)).
            entity.HasIndex(static job => new { job.TenantId, job.Status, job.QueuedAtUtc }, "IX_ImportJob_TenantId_Status_QueuedAtUtc");

            // 06 SUPUESTO: the order of take of the confirmations never taken, without walking the closed jobs the UQ of AdmissionSequence keeps.
            entity.HasIndex(static job => new { job.TenantId, job.AdmissionSequence }, "IX_ImportJob_TenantId_AdmissionSequence_NeverTaken")
                .HasFilter("[Status] = 'Committing' AND [HaltedAtUtc] IS NULL AND [AttemptId] IS NULL AND [CommitResumedByUserId] IS NULL");
        });

        modelBuilder.Entity<ImportJobRow>(entity =>
        {
            entity.ToTable("ImportJobRow", static table =>
            {
                table.HasCheckConstraint("CK_ImportJobRow_Status", $"[Status] IN ({Quoted(ImportVocabulary.RowStatuses)})");
                table.HasCheckConstraint("CK_ImportJobRow_RowNumber", "[RowNumber] >= 1");
                table.HasCheckConstraint("CK_ImportJobRow_ErrorsJson", "[ErrorsJson] IS NULL OR ISJSON([ErrorsJson]) = 1");
                table.HasCheckConstraint("CK_ImportJobRow_NormalizedJson", "[NormalizedJson] IS NULL OR ISJSON([NormalizedJson]) = 1");
            });
            entity.HasKey(static row => new { row.TenantId, row.ImportJobId, row.RowNumber });
            entity.Property(static row => row.Status).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static row => row.BusinessKeySha256).HasMaxLength(Sha256Length).IsFixedLength();
            entity.HasOne<ImportJob>().WithMany().HasForeignKey(static row => row.ImportJobId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_ImportJobRow_ImportJob");

            // The conflicts of keys between jobs of the tenant (06: IX (TenantId, BusinessKeySha256) INCLUDE (ImportJobId, Status)).
            entity.HasIndex(static row => new { row.TenantId, row.BusinessKeySha256 }, "IX_ImportJobRow_TenantId_BusinessKeySha256")
                .IncludeProperties(static row => new { row.ImportJobId, row.Status });
        });

        modelBuilder.Entity<ImportUpload>(entity =>
        {
            entity.ToTable("ImportUpload", static table =>
            {
                table.HasCheckConstraint("CK_ImportUpload_Status", $"[Status] IN ({Quoted(ImportVocabulary.UploadStatuses)})");
                table.HasCheckConstraint(
                    "CK_ImportUpload_ImportJobId",
                    "([Status] = 'Completed' AND [ImportJobId] IS NOT NULL) OR ([Status] <> 'Completed' AND [ImportJobId] IS NULL)");
                table.HasCheckConstraint("CK_ImportUpload_Lease", "[LeaseUntilUtc] > [StartedAtUtc]");
                table.HasCheckConstraint("CK_ImportUpload_FileCleanupAttempts", "[FileCleanupAttempts] >= 0");
                table.HasCheckConstraint("CK_ImportUpload_BlobPath", ImportBlobPathCheck);
            });
            entity.HasKey(static upload => upload.Id);
            entity.Property(static upload => upload.BlobPath).HasMaxLength(ImportBlobPaths.MaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static upload => upload.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static upload => upload.StartedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static upload => upload.LeaseUntilUtc).HasColumnType("datetime2(3)");
            entity.Property(static upload => upload.FileDeletedAtUtc).HasColumnType("datetime2(3)");
            entity.HasOne<ImportJob>().WithMany().HasForeignKey(static upload => upload.ImportJobId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_ImportUpload_ImportJob");

            // SUPUESTO: the limits of the policy imports (07 §1.7) count the reservations of the tenant by state and lease, and by start in the last hour.
            entity.HasIndex(static upload => new { upload.TenantId, upload.Status, upload.LeaseUntilUtc }, "IX_ImportUpload_TenantId_Status_LeaseUntilUtc");
            entity.HasIndex(static upload => new { upload.TenantId, upload.StartedAtUtc }, "IX_ImportUpload_TenantId_StartedAtUtc");
            entity.HasIndex(static upload => new { upload.TenantId, upload.ImportJobId }, "IX_ImportUpload_TenantId_ImportJobId");
        });

        modelBuilder.Entity<ImportReceipt>(entity =>
        {
            entity.ToTable("ImportReceipt", static table =>
            {
                table.HasCheckConstraint("CK_ImportReceipt_Kind", $"[Kind] IN ({Quoted(ImportVocabulary.Kinds)})");
                table.HasCheckConstraint("CK_ImportReceipt_CommitMode", $"[CommitMode] IN ({Quoted(ImportVocabulary.CommitModes)})");
                table.HasCheckConstraint("CK_ImportReceipt_AppliedRows", "[AppliedRows] >= 0");
            });

            // No foreign key to the job: the receipt outlives its purge (06).
            entity.HasKey(static receipt => receipt.ImportJobId);
            entity.Property(static receipt => receipt.Kind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static receipt => receipt.FileSha256).HasMaxLength(Sha256Length).IsFixedLength();
            entity.Property(static receipt => receipt.CommitMode).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static receipt => receipt.CommittedAtUtc).HasColumnType("datetime2(3)");
            entity.HasIndex(static receipt => new { receipt.TenantId, receipt.Kind, receipt.FileSha256 }, "UQ_ImportReceipt_TenantId_Kind_FileSha256").IsUnique();
        });

        modelBuilder.Entity<ImportAdmissionCounter>(entity =>
        {
            entity.ToTable("ImportAdmissionCounter", static table => table.HasCheckConstraint("CK_ImportAdmissionCounter_Last", "[LastAdmissionSequence] >= 0"));
            entity.HasKey(static counter => counter.TenantId);
        });
    }

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
