using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Kiosks;

/// <summary>
/// The tables of the kiosk in the model of <c>org</c> (06 ENT-Kiosk, ENT-KioskStatus, ENT-KioskPairingCode; BLK-F1-024 part 24b), without SQL: the tenant
/// filter on the three, the encrypted secret and the CHECK of the step, the heartbeat without <c>RowVersion</c>, the pairing code kept only as its hash,
/// and the keys with the tenant. What SQL Server does with them is tested in <c>tests/Jornada.IntegrationTests/KioskSchemaTests.cs</c>.
/// </summary>
public sealed class KioskModelTests
{
    [Theory]
    [InlineData(typeof(Kiosk), "Kiosk")]
    [InlineData(typeof(KioskStatus), "KioskStatus")]
    [InlineData(typeof(KioskPairingCode), "KioskPairingCode")]
    public void Each_table_of_the_kiosk_is_in_org_and_has_the_tenant_filter(Type entity, string table)
    {
        var type = Model().FindEntityType(entity).ShouldNotBeNull();

        (type.GetSchema(), type.GetTableName()).ShouldBe(("org", table));
        type.GetDeclaredQueryFilters().Select(static filter => filter.Key).ShouldBe([TenantDbContext.TenantFilterName]);
        type.FindProperty(nameof(ITenantOwned.TenantId)).ShouldNotBeNull().IsNullable.ShouldBeFalse();
    }

