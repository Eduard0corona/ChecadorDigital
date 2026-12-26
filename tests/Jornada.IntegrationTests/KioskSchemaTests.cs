using System.Diagnostics;
using System.Security.Cryptography;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Kiosks;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The kiosks of <c>org</c> as the migrator leaves them (06 ENT-Kiosk, ENT-KioskStatus, ENT-KioskPairingCode; BLK-F1-024 part 24b): a kiosk is created
/// pending, its pairing writes its key, its encrypted secret and its client all at once, and its revocation says when; its short code is 4 symbols of
/// Crockford's base32, unique in its tenant; its step goes from 15 to 120 seconds. Its heartbeat is one row updated in place, apart from its
/// <c>RowVersion</c>. A pairing code is kept only as its hash, for at most 10 minutes from its creation, and redeemed once inside them: once written, its
/// moment never changes (<c>TR_KioskPairingCode_SingleUse</c>). The three tables are isolated by tenant (06 §4.1), and the heartbeat and the codes hang
/// from their kiosk by a key with the tenant; the application writes of a pairing code only its redemption, and the retention role has no direct DML on it (class
/// <c>Suppressible</c>; BLK-F1-033 part 33g-1f-2a). The free short code is looked for with the allocator of the module. The secret, the key and the hashes here are test bytes,
/// never a real key.
/// </summary>
public sealed class KioskSchemaTests(SqlServerFixture sql)
{
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly Guid Site = Guid.Parse("0199c240-0000-7000-8000-000000000001");
    private static readonly Guid SiteOfB = Guid.Parse("0199c240-0000-7000-8000-000000000002");
    private static readonly Guid Administrator = Guid.Parse("0199c240-0000-7000-8000-0000000000a1");

    // Not a real encrypted secret: the schema neither decrypts nor reads it. 76 bytes, the length of K_kiosk encrypted as 06 §6 writes it.
    private static readonly string SecretCipher = "0x01" + new string('0', 150);

    private static readonly (string Column, string Value)[] Revocation =
        [("Status", "'Revoked'"), ("RevokedAtUtc", "'2027-02-01T09:00:00'"), ("RevokedReason", "N'Compromised'")];

    private static int _nextShortCode;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_kiosk_is_created_pending_its_pairing_writes_everything_at_once_and_its_revocation_says_when()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AddSiteAsync(connection, Site);

