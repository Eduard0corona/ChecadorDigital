using System.Globalization;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;
using Pair = (string Column, string Value);

namespace Jornada.IntegrationTests;

/// <summary>
/// The tables of the daily anchor (BLK-F1-015 part 15b; 06 ENT-DailyAnchor, ENT-DailyMerkleRoot): of an anchor only its verification changes, its roots
/// are append-only (TST-046), and their check constraints tie each blob path to its tenant, its day and its employer whoever writes them, so a row never
/// points at the blob that another tenant, another day or another employer anchored (05 §5.6).
/// </summary>
public sealed class AnchorSchemaTests(SqlServerFixture sql)
{
    private static readonly DateOnly Day = new(2027, 1, 15);

    private static readonly Guid Employer = Guid.CreateVersion7();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_an_anchor_only_its_verification_changes_and_its_roots_are_append_only()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await TestDatabase.AddDailyAnchorAsync(database.ConnectionString, TestDatabase.TenantA, Day, Employer);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var round = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            var day = Day.AddDays(++round);
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, AnchorOf(day))).ShouldBe(1, $"control: {role} writes the anchor of a day");
                (await AppendOnlyTests.ExecuteAsync(connection, RootOf(day, Employer))).ShouldBe(1, $"control: {role} writes the root of an employer");
                (await AppendOnlyTests.ExecuteAsync(
                    connection, $"UPDATE integ.DailyAnchor SET VerificationStatus = 'Ok', VerifiedAtUtc = SYSUTCDATETIME() WHERE AnchorDate = {Text(day)};"))
                    .ShouldBe(1, $"control: {role} records the verification");

                foreach (var column in new[]
                {
                    "TenantId", "AnchorDate", "AnchorSha256", "PrevAnchorSha256", "TenantRoot", "AuditSeq", "AuditEntryHash", "LeafTotal", "BlobPath",
                    "BlobVersionId", "BlobETag", "GeneratedAtUtc", "Generator",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE integ.DailyAnchor SET {column} = {column};")))
                        .Number.ShouldBe(230, $"{role}: the content of an anchor is not a column the application may update: {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM integ.DailyAnchor;"))).Number
                    .ShouldBe(229, $"{role}: an anchor is never deleted");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.DailyMerkleRoot SET LeafCount = LeafCount;"))).Number
                    .ShouldBe(229, $"{role}: UPDATE of a root is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM integ.DailyMerkleRoot;"))).Number
                    .ShouldBe(229, $"{role}: DELETE of a root is denied");
            }
        }

        foreach (var (column, value) in new[]
        {
            ("AnchorSha256", "CRYPT_GEN_RANDOM(32)"), ("PrevAnchorSha256", "CRYPT_GEN_RANDOM(32)"), ("TenantRoot", "CRYPT_GEN_RANDOM(32)"), ("BlobETag", "'other'"),
            ("BlobVersionId", "'other'"), ("Generator", "'Jornada.Worker/9.9.9'"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE integ.DailyAnchor SET {column} = {value};"))).Number
                .ShouldBe(51001, $"the trigger stops even the owner: what the anchor says never changes ({column})");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.DailyMerkleRoot SET MerkleRoot = CRYPT_GEN_RANDOM(32);")))
            .Number.ShouldBe(51000, "the trigger stops even the owner: a root never changes");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM integ.DailyMerkleRoot;"))).Number
            .ShouldBe(51000, "nor is it deleted");
        (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.DailyAnchor SET VerificationStatus = 'Mismatch', VerifiedAtUtc = SYSUTCDATETIME();"))
            .ShouldBe(3, "control: the owner, like the application, records a verification");

        (await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM integ.DailyAnchor;")).ShouldBe(3, "nothing deleted: the one seeded and the two written");
        (await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM integ.DailyMerkleRoot;")).ShouldBe(3);
        (await ScalarAsync<int>(connection, $"SELECT COUNT(*) FROM integ.DailyAnchor WHERE BlobPath = '{TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, Day)}';"))
            .ShouldBe(1, "the content is the one written");
    }

    [Fact]
    public async Task ADR_IMP_009_each_blob_path_names_its_tenant_day_and_employer_and_a_root_hangs_only_from_an_anchor_of_its_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await TestDatabase.AddDailyAnchorAsync(database.ConnectionString, TestDatabase.TenantA, Day, Employer);
        await TestDatabase.AddDailyAnchorAsync(database.ConnectionString, TestDatabase.TenantB, Day.AddDays(1), Employer);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var tenant = TestDatabase.TenantA.Value;
        var other = TestDatabase.TenantB.Value;
        var next = Day.AddDays(2);
        var later = Day.AddDays(3);
        var employer = Guid.CreateVersion7();

        (await AppendOnlyTests.ExecuteAsync(connection, AnchorOf(next))).ShouldBe(1, "control: the anchor of another day");
        (await AppendOnlyTests.ExecuteAsync(connection, RootOf(next, employer))).ShouldBe(1, "control: the root of another employer that day");
        (await ScalarAsync<string>(connection, $"SELECT VerificationStatus FROM integ.DailyAnchor WHERE AnchorDate = {Text(next)};"))
            .ShouldBe("Pending", "DF_DailyAnchor_VerificationStatus: an anchor is written before it is verified");

        foreach (var (statement, constraint) in new[]
        {
            (AnchorOf(later, ("BlobPath", Quoted(TestDatabase.AnchorBlobPath(other, later)))), "CK_DailyAnchor_BlobPath: the blob of another tenant"),
            (AnchorOf(later, ("BlobPath", Quoted(TestDatabase.AnchorBlobPath(tenant, next)))), "CK_DailyAnchor_BlobPath: the blob of another day"),
            (AnchorOf(later, ("BlobPath", Quoted(TestDatabase.AnchorBlobPath(tenant, later).ToUpperInvariant()))), "CK_DailyAnchor_BlobPath, case-sensitive"),
            (AnchorOf(later, ("BlobPath", Quoted(TestDatabase.AnchorBlobPath(tenant, later) + " "))), "CK_DailyAnchor_BlobPath: not one byte more"),
            (AnchorOf(later, ("BlobPath", Quoted(TestDatabase.AnchorBlobPath(tenant, later).Replace("anchors/v1/", "anchors/v2/", StringComparison.Ordinal)))),
                "CK_DailyAnchor_BlobPath: the path of jornada-anchor/v1"),
            (AnchorOf(later, ("VerificationStatus", "'ok'"), ("VerifiedAtUtc", "SYSUTCDATETIME()")), "CK_DailyAnchor_VerificationStatus, case-sensitive"),
            (AnchorOf(later, ("VerificationStatus", "'Ok'")), "CK_DailyAnchor_Verified: verified, but not when"),
            (AnchorOf(later, ("VerifiedAtUtc", "SYSUTCDATETIME()")), "CK_DailyAnchor_Verified: pending, but verified at a time"),
            (AnchorOf(later, ("AuditSeq", "-1")), "CK_DailyAnchor_AuditSeq"),
            (AnchorOf(later, ("LeafTotal", "-1")), "CK_DailyAnchor_LeafTotal"),
            (AnchorOf(next), "PK_DailyAnchor: one anchor per tenant and day"),
            (RootOf(next, Employer, ("LeafCount", "-1")), "CK_DailyMerkleRoot_LeafCount"),
            (RootOf(next, Employer, ("LeavesBlobPath", Quoted(TestDatabase.LeavesBlobPath(tenant, next, employer)))),
                "CK_DailyMerkleRoot_LeavesBlobPath: the leaves of another employer"),
            (RootOf(next, Employer, ("LeavesBlobPath", Quoted(TestDatabase.LeavesBlobPath(other, next, Employer)))),
                "CK_DailyMerkleRoot_LeavesBlobPath: the leaves of another tenant"),
            (RootOf(next, Employer, ("LeavesBlobPath", Quoted(TestDatabase.LeavesBlobPath(tenant, Day, Employer)))),
                "CK_DailyMerkleRoot_LeavesBlobPath: the leaves of another day"),
            (RootOf(next, employer), "PK_DailyMerkleRoot: one root per employer and day"),
            (RootOf(later, Employer), "FK_DailyMerkleRoot_DailyAnchor: a root without its anchor"),
            (RootOf(Day.AddDays(1), Employer), "FK_DailyMerkleRoot_DailyAnchor: the day of the anchor of another tenant"),
        })
        {
            // Every CHECK and every FK give 547: the name in the message says which one rejected the row, so each case proves its own constraint.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(constraint.StartsWith("PK_", StringComparison.Ordinal) ? 2627 : 547, constraint);
            exception.Message.ShouldContain(constraint.Split(':', ',')[0], Case.Sensitive, constraint);
        }

        (await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM integ.DailyAnchor;")).ShouldBe(2, "only the seeded anchor and the control of this tenant");
        (await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM integ.DailyMerkleRoot;")).ShouldBe(2);
    }

    private static string AnchorOf(DateOnly day, params Pair[] overrides) => Insert(
        "DailyAnchor",
        [
            ("TenantId", Quoted(TestDatabase.TenantA.Value.ToString())), ("AnchorDate", Text(day)), ("AnchorSha256", "CRYPT_GEN_RANDOM(32)"),
            ("PrevAnchorSha256", "CRYPT_GEN_RANDOM(32)"), ("TenantRoot", "CRYPT_GEN_RANDOM(32)"), ("AuditSeq", "7"), ("AuditEntryHash", "CRYPT_GEN_RANDOM(32)"),
            ("LeafTotal", "1"), ("BlobPath", Quoted(TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, day))), ("BlobVersionId", "'2027-01-16T00:10:42.1234567Z'"),
            ("BlobETag", "'\"0x8DD35A1B2C3D4E5\"'"), ("GeneratedAtUtc", "SYSUTCDATETIME()"), ("Generator", "'Jornada.Worker/1.0.0'"),
        ],
        overrides);

    private static string RootOf(DateOnly day, Guid employer, params Pair[] overrides) => Insert(
        "DailyMerkleRoot",
        [
            ("TenantId", Quoted(TestDatabase.TenantA.Value.ToString())), ("AnchorDate", Text(day)), ("EmployerId", Quoted(employer.ToString())), ("LeafCount", "1"),
            ("MerkleRoot", "CRYPT_GEN_RANDOM(32)"), ("LeavesBlobPath", Quoted(TestDatabase.LeavesBlobPath(TestDatabase.TenantA.Value, day, employer))),
            ("LeavesSha256", "CRYPT_GEN_RANDOM(32)"), ("CreatedAtUtc", "SYSUTCDATETIME()"),
        ],
        overrides);

    // An INSERT of one row into a table of integ: its defaults, with the overrides replacing or adding columns.
    private static string Insert(string table, Pair[] defaults, Pair[] overrides)
    {
        var values = defaults.ToDictionary(static pair => pair.Column, static pair => pair.Value, StringComparer.Ordinal);
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO integ.{table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static string Text(DateOnly day) => $"'{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}'";

    private static string Quoted(string value) => $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";

    private static async Task<T> ScalarAsync<T>(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (T)(await command.ExecuteScalarAsync(Token))!;
    }
}