    [Fact]
    public void A_kiosk_keeps_its_secret_encrypted_its_step_from_15_to_120_seconds_and_its_short_code_unique_in_the_tenant()
    {
        var kiosk = Model().FindEntityType(typeof(Kiosk)).ShouldNotBeNull();

        Column(kiosk, nameof(Kiosk.QrSecretCipher)).ShouldBe("varbinary(256)");
        kiosk.GetProperties().Select(static property => property.Name).ShouldNotContain("QrSecret", "the secret is stored only encrypted");
        Column(kiosk, nameof(Kiosk.QrStepSeconds)).ShouldBe("smallint");
        kiosk.FindProperty(nameof(Kiosk.QrStepSeconds)).ShouldNotBeNull().GetDefaultValue().ShouldBe((short)30);
        Check(kiosk, "CK_Kiosk_QrStepSeconds").ShouldBe("[QrStepSeconds] BETWEEN 15 AND 120");
        Column(kiosk, nameof(Kiosk.ShortCode)).ShouldBe("varchar(6)");
        Check(kiosk, "CK_Kiosk_ShortCode").ShouldBe("DATALENGTH([ShortCode]) = 4 AND [ShortCode] NOT LIKE '%[^0123456789ABCDEFGHJKMNPQRSTVWXYZ]%'");
        Column(kiosk, nameof(Kiosk.PublicKeyThumbprint)).ShouldBe("binary(32)");
        Column(kiosk, nameof(Kiosk.Status)).ShouldBe("varchar(16)");
        kiosk.FindProperty(nameof(Kiosk.Status)).ShouldNotBeNull().GetDefaultValue().ShouldBe("Pending");
        kiosk.FindProperty(nameof(Kiosk.RowVersion)).ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();

        var shortCode = kiosk.GetIndexes().Single(static index => index.GetDatabaseName() == "UQ_Kiosk_TenantId_ShortCode");
        shortCode.IsUnique.ShouldBeTrue();
        shortCode.Properties.Select(static property => property.Name).ShouldBe([nameof(Kiosk.TenantId), nameof(Kiosk.ShortCode)]);
        kiosk.GetCheckConstraints().Select(static check => check.Name).ShouldBe(
            [
                "CK_Kiosk_IdentificationMethods", "CK_Kiosk_KeyStorage", "CK_Kiosk_Lifecycle", "CK_Kiosk_Mode", "CK_Kiosk_OidcClientId", "CK_Kiosk_Paired",
                "CK_Kiosk_PublicKeyJwk", "CK_Kiosk_QrSecretVersion", "CK_Kiosk_QrStepSeconds", "CK_Kiosk_RevokedAtUtc", "CK_Kiosk_RevokedReason",
                "CK_Kiosk_ShortCode", "CK_Kiosk_Status",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void The_heartbeat_is_one_row_per_kiosk_updated_in_place_without_rowversion_and_hangs_from_its_kiosk_with_the_tenant()
    {
        var status = Model().FindEntityType(typeof(KioskStatus)).ShouldNotBeNull();

        status.FindPrimaryKey().ShouldNotBeNull().Properties.Select(static property => property.Name)
            .ShouldBe([nameof(KioskStatus.TenantId), nameof(KioskStatus.KioskId)]);
        status.GetProperties().ShouldNotContain(static property => property.IsConcurrencyToken, "a heartbeat never collides with the configuration (05 §7.4)");
        status.GetProperties().Select(static property => property.Name).ShouldNotContain("RowVersion");
        Column(status, nameof(KioskStatus.BatteryPct)).ShouldBe("tinyint");
        Column(status, nameof(KioskStatus.AppVersion)).ShouldBe("varchar(32)");

        var kiosk = status.GetForeignKeys().ShouldHaveSingleItem();
        kiosk.GetConstraintName().ShouldBe("FK_KioskStatus_Kiosk");
        kiosk.Properties.Select(static property => property.Name).ShouldBe([nameof(KioskStatus.TenantId), nameof(KioskStatus.KioskId)]);
        kiosk.PrincipalKey.Properties.Select(static property => property.Name).ShouldBe([nameof(Kiosk.TenantId), nameof(Kiosk.Id)]);
    }

    [Fact]
    public void A_pairing_code_is_kept_only_as_its_hash_unique_in_the_tenant_and_lives_at_most_10_minutes_from_its_creation()
    {
        var code = Model().FindEntityType(typeof(KioskPairingCode)).ShouldNotBeNull();

        code.GetProperties().Select(static property => property.Name).ShouldBe(
            ["Id", "CodeHash", "CreatedAtUtc", "CreatedByUserId", "ExpiresAtUtc", "KioskId", "TenantId", "UsedAtUtc"], ignoreOrder: true);
        Column(code, nameof(KioskPairingCode.CodeHash)).ShouldBe("binary(32)");
        code.FindProperty(nameof(KioskPairingCode.CreatedByUserId)).ShouldNotBeNull().IsNullable.ShouldBeFalse();
        Check(code, "CK_KioskPairingCode_ExpiresAtUtc").ShouldBe("[ExpiresAtUtc] > [CreatedAtUtc] AND [ExpiresAtUtc] <= DATEADD(MINUTE, 10, [CreatedAtUtc])");

        var hash = code.GetIndexes().Single(static index => index.GetDatabaseName() == "UQ_KioskPairingCode_TenantId_CodeHash");
        hash.IsUnique.ShouldBeTrue();
        hash.Properties.Select(static property => property.Name).ShouldBe([nameof(KioskPairingCode.TenantId), nameof(KioskPairingCode.CodeHash)]);
        code.GetForeignKeys().ShouldHaveSingleItem().PrincipalKey.Properties.Select(static property => property.Name)
            .ShouldBe([nameof(Kiosk.TenantId), nameof(Kiosk.Id)]);
    }

    private static string? Column(IReadOnlyEntityType entity, string property) => entity.FindProperty(property).ShouldNotBeNull().GetColumnType();

    private static string? Check(IReadOnlyEntityType entity, string name) =>
        entity.GetCheckConstraints().Single(check => check.Name == name).Sql;

    /// <summary>The design-time model of <c>org</c> (with its CHECKs), over a connection string that is never opened.</summary>
    private static IModel Model()
    {
        using var context = new OrganizationDbContext(
            new DbContextOptionsBuilder<OrganizationDbContext>().UseSqlServer("Server=unused;Database=unused").Options, new NoTenant());
        return context.GetService<IDesignTimeModel>().Model;
    }

    private sealed class NoTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }
}
