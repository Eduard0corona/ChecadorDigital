using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Infrastructure.Identity;

/// <summary>
/// The schema <c>identity</c> (06 §3.2): the users of ASP.NET Core Identity with passkeys (schema version 3 of .NET 10), the memberships to tenants, the
/// codes of activation and the stores of OpenIddict 7. Exempt from row-level security (06 §4.2): it holds no data of workers beyond ids, and only
/// <c>jornada_identity</c> writes it, but for the codes of activation that the API inserts and revokes.
/// </summary>
public sealed class JornadaIdentityDbContext(DbContextOptions<JornadaIdentityDbContext> options)
    : IdentityUserContext<JornadaUser, Guid, IdentityUserClaim<Guid>, IdentityUserLogin<Guid>, IdentityUserToken<Guid>, IdentityUserPasskey<Guid>>(options)
{
    /// <summary>The schema.</summary>
    public const string Schema = "identity";

    /// <summary>The view of the people of each tenant, which the API may read (UX-098).</summary>
    public const string TenantMemberDirectoryView = "TenantMemberDirectory";

    // The schema version comes from IdentityOptions in the services of the application. The migrator and the design-time tools build the context without
    // them, so the context brings its own: version 3, with passkeys (.NET 10). A host registers it with AddIdentityCore (Stores.SchemaVersion).
    private static readonly IServiceProvider SchemaVersion3 = new ServiceCollection()
        .Configure<IdentityOptions>(options => options.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    /// <summary>The memberships of the users to tenants.</summary>
    public DbSet<TenantMembership> Memberships => Set<TenantMembership>();

    /// <summary>The people of each tenant as the administrator of its roles sees them (the view <c>identity.TenantMemberDirectory</c>).</summary>
    public DbSet<TenantMemberDirectoryEntry> MemberDirectory => Set<TenantMemberDirectoryEntry>();

    /// <summary>The codes with which the workers activate their accounts (05 §8.4).</summary>
    public DbSet<ActivationCode> ActivationCodes => Set<ActivationCode>();

    /// <inheritdoc />
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        if (optionsBuilder.Options.FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider is null)
        {
            optionsBuilder.UseApplicationServiceProvider(SchemaVersion3);
        }
    }

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // 06 §1: an instant is datetime2(3) UTC.
        configurationBuilder.Properties<DateTime>().HavePrecision(3);
        configurationBuilder.Properties<DateTime?>().HavePrecision(3);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        builder.Entity<JornadaUser>(user =>
        {
            // 06 §1.1: an enumeration is stored as varchar with its English value and a domain CHECK. Binary collation in the CHECK: the database collation
            // ignores case, and 'active' would pass a plain IN while EF could not read it back as the enumeration.
            user.ToTable(
                "User",
                table =>
                {
                    table.HasCheckConstraint("CK_User_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN ('Active', 'Locked', 'Disabled', 'Deleted')");

                    // E.164 (a plus, then 8 to 15 digits, the first not zero): the sign-in with a code looks the account up by its exact number. Binary
                    // collation: under a Windows collation (Latin1_General_100_CI_AS) the ranges of LIKE are linguistic and '²' passes as a digit; the
                    // SQL collation of the server refuses it, but the CHECK must not depend on the collation of the database.
                    table.HasCheckConstraint(
                        "CK_User_PhoneNumber",
                        "[PhoneNumber] IS NULL OR (LEN([PhoneNumber]) BETWEEN 9 AND 16 AND [PhoneNumber] COLLATE Latin1_General_100_BIN2 LIKE '+[1-9]%' "
                        + "AND SUBSTRING([PhoneNumber], 2, 15) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%')");
                });
            user.Property(u => u.DisplayName).HasMaxLength(200);
            user.Property(u => u.Email).HasMaxLength(254);
            user.Property(u => u.NormalizedEmail).HasMaxLength(254);

            // One account per e-mail (the sign-in looks the account up by it); workers without e-mail are many, hence filtered.
            user.HasIndex(u => u.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique().HasFilter("[NormalizedEmail] IS NOT NULL");
            user.Property(u => u.PhoneNumber).HasMaxLength(16).IsUnicode(false);

            // One account per mobile number, like the e-mail: the sign-in with a code looks the account up by it (05 §8.4).
            user.HasIndex(u => u.PhoneNumber).HasDatabaseName("PhoneNumberIndex").IsUnique().HasFilter("[PhoneNumber] IS NOT NULL");
            user.Property(u => u.Status).HasConversion<string>().HasMaxLength(16).IsUnicode(false);

            // 06 §1: the end of a lockout is an instant, datetime2(3) UTC like the rest; Identity models it as DateTimeOffset (always written in UTC).
            user.Property(u => u.LockoutEnd)
                .HasConversion(
                    value => value.HasValue ? value.Value.UtcDateTime : (DateTime?)null,
                    value => value.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)) : null)
                .HasColumnType("datetime2(3)");
        });
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaim");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogin");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserToken");
        builder.Entity<IdentityUserPasskey<Guid>>().ToTable("UserPasskey");

        builder.Entity<TenantMembership>(membership =>
        {
            membership.ToTable(
                "TenantMembership",
                table => table.HasCheckConstraint(
                    "CK_TenantMembership_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN ('Invited', 'Active', 'Suspended', 'Revoked')"));
            membership.HasKey(m => new { m.UserId, m.TenantId });
            membership.Property(m => m.Status).HasConversion<string>().HasMaxLength(16).IsUnicode(false);
            membership.HasIndex(m => new { m.TenantId, m.EmployeeId }).IsUnique().HasFilter("[EmployeeId] IS NOT NULL");
            membership.HasOne<JornadaUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // The codes of activation (06 ENT-ActivationCode). Nothing generated by the store, not even a default: the API inserts the row with permission to
        // INSERT and without permission to read CodeHash, so EF must not read anything back (db/security/050_identity.sql).
        builder.Entity<ActivationCode>(code =>
        {
            code.ToTable(
                "ActivationCode",
                table =>
                {
                    table.HasCheckConstraint("CK_ActivationCode_Channel", "[Channel] COLLATE Latin1_General_100_BIN2 IN ('Email', 'Sms', 'Printed')");
                    table.HasCheckConstraint("CK_ActivationCode_Attempts", "[Attempts] >= 0");

                    // A code ends one way: redeemed or revoked, never both.
                    table.HasCheckConstraint("CK_ActivationCode_Ended", "[RedeemedAtUtc] IS NULL OR [RevokedAtUtc] IS NULL");
                });
            code.HasKey(c => c.Id);
            code.Property(c => c.Id).ValueGeneratedNever();
            code.Property(c => c.CodeHash).HasMaxLength(32).IsFixedLength();
            code.Property(c => c.Channel).HasConversion<string>().HasMaxLength(16).IsUnicode(false);

            // The redemption finds the row by its hash alone, the only thing an anonymous person brings.
            code.HasIndex(c => c.CodeHash).IsUnique();

            // A new code or a cancelled invitation revokes the open codes of the worker.
            code.HasIndex(c => new { c.TenantId, c.EmployeeId });
        });

        // A view, created by its migration (TenantMemberDirectory): the model reads it and never creates it.
        builder.Entity<TenantMemberDirectoryEntry>(entry =>
        {
            entry.ToView(TenantMemberDirectoryView);
            entry.HasNoKey();
            entry.Property(e => e.DisplayName).HasMaxLength(200);
            entry.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsUnicode(false);
        });

        // The stores of OpenIddict 7 (06 §3.2, ENT-OpenIddictStore), in the same schema.
        builder.UseOpenIddict<Guid>();
    }
}
