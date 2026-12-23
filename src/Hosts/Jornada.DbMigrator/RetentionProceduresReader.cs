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
/// signatures, user and certificate are dropped first, so no permission of an earlier certificate survives. A certificate with the prefix of the inventory
/// that the inventory no longer lists is dropped the same way.
/// </para>
/// <para>
/// It never drops a procedure, a grant or a signature that is not of the inventory: those are what the verification after it must find
/// (<see cref="RetentionSignatureReader"/>), so a tampered database stops the deployment instead of being silently repaired.
/// </para>
/// </remarks>
internal static class RetentionProceduresReader
{
    /// <summary>The role that runs the procedures (05 §4.4).</summary>
    public const string RetentionRole = "jornada_retention_role";

    /// <summary>Signs the procedures of the inventory whose objects exist, in one transaction on an open connection of the migrator.</summary>
    /// <param name="connection">An open connection of the migrator.</param>
    /// <param name="inventory">The inventory.</param>
    /// <param name="catalog">The tables of the database (a procedure whose objects do not exist yet is not deployed).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The procedures deployed and signed.</returns>
    public static async Task<IReadOnlyList<string>> ApplyAsync(
        SqlConnection connection, RetentionInventory inventory, IReadOnlyDictionary<string, TableShape> catalog, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(catalog);

        var deployed = new List<string>();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Retired certificates: the prefix of the inventory, but no longer listed.
        foreach (var retired in await RetiredCertificatesAsync(connection, transaction, inventory, cancellationToken).ConfigureAwait(false))
        {
            await RunAsync(connection, transaction, DropCertificate(retired), cancellationToken).ConfigureAwait(false);
        }

        foreach (var certificate in inventory.Certificates.Values.OrderBy(static certificate => certificate.Name, StringComparer.OrdinalIgnoreCase))
        {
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
            foreach (var procedure in procedures)
            {
                await RunAsync(connection, transaction, $"GRANT EXECUTE ON {QuoteQualified(procedure.Name)} TO {Quote(RetentionRole)};", cancellationToken)
                    .ConfigureAwait(false);
                deployed.Add(procedure.Name);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return deployed;
    }

    // Drops every signature made with the certificate (on any module), then the user created from it and the certificate. Nothing when it does not exist.
    private static string DropCertificate(string certificate) => $"""
        DECLARE @certificate sysname = N'{Literal(certificate)}';
        DECLARE @drop nvarchar(max) = N'';
        SELECT @drop += N'DROP SIGNATURE FROM ' + QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name) + N' BY CERTIFICATE ' + QUOTENAME(c.name) + N';'
        FROM sys.crypt_properties AS cp
        JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
        JOIN sys.objects AS o ON o.object_id = cp.major_id
        WHERE cp.class = 1 AND c.name = @certificate;
        IF @drop <> N'' EXEC (@drop);
        DECLARE @quoted nvarchar(300) = QUOTENAME(@certificate);
        IF DATABASE_PRINCIPAL_ID(@certificate) IS NOT NULL EXEC (N'DROP USER ' + @quoted + N';');
        IF CERT_ID(@certificate) IS NOT NULL EXEC (N'DROP CERTIFICATE ' + @quoted + N';');
        """;

    // One batch: the password lives only in its variable. The user of the certificate keeps no CONNECT (it never logs in) and gets the permissions of the
    // inventory, nothing else; the private key is removed after signing, so nobody can sign anything else with it.
    private static string CreateAndSign(RetentionCertificate certificate, IReadOnlyList<RetentionProcedure> procedures)
    {
        var name = Quote(certificate.Name);
        var sql = new StringBuilder();
        sql.AppendLine("DECLARE @password nvarchar(200) = CONVERT(nvarchar(128), CRYPT_GEN_RANDOM(32), 2) + N'aA1!';");
        sql.AppendLine(CultureInfo.InvariantCulture, $"EXEC (N'CREATE CERTIFICATE {Literal(name)} ENCRYPTION BY PASSWORD = ''' + @password + N''' WITH SUBJECT = N''Jornada {Literal(Literal(certificate.Name))}'';');");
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
}