        var pending = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(pending))).ShouldBe(1, "created with the defaults of 06");
        (await TextAsync(connection, $"SELECT CONCAT([Status], '|', [QrStepSeconds], '|', [IdentificationMethods]) FROM org.Kiosk WHERE Id = '{pending}';"))
            .ShouldBe("Pending|30|", "06: a kiosk starts Pending with a step of 30 s");

        var active = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(active, Paired(active)))).ShouldBe(1, "paired: its key, its secret and its client, all at once");
        var revoked = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(revoked, [.. Paired(revoked), .. Revocation]))).ShouldBe(1, "revoked after its pairing");
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("Status", "'Revoked'"), ("RevokedAtUtc", "'2027-01-15T16:00:00'"))))
            .ShouldBe(1, "revoked before it was ever paired, without a reason");
        var rotated = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(rotated, [.. Paired(rotated), ("QrSecretVersion", "2"), ("QrSecretRotatedAtUtc", "'2027-04-15T15:00:00'")])))
            .ShouldBe(1, "its secret rotated once after the pairing");

        // Every word of the vocabulary and both ends of the step pass: the CHECKs are built from them, and a word missing from one would fail a save.
        foreach (var mode in new[] { "RotatingQr", "PunchStation", "Both" })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("Mode", $"'{mode}'")))).ShouldBe(1, mode);
        }

        foreach (var methods in new[] { "Pin", "Card", "EmployeeQr", "Pin,Card", "Pin,EmployeeQr", "Card,EmployeeQr", "Pin,Card,EmployeeQr" })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("IdentificationMethods", $"'{methods}'")))).ShouldBe(1, methods);
        }

        foreach (var storage in new[] { "StrongBox", "TEE", "SecureEnclave", "Software" })
        {
            var id = Guid.CreateVersion7();
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(id, [.. Paired(id), ("KeyStorage", $"'{storage}'")]))).ShouldBe(1, storage);
        }

        foreach (var step in new[] { 15, 120 })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("QrStepSeconds", $"{step}")))).ShouldBe(1, $"a step of {step} s");
        }

        var other = Guid.CreateVersion7();
        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (KioskOf(Guid.CreateVersion7(), ("Mode", "'rotatingQr'")), "CK_Kiosk_Mode", "case-sensitive"),
            (KioskOf(Guid.CreateVersion7(), ("Mode", "'Kiosk'")), "CK_Kiosk_Mode", ""),
            (KioskOf(Guid.CreateVersion7(), ("ShortCode", "'k7q3'")), "CK_Kiosk_ShortCode", "lower case"),
            (KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7Q'")), "CK_Kiosk_ShortCode", "3 symbols"),
            (KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7Q3X'")), "CK_Kiosk_ShortCode", "5 symbols"),
            (KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7QI'")), "CK_Kiosk_ShortCode", "an I, which Crockford leaves out"),
            (KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7QU'")), "CK_Kiosk_ShortCode", "a U, which Crockford leaves out"),
            (KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7Q '")), "CK_Kiosk_ShortCode", "a blank"),
            (KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7Q|'")), "CK_Kiosk_ShortCode", "the separator of the HMAC message"),
            (KioskOf(Guid.CreateVersion7(), ("IdentificationMethods", "'Card,Pin'")), "CK_Kiosk_IdentificationMethods", "out of the canonical order"),
            (KioskOf(Guid.CreateVersion7(), ("IdentificationMethods", "'Pin,Pin'")), "CK_Kiosk_IdentificationMethods", "a method twice"),
            (KioskOf(Guid.CreateVersion7(), ("IdentificationMethods", "'Pin, Card'")), "CK_Kiosk_IdentificationMethods", "a blank"),
            (KioskOf(Guid.CreateVersion7(), ("IdentificationMethods", "'pin'")), "CK_Kiosk_IdentificationMethods", "case-sensitive"),
            (KioskOf(Guid.CreateVersion7(), ("IdentificationMethods", "'Face'")), "CK_Kiosk_IdentificationMethods", "a method outside 06"),
            (KioskOf(other, [.. Paired(other), ("KeyStorage", "'Hardware'")]), "CK_Kiosk_KeyStorage", ""),
            (KioskOf(other, [.. Paired(other), ("PublicKeyJwk", "N'[]'")]), "CK_Kiosk_PublicKeyJwk", "an object"),
            (KioskOf(other, [.. Paired(other), ("PublicKeyJwk", "N'no'")]), "CK_Kiosk_PublicKeyJwk", ""),
            (KioskOf(other, [.. Paired(other), ("QrSecretVersion", "0")]), "CK_Kiosk_QrSecretVersion", "the versions start at 1"),
            (KioskOf(Guid.CreateVersion7(), ("QrStepSeconds", "14")), "CK_Kiosk_QrStepSeconds", "14 s"),
            (KioskOf(Guid.CreateVersion7(), ("QrStepSeconds", "121")), "CK_Kiosk_QrStepSeconds", "121 s"),
            (KioskOf(Guid.CreateVersion7(), ("QrStepSeconds", "0")), "CK_Kiosk_QrStepSeconds", "0 s"),
            (KioskOf(other, [.. Paired(other), ("OidcClientId", $"'kiosk:{other.ToString().ToUpperInvariant()}'")]), "CK_Kiosk_OidcClientId", "upper case"),
            (KioskOf(other, [.. Paired(other), ("OidcClientId", $"'kiosk:{Guid.CreateVersion7()}'")]), "CK_Kiosk_OidcClientId", "the client of another kiosk"),
            (KioskOf(other, [.. Paired(other), ("OidcClientId", $"'{other}'")]), "CK_Kiosk_OidcClientId", "without kiosk:"),
            (KioskOf(Guid.CreateVersion7(), ("Status", "'Paired'")), "CK_Kiosk_Status", ""),
            (KioskOf(Guid.CreateVersion7(), ("Status", "'pending'")), "CK_Kiosk_Status", "case-sensitive"),
            (KioskOf(other, [.. Paired(other), ("OidcClientId", "NULL")]), "CK_Kiosk_Paired", "paired without its client"),
            (KioskOf(other, [.. Paired(other), ("QrSecretCipher", "NULL")]), "CK_Kiosk_Paired", "paired without its secret"),
            (KioskOf(other, [.. Paired(other), ("PublicKeyJwk", "NULL")]), "CK_Kiosk_Paired", "paired without its key"),
            (KioskOf(Guid.CreateVersion7(), ("QrSecretCipher", SecretCipher)), "CK_Kiosk_Paired", "a secret before the pairing"),
            (KioskOf(other, [.. Paired(other), ("QrSecretRotatedAtUtc", "'2027-01-15T14:59:59'")]), "CK_Kiosk_Paired", "a secret older than the pairing"),
            (KioskOf(other, [.. Paired(other), ("Status", "'Pending'")]), "CK_Kiosk_Lifecycle", "pending once paired"),
            (KioskOf(Guid.CreateVersion7(), ("Status", "'Active'")), "CK_Kiosk_Lifecycle", "active without its pairing"),
            (KioskOf(other, [.. Paired(other), ("RevokedAtUtc", "'2027-02-01T09:00:00'")]), "CK_Kiosk_Lifecycle", "active once revoked"),
            (KioskOf(Guid.CreateVersion7(), ("Status", "'Revoked'")), "CK_Kiosk_Lifecycle", "revoked without its moment"),
            (KioskOf(Guid.CreateVersion7(), ("RevokedReason", "N'Compromised'")), "CK_Kiosk_RevokedReason", "a reason without a revocation"),
            (KioskOf(other, [.. Paired(other), .. Revocation, ("RevokedAtUtc", "'2027-01-15T14:00:00'")]), "CK_Kiosk_RevokedAtUtc", "revoked before its pairing"),
            (KioskOf(Guid.CreateVersion7(), ("WorkSiteId", $"'{Guid.CreateVersion7()}'")), "FK_Kiosk_WorkSite", "a work site that does not exist"),
        ])
        {
            // SQL Server names the constraint that rejected the row (error 547): the row must break the one it is there for, not just any.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("Name", "NULL")))))
            .Number.ShouldBe(515, "a kiosk has a name");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, KioskOf(active))))
            .Number.ShouldBe(2627, "one row per kiosk");
    }

    [Fact]
    public async Task The_short_code_of_a_kiosk_is_unique_in_its_tenant_and_another_tenant_can_repeat_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await AddSiteAsync(connection, Site);
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7Q3'")))).ShouldBe(1, "control");
            var duplicate = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7Q3'"))));
            duplicate.Number.ShouldBe(2601, "one kiosk per short code in the tenant: the QR names it");
            duplicate.Message.ShouldContain("UQ_Kiosk_TenantId_ShortCode", Case.Sensitive);
        }

        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        await AddSiteAsync(other, SiteOfB, TestDatabase.TenantB);
        (await AppendOnlyTests.ExecuteAsync(other, KioskOf(
            Guid.CreateVersion7(), ("TenantId", Literal(TestDatabase.TenantB)), ("WorkSiteId", $"'{SiteOfB}'"), ("ShortCode", "'K7Q3'")))).ShouldBe(1, "another tenant repeats it");
    }

    [Fact]
    public async Task The_allocator_skips_a_short_code_taken_in_its_tenant_and_holds_the_free_one_it_returns_until_the_transaction_of_the_creation_ends()
    {
        // KioskShortCodeAllocator.FreeAsync itself (part 24b), on the context of the module in the scope of a tenant, under READ COMMITTED SNAPSHOT as in
        // Azure SQL Database (05 §11.3). The race of two creations through their handler comes with POST /kiosks (part 24c).
        await using var database = await TestDatabase.CreateAsync(
            sql, withRoles: true, readCommittedSnapshot: true,
            configure: static services => services.AddTenantDbContext<OrganizationDbContext>(OrganizationModule.Schema));
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await AddSiteAsync(connection, Site);
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(Guid.CreateVersion7(), ("ShortCode", "'K7Q3'")))).ShouldBe(1, "control: K7Q3 is taken in tenant A");
        }

        await using var competitor = await database.OpenAsync(TestDatabase.TenantA);
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            await using var creation = await context.Database.BeginTransactionAsync(Token);
            var source = new ScriptedShortCodes("K7Q3", "8H2M");

            (await KioskShortCodeAllocator.FreeAsync(context, source, TestDatabase.TenantA, Token)).ShouldBe("8H2M", "K7Q3 is taken in the tenant");
            source.Drawn.ShouldBe(2, "the taken candidate and the free one");

            // UPDLOCK, HOLDLOCK keep the range of 8H2M in UQ_Kiosk_TenantId_ShortCode until the creation ends: another creation of the tenant that
            // would save it waits (here at most 1 s) instead of racing for it. Without the hints, row versions would let it through at once.
            var waited = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                competitor, "SET LOCK_TIMEOUT 1000; " + KioskOf(Guid.CreateVersion7(), ("ShortCode", "'8H2M'"))));
            waited.Number.ShouldBe(1222, $"the lock of the allocator holds the code; SQL Server said: {waited.Message}");

            await creation.RollbackAsync(Token);
        }

        (await AppendOnlyTests.ExecuteAsync(competitor, KioskOf(Guid.CreateVersion7(), ("ShortCode", "'8H2M'"))))
            .ShouldBe(1, "once the creation ends, the other one goes on");
        (await FreeShortCodeAsync(database, TestDatabase.TenantA, "K7Q3", "8H2M", "ZZZZ")).ShouldBe("ZZZZ", "8H2M is taken now too");
        (await FreeShortCodeAsync(database, TestDatabase.TenantB, "K7Q3", "ZZZZ")).ShouldBe("K7Q3", "another tenant may repeat a code of tenant A");

        // The tenant filter of EF (05 §4.3) does not reach a SqlQuery of a scalar, so the count names its tenant itself: with row-level security (05 §4.2)
        // switched off, the kiosks of tenant A still do not count in tenant B.
        await using (var owner = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(owner, "ALTER SECURITY POLICY Security.TenantIsolation WITH (STATE = OFF);");
            (await IntAsync(owner, "SELECT COUNT(*) FROM org.Kiosk WHERE ShortCode = 'K7Q3';")).ShouldBe(1, "control: without the policy, K7Q3 of tenant A is visible");
        }

        (await FreeShortCodeAsync(database, TestDatabase.TenantB, "K7Q3", "ZZZZ")).ShouldBe("K7Q3", "the query filters by the tenant it is given");
    }

    [Fact]
    public async Task The_heartbeat_of_a_kiosk_is_one_row_updated_in_place_that_never_touches_the_rowversion_of_the_kiosk()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AddSiteAsync(connection, Site);
        var kiosk = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(kiosk, Paired(kiosk)))).ShouldBe(1, "control");
        var version = await BytesAsync(connection, $"SELECT RowVersion FROM org.Kiosk WHERE Id = '{kiosk}';");

        (await AppendOnlyTests.ExecuteAsync(connection, HeartbeatOf(kiosk))).ShouldBe(1, "the first heartbeat");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, HeartbeatOf(kiosk)))).Number
            .ShouldBe(2627, "PK_KioskStatus: one heartbeat per kiosk");
        foreach (var minute in new[] { 1, 2 })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, $"""
                UPDATE org.KioskStatus SET LastHeartbeatAtUtc = DATEADD(MINUTE, {minute}, '2027-01-15T15:00:00'), QueueLength = {minute}, BatteryPct = NULL,
                    LastSyncAtUtc = NULL
                WHERE KioskId = '{kiosk}';
                """)).ShouldBe(1, $"the heartbeat of minute {minute}, in place");
        }

        (await TextAsync(connection, $"""
            SELECT CONCAT(COUNT(*), '|', MAX(QueueLength), '|', CONVERT(varchar(19), MAX(LastHeartbeatAtUtc), 126))
            FROM org.KioskStatus WHERE KioskId = '{kiosk}';
            """)).ShouldBe("1|2|2027-01-15T15:02:00", "the last heartbeat wins");
        (await BytesAsync(connection, $"SELECT RowVersion FROM org.Kiosk WHERE Id = '{kiosk}';")).ShouldBe(version, "the configuration keeps its ETag (05 §7.4)");
        (await IntAsync(connection, "SELECT COUNT(*) FROM sys.triggers WHERE parent_id IN (OBJECT_ID('org.KioskStatus'), OBJECT_ID('org.Kiosk'));"))
            .ShouldBe(0, "mutable tables: no protection trigger");

        var second = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(second))).ShouldBe(1, "control: a kiosk without heartbeat");
        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (HeartbeatOf(second, ("QueueLength", "-1")), "CK_KioskStatus_QueueLength", ""),
            (HeartbeatOf(second, ("BatteryPct", "101")), "CK_KioskStatus_BatteryPct", "101 %"),
            (HeartbeatOf(Guid.CreateVersion7()), "FK_KioskStatus_Kiosk", "the heartbeat of no kiosk"),
        ])
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        (await AppendOnlyTests.ExecuteAsync(connection, HeartbeatOf(second, ("BatteryPct", "NULL"), ("LastSyncAtUtc", "NULL"))))
            .ShouldBe(1, "a tablet that does not tell its battery and has never emptied its queue");
    }

    [Fact]
    public async Task A_pairing_code_is_kept_as_its_hash_for_at_most_10_minutes_and_its_redemption_falls_inside_them_up_to_their_last_instant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AddSiteAsync(connection, Site);
        var kiosk = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(kiosk))).ShouldBe(1, "control");

        (await TextAsync(connection, """
            SELECT STRING_AGG(name COLLATE DATABASE_DEFAULT, ',') WITHIN GROUP (ORDER BY name) FROM sys.columns WHERE object_id = OBJECT_ID('org.KioskPairingCode');
            """)).ShouldBe("CodeHash,CreatedAtUtc,CreatedByUserId,ExpiresAtUtc,Id,KioskId,TenantId,UsedAtUtc", "only the hash of the code, never the code");

        (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk))).ShouldBe(1, "its 10 minutes from its creation");
        (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("ExpiresAtUtc", "'2027-01-15T15:00:00.001'")))).ShouldBe(1, "a shorter life");
        (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("UsedAtUtc", "'2027-01-15T15:04:00'")))).ShouldBe(1, "redeemed inside them");
        (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("UsedAtUtc", "'2027-01-15T15:10:00'")))).ShouldBe(1, "at their last instant");

        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (PairingCodeOf(kiosk, ("ExpiresAtUtc", "'2027-01-15T15:10:00.001'")), "CK_KioskPairingCode_ExpiresAtUtc", "10 minutes and 1 ms"),
            (PairingCodeOf(kiosk, ("ExpiresAtUtc", "'2027-01-15T15:00:00'")), "CK_KioskPairingCode_ExpiresAtUtc", "expired when created"),
            (PairingCodeOf(kiosk, ("ExpiresAtUtc", "'2027-01-15T14:59:00'")), "CK_KioskPairingCode_ExpiresAtUtc", "expired before it was created"),
            (PairingCodeOf(kiosk, ("UsedAtUtc", "'2027-01-15T14:59:59'")), "CK_KioskPairingCode_UsedAtUtc", "redeemed before it was created"),
            (PairingCodeOf(kiosk, ("UsedAtUtc", "'2027-01-15T15:10:00.001'")), "CK_KioskPairingCode_UsedAtUtc", "redeemed after it expired"),
            (PairingCodeOf(Guid.CreateVersion7()), "FK_KioskPairingCode_Kiosk", "the code of no kiosk"),
        ])
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("CreatedByUserId", "NULL"))))).Number
            .ShouldBe(515, "someone asked for it");
        var hash = Hash();
        (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("CodeHash", hash)))).ShouldBe(1, "control");
        var duplicate = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("CodeHash", hash))));
        duplicate.Number.ShouldBe(2601, "the redemption finds one code by its hash in the tenant");
        duplicate.Message.ShouldContain("UQ_KioskPairingCode_TenantId_CodeHash", Case.Sensitive);
    }

    [Fact]
    public async Task A_pairing_code_is_redeemed_once_and_then_the_database_refuses_to_change_its_moment_or_set_it_back_to_null()
    {
        // 06 ENT-KioskPairingCode: "un uso". The application may update only UsedAtUtc (class Suppressible), and a grant of a column does not tell the first
        // redemption from a rewrite: TR_KioskPairingCode_SingleUse (db/security/070_org_kiosk.sql) refuses the rewrite (51006) for everyone, the owner of the
        // database included, and watches no DELETE, so the removal of the codes (R-OPS, through a signed procedure of retention since part 33g-1f-2a) still can.
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AddSiteAsync(connection, Site);
        var kiosk = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(kiosk))).ShouldBe(1, "control");

        using (var design = new OrganizationDesignTimeFactory().CreateDbContext([]))
        {
            var declared = design.Model.FindEntityType(typeof(KioskPairingCode)).ShouldNotBeNull().GetDeclaredTriggers()
                .Select(static trigger => trigger.GetDatabaseName()).ShouldHaveSingleItem();
            (await TextAsync(connection, """
                SELECT COALESCE(STRING_AGG(name, ','), '') FROM sys.triggers WHERE parent_id = OBJECT_ID('org.KioskPairingCode') AND is_disabled = 0;
                """)).ShouldBe(declared, "the trigger of db/security/070_org_kiosk.sql, the one the EF configuration declares (so EF saves without OUTPUT)");
        }

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_worker", "jornada_worker_role");
        foreach (var (user, who) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role"), (null, "the owner of the database") })
        {
            var code = Guid.CreateVersion7();
            var atExpiry = Guid.CreateVersion7();
            var open = Guid.CreateVersion7();
            foreach (var id in new[] { code, atExpiry, open })
            {
                (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("Id", $"'{id}'")))).ShouldBe(1, $"control: a code for {who}");
            }

            await using (user is null ? null : DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                // The redemption (part 24c): a code still unused, alive at that moment up to its expiry inclusive, as CK_KioskPairingCode_UsedAtUtc.
                (await AppendOnlyTests.ExecuteAsync(connection, Redemption(code, "2027-01-15T15:03:00"))).ShouldBe(1, $"{who}: the first redemption");
                (await AppendOnlyTests.ExecuteAsync(connection, Redemption(code, "2027-01-15T15:04:00"))).ShouldBe(0, $"{who}: the redemption finds it used");
                (await AppendOnlyTests.ExecuteAsync(connection, Redemption(atExpiry, "2027-01-15T15:10:00"))).ShouldBe(1, $"{who}: at the last instant of its life");

                // Not the WHERE of the redemption, but the database: a direct UPDATE of a used code, with a value the CHECK accepts, is refused.
                foreach (var (value, reason) in new[]
                {
                    ("'2027-01-15T15:09:00'", "a later moment"),
                    ("'2027-01-15T15:00:00'", "an earlier moment"),
                    ("NULL", "back to unused, to be redeemed again"),
                })
                {
                    var refused = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                        connection, $"UPDATE org.KioskPairingCode SET UsedAtUtc = {value} WHERE Id = '{code}';"));
                    refused.Number.ShouldBe(51006, $"{who}: {reason}");
                    refused.Message.ShouldContain("se canjea una sola vez", Case.Sensitive, $"{who}: {reason}");
                }

                // One statement that would redeem an open code and rewrite a used one is refused whole: the open one stays unused.
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                    connection, $"UPDATE org.KioskPairingCode SET UsedAtUtc = '2027-01-15T15:05:00' WHERE Id IN ('{open}', '{atExpiry}');"))).Number
                    .ShouldBe(51006, $"{who}: two rows, one of them used");

                // Writing the same moment changes nothing, and passes.
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE org.KioskPairingCode SET UsedAtUtc = UsedAtUtc WHERE Id = '{code}';"))
                    .ShouldBe(1, $"control: {who} writes the same moment");
            }

            foreach (var (id, moment) in new[] { (code, "2027-01-15T15:03:00"), (atExpiry, "2027-01-15T15:10:00"), (open, "unused") })
            {
                (await TextAsync(connection, $"SELECT COALESCE(CONVERT(varchar(19), UsedAtUtc, 126), 'unused') FROM org.KioskPairingCode WHERE Id = '{id}';"))
                    .ShouldBe(moment, $"{who}: each code keeps the moment of its only redemption");
            }
        }

        // The trigger watches no DELETE: the owner of the database (as a signed procedure would) removes the codes, used or not.
        (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM org.KioskPairingCode;")).ShouldBe(9, "the trigger lets the codes, used or not, be deleted");
    }

    [Fact]
    public async Task SEC_002_the_kiosks_their_heartbeats_and_pairing_codes_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var kiosk = Guid.CreateVersion7();
        var alone = Guid.CreateVersion7();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await AddSiteAsync(connection, Site);
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(kiosk, Paired(kiosk)))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, HeartbeatOf(kiosk))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(alone))).ShouldBe(1, "control: a kiosk without heartbeat nor codes");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, KioskOf(Guid.CreateVersion7(), ("TenantId", Literal(TestDatabase.TenantB)))))).Number
                .ShouldBe(33504, "A does not write a kiosk of B");

            // Without heartbeat nor codes, so that no foreign key can refuse the move before the block predicate does.
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, $"UPDATE org.Kiosk SET TenantId = {Literal(TestDatabase.TenantB)} WHERE Id = '{alone}';"))).Number
                .ShouldBe(33504, "A does not move its kiosk to B");
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreach (var table in new[] { "org.Kiosk", "org.KioskStatus", "org.KioskPairingCode" })
            {
                (await IntAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: the filter predicate of TenantIsolation");
            }

            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, KioskOf(Guid.CreateVersion7())))).Number
                .ShouldBe(33504, "the block predicate: a kiosk of tenant A written from tenant B");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, HeartbeatOf(alone)))).Number
                .ShouldBe(33504, "the block predicate: a heartbeat of tenant A written from tenant B");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, PairingCodeOf(alone)))).Number
                .ShouldBe(33504, "the block predicate: a pairing code of tenant A written from tenant B");

            // A foreign key is checked without row-level security: a row of tenant B cannot hang from the kiosk of tenant A, because the key includes the
            // tenant.
            foreach (var (statement, constraint) in (IEnumerable<(string, string)>)[
                (HeartbeatOf(alone, ("TenantId", Literal(TestDatabase.TenantB))), "FK_KioskStatus_Kiosk"),
                (PairingCodeOf(alone, ("TenantId", Literal(TestDatabase.TenantB))), "FK_KioskPairingCode_Kiosk"),
            ])
            {
                var crossed = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement));
                crossed.Number.ShouldBe(547, $"{constraint}: a row of tenant B on the kiosk of tenant A");
                crossed.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive);
            }

            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE org.Kiosk SET Name = N'Otro';")).ShouldBe(0, "an update from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE org.KioskStatus SET QueueLength = 9;")).ShouldBe(0, "an update from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE org.KioskPairingCode SET UsedAtUtc = '2027-01-15T15:01:00';")).ShouldBe(0, "an update from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM org.KioskStatus;")).ShouldBe(0, "a delete from tenant B");
        }

        await using (var none = await database.OpenAsync())
        {
            foreach (var table in new[] { "org.Kiosk", "org.KioskStatus", "org.KioskPairingCode" })
            {
                (await IntAsync(none, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: without SESSION_CONTEXT nothing is seen");
            }
        }

        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        (await IntAsync(owner, $"""
            SELECT COUNT(*) FROM org.Kiosk k
            JOIN org.KioskStatus s ON s.TenantId = k.TenantId AND s.KioskId = k.Id
            JOIN org.KioskPairingCode c ON c.TenantId = k.TenantId AND c.KioskId = k.Id
            WHERE k.Id = '{kiosk}' AND k.Name = N'Entrada principal' AND s.QueueLength = 0 AND c.UsedAtUtc IS NULL;
            """)).ShouldBe(1, "control: the kiosk of A, its heartbeat and its code are still there unchanged");
    }

    [Fact]
    public async Task The_application_writes_kiosks_and_heartbeats_but_of_a_pairing_code_only_its_redemption_and_the_retention_role_has_no_direct_dml_on_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AddSiteAsync(connection, Site);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            var kiosk = Guid.CreateVersion7();
            var code = Guid.CreateVersion7();
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, KioskOf(kiosk))).ShouldBe(1, $"control: {role} creates a kiosk");
                (await AppendOnlyTests.ExecuteAsync(connection, PairingCodeOf(kiosk, ("Id", $"'{code}'")))).ShouldBe(1, $"control: {role} issues its code");

                // The pairing (part 24c): the code is redeemed and the kiosk gets its key, its secret and its client; then its heartbeats.
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE org.KioskPairingCode SET UsedAtUtc = '2027-01-15T15:04:00' WHERE Id = '{code}';"))
                    .ShouldBe(1, $"control: {role} redeems it");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE org.Kiosk SET {string.Join(", ", Paired(kiosk).Select(static pair => $"[{pair.Column}] = {pair.Value}"))} WHERE Id = '{kiosk}';
                    """)).ShouldBe(1, $"control: {role} pairs the kiosk");
                (await AppendOnlyTests.ExecuteAsync(connection, HeartbeatOf(kiosk))).ShouldBe(1, $"control: {role} records its first heartbeat");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE org.KioskStatus SET QueueLength = 3 WHERE KioskId = '{kiosk}';"))
                    .ShouldBe(1, $"control: {role} updates it in place");

                foreach (var column in new[] { "Id", "TenantId", "KioskId", "CodeHash", "ExpiresAtUtc", "CreatedByUserId", "CreatedAtUtc" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE org.KioskPairingCode SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: what a pairing code says is not a column the application may update: {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM org.KioskPairingCode;"))).Number
                    .ShouldBe(229, $"{role} does not delete it, and the retention role has no direct DML either");
            }
        }

        (await IntAsync(connection, "SELECT COUNT(*) FROM org.KioskStatus WHERE QueueLength = 3;")).ShouldBe(2, "control: what both roles wrote");

        // The removal of the codes 7 days after they can no longer be redeemed (R-OPS) is to go through a signed procedure of retention; part 24b schedules
        // no removal and nothing used the transitional grant of the role, so it left this table in part 33g-1f-2a (PA-107): the role has no direct DML on it.
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            foreach (var statement in new[] { "SELECT TOP (1) Id FROM org.KioskPairingCode;", "UPDATE org.KioskPairingCode SET UsedAtUtc = UsedAtUtc;", "DELETE FROM org.KioskPairingCode;", "DELETE FROM org.Kiosk;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await IntAsync(connection, "SELECT COUNT(*) FROM org.KioskPairingCode;")).ShouldBe(2, "nothing deleted");
    }

    // What the pairing writes on a kiosk, all at once (ADR-006, 05 §7.4): its key as a JWK (test values, not a key), its thumbprint, where the key lives,
    // its encrypted secret, the first version of it and its client kiosk:{Id}. Paired on January 15, 2027 at 15:00 UTC.
    private static (string Column, string Value)[] Paired(Guid kiosk) =>
    [
        ("Status", "'Active'"),
        ("PairedAtUtc", "'2027-01-15T15:00:00'"),
        ("PublicKeyJwk", "N'{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"test-only-x\",\"y\":\"test-only-y\"}'"),
        ("PublicKeyThumbprint", "0x" + new string('A', 64)),
        ("KeyStorage", "'Software'"),
        ("QrSecretCipher", SecretCipher),
        ("QrSecretVersion", "1"),
        ("QrSecretRotatedAtUtc", "'2027-01-15T15:00:00'"),
        ("OidcClientId", $"'kiosk:{kiosk}'"),
    ];

    // A pending kiosk of tenant A (@tenant, which AppendOnlyTests.ExecuteAsync binds) at its work site, with a short code of its own. Each override
    // replaces the value of a column, in order.
    private static string KioskOf(Guid id, params (string Column, string Value)[] overrides) => Insert("org.Kiosk", overrides, new(StringComparer.Ordinal)
    {
        ["Id"] = $"'{id}'",
        ["TenantId"] = "@tenant",
        ["WorkSiteId"] = $"'{Site}'",
        ["Name"] = "N'Entrada principal'",
        ["Mode"] = "'RotatingQr'",
        ["ShortCode"] = $"'{NextShortCode()}'",
        ["IdentificationMethods"] = "''",
    });

    // The first heartbeat of a kiosk of tenant A: an empty queue, 87 % of battery, in dedicated mode, emptied a minute before.
    private static string HeartbeatOf(Guid kiosk, params (string Column, string Value)[] overrides) => Insert("org.KioskStatus", overrides, new(StringComparer.Ordinal)
    {
        ["TenantId"] = "@tenant",
        ["KioskId"] = $"'{kiosk}'",
        ["LastHeartbeatAtUtc"] = "'2027-01-15T15:00:00'",
        ["QueueLength"] = "0",
        ["BatteryPct"] = "87",
        ["AppVersion"] = "'1.0.0'",
        ["DedicatedMode"] = "1",
        ["LastSyncAtUtc"] = "'2027-01-15T14:59:00'",
    });

    // A pairing code of a kiosk of tenant A, created on January 15, 2027 at 15:00 UTC with its 10 minutes, unused. Its hash is random test bytes.
    private static string PairingCodeOf(Guid kiosk, params (string Column, string Value)[] overrides) => Insert("org.KioskPairingCode", overrides, new(StringComparer.Ordinal)
    {
        ["Id"] = $"'{Guid.CreateVersion7()}'",
        ["TenantId"] = "@tenant",
        ["KioskId"] = $"'{kiosk}'",
        ["CodeHash"] = Hash(),
        ["ExpiresAtUtc"] = "'2027-01-15T15:10:00'",
        ["UsedAtUtc"] = "NULL",
        ["CreatedByUserId"] = $"'{Administrator}'",
        ["CreatedAtUtc"] = "'2027-01-15T15:00:00'",
    });

    // The redemption of a pairing code at a moment (part 24c): only a code still unused and alive at that moment, up to its expiry inclusive, as the CHECK.
    private static string Redemption(Guid code, string moment) =>
        $"UPDATE org.KioskPairingCode SET UsedAtUtc = '{moment}' WHERE Id = '{code}' AND UsedAtUtc IS NULL AND ExpiresAtUtc >= '{moment}';";

    private static string Insert(string table, (string Column, string Value)[] overrides, Dictionary<string, string> values)
    {
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO {table} ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static string Hash() => "0x" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    // Short codes of 4 symbols of Crockford's base32 that no other kiosk of these tests draws (0001, 0002, ...).
    private static string NextShortCode()
    {
        var next = Interlocked.Increment(ref _nextShortCode);
        return string.Concat(Enumerable.Range(0, 4).Select(position => Crockford[(next >> (5 * (3 - position))) & 31]));
    }

    private static async Task AddSiteAsync(SqlConnection connection, Guid site, TenantId? tenant = null)
    {
        var owner = tenant is { } value ? Literal(value) : "@tenant";
        (await AppendOnlyTests.ExecuteAsync(
            connection,
            "INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status) "
            + $"VALUES ('{site}', {owner}, 'MTY-01', N'Planta Monterrey', 'Plant', N'{{}}', 'America/Monterrey', 'Active');")).ShouldBe(1, "control: the work site");
    }

    // KioskShortCodeAllocator.FreeAsync in the scope of a tenant, inside a transaction of its own that ends without saving anything.
    private static async Task<string> FreeShortCodeAsync(TestDatabase database, TenantId tenant, params string[] candidates)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(Token);
        return await KioskShortCodeAllocator.FreeAsync(context, new ScriptedShortCodes(candidates), tenant, Token);
    }

    private static string Literal(TenantId tenant) => $"'{tenant.Value}'";

    private static async Task<int> IntAsync(SqlConnection connection, string sql) => (int)(await ScalarAsync(connection, sql))!;

    private static async Task<string> TextAsync(SqlConnection connection, string sql) => (string)(await ScalarAsync(connection, sql))!;

    private static async Task<byte[]> BytesAsync(SqlConnection connection, string sql) => (byte[])(await ScalarAsync(connection, sql))!;

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }

    /// <summary>A source of short codes that draws the given candidates in order and counts them; it fails after the last one.</summary>
    private sealed class ScriptedShortCodes(params string[] codes) : IKioskShortCodeSource
    {
        public int Drawn { get; private set; }

        public string Next() => Drawn < codes.Length
            ? codes[Drawn++]
            : throw new UnreachableException($"The scripted source drew all its {codes.Length} candidates and was asked for one more.");
    }
}
