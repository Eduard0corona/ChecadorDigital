using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// The context of the <c>org</c> schema (06 §3.3), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the roles with
/// scope (06 ENT-RoleAssignment); the structure of the organization joins with BLK-F1-002.
/// </summary>
internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    /// <summary>
    /// The roles that an assignment may name: the catalogue of <c>plat.Role</c> without the derived roles (06), and without the roles of the platform and of
    /// the kiosk, which a tenant never grants (SUPUESTO: a tenant administrator who could assign <c>PlatformAdmin</c> would escalate out of the tenant).
    /// </summary>
    public static IReadOnlyList<Role> AssignableRoles { get; } =
        [.. Roles.All.Where(static role => !role.IsDerived && !role.IsPlatform && role != Roles.KioskDevice)];

    internal DbSet<RoleAssignment> RoleAssignments => Set<RoleAssignment>();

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
            });
            entity.HasKey(static assignment => assignment.Id);

            // Binary collation: the codes are compared exactly, as the code does ('auditor' is not 'Auditor').
            entity.Property(static assignment => assignment.Role).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static assignment => assignment.ScopeType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static assignment => assignment.RowVersion).IsRowVersion();
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.UserId })
                .IncludeProperties(static assignment => new { assignment.Role, assignment.ScopeType, assignment.ScopeId, assignment.ValidFrom, assignment.ValidTo });
        });
    }

    private const string BinaryCollation = "Latin1_General_100_BIN2";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
