using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// The signing step of 06 §8 and §9.1 (decided by the owner on 2026-11-29; resolutions of 17, 19 and 22-dic-2026; ADR-IMP-015): it creates or alters the
/// procedures of <c>retention</c> of the inventory, makes a new certificate for each certificate of the inventory, gives its user exactly the permissions of
/// the inventory, signs its procedures with it, throws its private key away and grants <c>EXECUTE</c> on each procedure to <c>jornada_retention_role</c>, all
/// in ONE transaction: either every procedure is signed again, or nothing changes and the deployment stops.
/// </summary>
/// <remarks>
/// <para>
/// Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. The names it writes into its
/// statements come only from the inventory, checked against a closed pattern (<see cref="RetentionInventory"/>), and are quoted.
/// </para>
/// <para>
/// <b>Secrets</b> (06 §8, condition 2; ADR-IMP-015): the password of each certificate is drawn by SQL Server (<c>CRYPT_GEN_RANDOM</c>) inside the batch that
/// creates it, signs and removes the private key: it never reaches this process, a log, the pipeline, the repository or Key Vault, and once the private key
/// is gone it protects nothing. A procedure that changes needs a new signature, so every run rotates every certificate (<c>PerDeployment</c>): the old
/// signatures, user and certificate are dropped first, so no permission of an earlier certificate survives.
/// </para>
/// <para>
/// <b>No silent repair</b> (TST-119 (g)): dropping a certificate also drops its signatures on any module and its user with every permission it held, so
/// it is dropped only when that erases nothing the inventory could not have given (<see cref="Inspect"/>):
/// </para>
/// <list type="bullet">
/// <item>a certificate of the inventory is rotated only if it signs nothing but procedures of the inventory in <c>retention</c> (its own, or one that the
/// inventory now gives to another of its certificates, which is created again and re-signed in this same step anyway), and its user (the one created from it) belongs to no role and holds nothing but permissions of its row or permissions a row may grant (below) on a table that some row of the inventory still names, so a row can shrink, go from columns to the whole table or be split, while a permission on any other table still keeps it (review of #515);</item>
/// <item>either kind is dropped only if nobody holds a grant on it or on its user, it belongs to <c>dbo</c> and its private key is gone (review of #515):
/// dropping it would erase each of them;</item>
/// <item>a certificate with the prefix that the inventory no longer lists is retired only if it signs nothing outside <c>retention</c>, and its user belongs to no role and holds only what a row of the inventory may grant (<c>SELECT</c>, <c>INSERT</c>, <c>UPDATE</c> or
/// <c>DELETE</c> on a table, by column only <c>SELECT</c> or <c>UPDATE</c>, granted without grant option) and never <c>UPDATE</c> or <c>DELETE</c> on an
/// append-only table. Each retirement is reported by the name of the certificate.</item>
/// </list>
/// <para>
/// A certificate of the inventory that is not rotated is reported (<see cref="RetentionSigning.NotRotated"/>) and fails the deployment by itself: its
/// procedures are not created again, so they could keep an earlier text under a signature that is still valid. Anything else is left untouched, so the
/// verification after this step (<see cref="RetentionSignatureReader"/>) names it and the deployment stops with its
/// evidence in place. Nor does the step ever drop a procedure, a grant or a signature that is not of the inventory. One exception is unavoidable:
/// re-creating a procedure of the inventory (<c>CREATE OR ALTER</c>) drops every signature on it, a foreign one too.
/// </para>
/// </remarks>
internal static class RetentionProceduresReader
{
    /// <summary>The role that runs the procedures (05 §4.4).</summary>
    public const string RetentionRole = "jornada_retention_role";

    /// <summary>Signs the procedures of the inventory whose objects exist, in one transaction on an open connection of the migrator.</summary>
    /// <param name="connection">An open connection of the migrator.</param>
    /// <param name="inventory">The inventory.</param>
    /// <param name="classification">The classification of the tables (a retired certificate whose user may change an append-only table is kept).</param>
    /// <param name="catalog">The tables of the database (a procedure whose objects do not exist yet is not deployed).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The procedures deployed and signed, and the certificates retired.</returns>
    public static async Task<RetentionSigning> ApplyAsync(
        SqlConnection connection,
        RetentionInventory inventory,
        TableClassification classification,
        IReadOnlyDictionary<string, TableShape> catalog,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentNullException.ThrowIfNull(catalog);

        var deployed = new List<string>();
        var retired = new List<string>();
        var notRotated = new List<string>();
        var evidence = new List<RetentionCertificateEvidence>();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Retired certificates: the prefix of the inventory, but no longer listed. Only a clean one goes; a tampered one stays for the verification.
        foreach (var name in await RetiredCertificatesAsync(connection, transaction, inventory, cancellationToken).ConfigureAwait(false))
        {
            var found = await Inspect(connection, transaction, name, cancellationToken).ConfigureAwait(false);
            if (found.IsRetirable(classification))
            {
                await RunAsync(connection, transaction, DropCertificate(name), cancellationToken).ConfigureAwait(false);
                retired.Add(name);
            }
        }

        foreach (var certificate in inventory.Certificates.Values.OrderBy(static certificate => certificate.Name, StringComparer.OrdinalIgnoreCase))
        {
            var found = await Inspect(connection, transaction, certificate.Name, cancellationToken).ConfigureAwait(false);
            if (!found.IsRotatable(certificate, inventory, classification))
            {
                notRotated.Add(certificate.Name); // tampered: left as it is with its procedures; the deployment stops on it
                continue;
            }

            await RunAsync(connection, transaction, DropCertificate(certificate.Name), cancellationToken).ConfigureAwait(false);
            if (!RetentionInventory.IsDeployable(certificate, catalog))
            {
                continue; // listed ahead of the block that creates its objects
            }

            var procedures = inventory.SignedBy(certificate.Name);
            foreach (var procedure in procedures)
            {
                await RunAsync(connection, transaction, inventory.Definitions[procedure.Name], cancellationToken).ConfigureAwait(false);
            }

            await RunAsync(connection, transaction, CreateAndSign(certificate, procedures), cancellationToken).ConfigureAwait(false);
            evidence.Add(await EvidenceAsync(connection, transaction, certificate.Name, procedures, cancellationToken).ConfigureAwait(false));
            foreach (var procedure in procedures)
            {
                await RunAsync(connection, transaction, $"GRANT EXECUTE ON {QuoteQualified(procedure.Name)} TO {Quote(RetentionRole)};", cancellationToken)
                    .ConfigureAwait(false);
                deployed.Add(procedure.Name);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new RetentionSigning(deployed, retired, notRotated, evidence);
    }

    // Drops every signature made with the certificate (on any module), then the user created from it (found by its sid, never by name) and the certificate.
    // Nothing when it does not exist. Called only after Inspect allowed it.
    private static string DropCertificate(string certificate) => $"""
        DECLARE @certificate sysname = N'{Literal(certificate)}';
        DECLARE @drop nvarchar(max) = N'';
        SELECT @drop += N'DROP SIGNATURE FROM ' + QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name) + N' BY CERTIFICATE ' + QUOTENAME(c.name) + N';'
        FROM sys.crypt_properties AS cp
        JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
        JOIN sys.objects AS o ON o.object_id = cp.major_id
        WHERE cp.class = 1 AND c.name = @certificate;
        IF @drop <> N'' EXEC (@drop);
        DECLARE @user sysname = (SELECT p.name FROM sys.certificates AS c JOIN sys.database_principals AS p ON p.sid = c.sid WHERE c.name = @certificate);
        DECLARE @quotedUser nvarchar(300) = QUOTENAME(@user);
        IF @user IS NOT NULL EXEC (N'DROP USER ' + @quotedUser + N';');
        DECLARE @quoted nvarchar(300) = QUOTENAME(@certificate);
        IF CERT_ID(@certificate) IS NOT NULL EXEC (N'DROP CERTIFICATE ' + @quoted + N';');
        """;

    // One batch: the password lives only in its variable. The user of the certificate keeps no CONNECT (it never logs in) and gets the permissions of the
    // inventory, nothing else; the private key is removed after signing, so nobody can sign anything else with it.
    private static string CreateAndSign(RetentionCertificate certificate, IReadOnlyList<RetentionProcedure> procedures)
    {
        var name = Quote(certificate.Name);
        var sql = new StringBuilder();
        sql.AppendLine("DECLARE @password nvarchar(200) = CONVERT(nvarchar(128), CRYPT_GEN_RANDOM(32), 2) + N'aA1!';");
        sql.AppendLine(CultureInfo.InvariantCulture, $"EXEC (N'CREATE CERTIFICATE {Literal(name)} AUTHORIZATION dbo ENCRYPTION BY PASSWORD = ''' + @password + N''' WITH SUBJECT = N''Jornada {Literal(Literal(certificate.Name))}'';');");
        sql.AppendLine(CultureInfo.InvariantCulture, $"CREATE USER {name} FROM CERTIFICATE {name};");
        sql.AppendLine(CultureInfo.InvariantCulture, $"REVOKE CONNECT FROM {name};");
        foreach (var permission in certificate.Permissions)
        {
            var columns = permission.Columns.Count == 0 ? string.Empty : " (" + string.Join(", ", permission.Columns.Select(Quote)) + ")";
            sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT {permission.Permission}{columns} ON {QuoteQualified(permission.Target)} TO {name};");
        }

        foreach (var procedure in procedures)
        {
            sql.AppendLine(CultureInfo.InvariantCulture, $"EXEC (N'ADD SIGNATURE TO {Literal(QuoteQualified(procedure.Name))} BY CERTIFICATE {Literal(name)} WITH PASSWORD = ''' + @password + N''';');");
        }

        sql.AppendLine(CultureInfo.InvariantCulture, $"ALTER CERTIFICATE {name} REMOVE PRIVATE KEY;");
        return sql.ToString();
    }

    private static async Task<List<string>> RetiredCertificatesAsync(
        SqlConnection connection, SqlTransaction transaction, RetentionInventory inventory, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM sys.certificates WHERE LEFT(name, LEN(@prefix)) = @prefix;";
        command.Parameters.AddWithValue("@prefix", RetentionInventory.CertificatePrefix);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            if (!inventory.Certificates.ContainsKey(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    // What dropping a certificate would erase: the modules it signs, its user's role memberships and permissions, and what is on the certificate itself:
    // grants on it or on its user (GRANT or WITH GRANT OPTION; a DENY reaches nothing), an owner other than dbo, and a private key still there.
    private static async Task<CertificateFootprint> Inspect(
        SqlConnection connection, SqlTransaction transaction, string certificate, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DECLARE @thumbprint varbinary(32), @sid varbinary(85);
            SELECT @thumbprint = thumbprint, @sid = sid FROM sys.certificates WHERE name = @certificate;
            DECLARE @user int = (SELECT principal_id FROM sys.database_principals WHERE sid = @sid);
            SELECT cp.class, ISNULL(OBJECT_SCHEMA_NAME(cp.major_id), N''), ISNULL(OBJECT_NAME(cp.major_id), N'')
            FROM sys.crypt_properties AS cp WHERE cp.thumbprint = @thumbprint;
            SELECT COUNT(*) FROM sys.database_role_members WHERE member_principal_id = @user;
            SELECT g.class, ISNULL(OBJECT_SCHEMA_NAME(g.major_id) + N'.' + OBJECT_NAME(g.major_id), N''), ISNULL(COL_NAME(g.major_id, NULLIF(g.minor_id, 0)), N''),
                   g.permission_name, g.state, ISNULL(o.type, '')
            FROM sys.database_permissions AS g
            LEFT JOIN sys.objects AS o ON g.class = 1 AND o.object_id = g.major_id
            WHERE g.grantee_principal_id = @user;
            SELECT (SELECT COUNT(*) FROM sys.database_permissions AS g
                    WHERE g.state IN ('G', 'W') AND ((g.class = 25 AND g.major_id = CERT_ID(@certificate)) OR (g.class = 4 AND g.major_id = @user))),
                   CASE WHEN EXISTS (SELECT 1 FROM sys.certificates WHERE name = @certificate AND principal_id <> USER_ID(N'dbo')) THEN 1 ELSE 0 END,
                   CASE WHEN EXISTS (SELECT 1 FROM sys.certificates WHERE name = @certificate AND pvt_key_encryption_type <> 'NA') THEN 1 ELSE 0 END;
            """;
        command.Parameters.AddWithValue("@certificate", certificate);
        var signed = new List<(int Class, string Schema, string Name)>();
        var permissions = new List<CertificatePermission>();
        int memberships;
        bool untouched;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                signed.Add((reader.GetByte(0), reader.GetString(1), reader.GetString(2)));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            memberships = reader.GetInt32(0);
            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                permissions.Add(new CertificatePermission(
                    reader.GetByte(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4).Trim(), reader.GetString(5).Trim()));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            untouched = reader.GetInt32(0) == 0 && reader.GetInt32(1) == 0 && reader.GetInt32(2) == 0;
        }

        return new CertificateFootprint(signed, memberships, permissions, untouched);
    }

    // The public identity of the certificate just made (PA-108): its thumbprint and serial number, read from the catalog. Never the password or a key.
    private static async Task<RetentionCertificateEvidence> EvidenceAsync(
        SqlConnection connection, SqlTransaction transaction, string certificate, IReadOnlyList<RetentionProcedure> procedures, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CONVERT(varchar(64), thumbprint, 2), cert_serial_number FROM sys.certificates WHERE name = @certificate;";
        command.Parameters.AddWithValue("@certificate", certificate);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new RetentionCertificateEvidence(certificate, reader.GetString(0), reader.GetString(1), [.. procedures.Select(static procedure => procedure.Name)]);
    }

    private static async Task RunAsync(SqlConnection connection, SqlTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = 300;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static string QuoteQualified(string name)
    {
        var (schema, table) = RetentionInventory.Split(name);
        return Quote(schema) + "." + Quote(table);
    }

    private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static string Literal(string text) => text.Replace("'", "''", StringComparison.Ordinal);

    private sealed record CertificatePermission(byte Class, string Target, string Column, string Permission, string State, string ObjectType);

    private sealed record CertificateFootprint(
        IReadOnlyList<(int Class, string Schema, string Name)> Signed, int Memberships, IReadOnlyList<CertificatePermission> Permissions, bool Untouched)
    {
        private static readonly string[] Operations = ["SELECT", "INSERT", "UPDATE", "DELETE"];

        // A certificate of the inventory: it signs only procedures of the inventory (its own, or one moved to another of its certificates), and its user
        // holds only permissions of its row, or permissions a row may grant on a table that some row of the inventory still names (the row may have grown,
        // shrunk, gone from columns to the whole table or been split; rotation re-creates the user with exactly the new row). A permission on a table that no
        // row names is not a shrink but a tamper, and keeps the certificate in place.
        public bool IsRotatable(RetentionCertificate certificate, RetentionInventory inventory, TableClassification classification)
        {
            var listed = inventory.Procedures.Values.Select(static procedure => RetentionInventory.Split(procedure.Name).Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var allowed = certificate.Permissions
                .SelectMany(static permission => permission.Columns.Count == 0
                    ? [(permission.Target, Column: string.Empty, permission.Permission)]
                    : permission.Columns.Select(column => (permission.Target, Column: column, permission.Permission)))
                .ToList();
            var targets = inventory.Certificates.Values.SelectMany(static row => row.Permissions).Select(static grant => grant.Target)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Untouched
                && Memberships == 0
                && Signed.All(module => module.Class == 1 && string.Equals(module.Schema, RetentionInventory.Schema, StringComparison.OrdinalIgnoreCase) && listed.Contains(module.Name))
                && Permissions.All(permission => permission.Class == 1 && permission.State == "G"
                    && (allowed.Any(grant => string.Equals(grant.Target, permission.Target, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(grant.Column, permission.Column, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(grant.Permission, permission.Permission, StringComparison.Ordinal))
                        || (IsGrantableByARow(permission, classification) && targets.Contains(permission.Target))));
        }

        // A retired certificate: it signs nothing outside retention, and its user holds only what a row of the inventory may grant, never UPDATE or DELETE
        // on an append-only table.
        public bool IsRetirable(TableClassification classification) =>
            Untouched
            && Memberships == 0
            && Signed.All(static module => module.Class == 1 && string.Equals(module.Schema, RetentionInventory.Schema, StringComparison.OrdinalIgnoreCase))
            && Permissions.All(permission => IsGrantableByARow(permission, classification));

        // What a row of the inventory may grant: SELECT, INSERT, UPDATE or DELETE on a table (by column only SELECT or UPDATE), granted without grant option,
        // never UPDATE or DELETE on an append-only table.
        private static bool IsGrantableByARow(CertificatePermission permission, TableClassification classification) =>
            permission.Class == 1 && permission.State == "G" && permission.ObjectType == "U"
            && Operations.Contains(permission.Permission, StringComparer.Ordinal)
            && (permission.Column.Length == 0 || permission.Permission is "SELECT" or "UPDATE")
            && !(permission.Permission is "UPDATE" or "DELETE"
                && classification.Rules.TryGetValue(permission.Target, out var rule) && rule.Class == TableClass.AppendOnly);
    }
}

/// <summary>What the signing step did.</summary>
/// <param name="Deployed">The procedures deployed and signed.</param>
/// <param name="Retired">The certificates with the prefix of the inventory that it no longer lists and that were dropped, by name (never data).</param>
/// <param name="NotRotated">The certificates of the inventory left as they were because dropping them would erase something outside their row, by name.</param>
/// <param name="Certificates">The evidence of each certificate made and signed (PA-108).</param>
public sealed record RetentionSigning(
    IReadOnlyList<string> Deployed, IReadOnlyList<string> Retired, IReadOnlyList<string> NotRotated, IReadOnlyList<RetentionCertificateEvidence> Certificates);

/// <summary>
/// The deployment evidence of one certificate (resolution of the owner of 23-dic-2026 on #515, PA-108): the rotation stays per deployment, and each
/// deployment records which certificate signed what. Public identity only: no password, no key, no personal data.
/// </summary>
/// <param name="Name">The name of the certificate.</param>
/// <param name="Thumbprint">Its public SHA-1 thumbprint (<c>sys.certificates.thumbprint</c>), in hex.</param>
/// <param name="SerialNumber">Its serial number (<c>sys.certificates.cert_serial_number</c>).</param>
/// <param name="Procedures">The procedures it signed.</param>
public sealed record RetentionCertificateEvidence(string Name, string Thumbprint, string SerialNumber, IReadOnlyList<string> Procedures);
