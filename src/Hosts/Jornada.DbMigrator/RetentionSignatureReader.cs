using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// The verification of the signatures of <c>retention</c> (06 §9.1; resolutions of the owner of 19 and 22-dic-2026; ADR-IMP-015; TST-119 (g) and (h)): the
/// last step of the migrator, after the last change of modules. It reads the catalog and compares it with the inventory and the classification; any
/// difference is a finding, and a finding stops the deployment (<see cref="RetentionSignatureException"/>, non-zero exit code), like the gate of RLS.
/// </summary>
/// <remarks>
/// <para>What it checks, in the words of 06 §9.1:</para>
/// <list type="bullet">
/// <item><b>The owner:</b> <c>retention</c> belongs to <c>jornada_retention_owner</c>, a user without login that is not <c>dbo</c>, belongs to no role, holds no
/// permission (not even <c>CONNECT</c>) and on which nobody holds any (<c>IMPERSONATE</c>, <c>CONTROL</c>, <c>ALTER</c>…); every object of the schema is his.</item>
/// <item><b>Expected signer and current signature:</b> each deployed procedure is signed by its certificate and by no other, the signature matches its current
/// definition (<c>IS_OBJECTSIGNED</c>; altering a procedure drops it), it has no <c>EXECUTE AS</c>, and the schema holds nothing else. The private key of
/// each certificate is gone.</item>
/// <item><b>Effective permissions and inventory:</b> the user of each certificate holds exactly the permissions of the inventory and belongs to no role; the
/// role holds exactly <c>EXECUTE</c> on each deployed procedure and, while the transitional difference of 06 §8 lasts, <c>SELECT</c>, <c>UPDATE</c> and
/// <c>DELETE</c> on each Suppressible table, and belongs to no role.</item>
/// <item><b>No residual grants:</b> no permission on a procedure or on the schema to any other principal, none <c>WITH GRANT OPTION</c>, and no certificate of
/// the inventory's prefix that the inventory does not list.</item>
/// <item><b>Nothing that reaches retention from the database level:</b> no principal but <c>dbo</c> holds a database-level permission of
/// <see cref="DatabaseWidePermissions"/> (each one runs, changes or takes the procedures, their schema, their owner or the certificates), and no principal but
/// <c>dbo</c> and the one deploying belongs to <c>db_owner</c>, <c>db_ddladmin</c> or <c>db_securityadmin</c>, which imply the same. The product grants none
/// of them: its only database-level grants are the defaults of SQL Server (<c>CONNECT</c> of each user, the two <c>VIEW ANY COLUMN … KEY DEFINITION</c> of
/// <c>public</c>), which reach nothing of <c>retention</c>.</item>
/// </list>
/// <para>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. It only reads the catalog.</para>
/// </remarks>
internal static class RetentionSignatureReader
{
    /// <summary>The owner of the schema (06 §8; resolution of the owner of 2026-12-17).</summary>
    public const string Owner = "jornada_retention_owner";

    private const string OwnerSql = """
        SELECT p.name, p.type, p.authentication_type, p.principal_id,
               (SELECT COUNT(*) FROM sys.database_role_members AS m WHERE m.member_principal_id = p.principal_id),
               (SELECT COUNT(*) FROM sys.database_permissions AS g WHERE g.grantee_principal_id = p.principal_id),
               (SELECT COUNT(*) FROM sys.database_permissions AS g WHERE g.class = 4 AND g.major_id = p.principal_id)
        FROM sys.schemas AS s
        JOIN sys.database_principals AS p ON p.principal_id = s.principal_id
        WHERE s.name = @schema;
        """;

    private const string ObjectsSql = """
        SELECT o.name, o.type, CASE WHEN o.principal_id IS NULL THEN 0 ELSE 1 END, m.execute_as_principal_id
        FROM sys.objects AS o
        LEFT JOIN sys.sql_modules AS m ON m.object_id = o.object_id
        WHERE o.schema_id = SCHEMA_ID(@schema) AND o.parent_object_id = 0;
        """;

    private const string SignaturesSql = """
        SELECT o.name, cp.crypt_type, c.name, IS_OBJECTSIGNED('OBJECT', o.object_id, 'certificate', cp.thumbprint)
        FROM sys.crypt_properties AS cp
        JOIN sys.objects AS o ON o.object_id = cp.major_id
        LEFT JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
        WHERE cp.class = 1 AND o.schema_id = SCHEMA_ID(@schema);
        """;

    private const string CertificatesSql = """
        SELECT c.name, c.pvt_key_encryption_type, u.name, u.type
        FROM sys.certificates AS c
        LEFT JOIN sys.database_principals AS u ON u.sid = c.sid
        WHERE LEFT(c.name, LEN(@prefix)) = @prefix;
        """;

    // The permissions held by a principal: class, object (schema.name, or the schema, or empty), column (empty for the whole object), permission, state.
    private const string PermissionsSql = """
        SELECT g.class_desc,
               CASE g.class WHEN 1 THEN OBJECT_SCHEMA_NAME(g.major_id) + N'.' + OBJECT_NAME(g.major_id) WHEN 3 THEN SCHEMA_NAME(g.major_id)
                            WHEN 4 THEN USER_NAME(g.major_id) ELSE N'' END,
               ISNULL(COL_NAME(g.major_id, NULLIF(g.minor_id, 0)), N''),
               g.permission_name, g.state
        FROM sys.database_permissions AS g
        WHERE g.grantee_principal_id = DATABASE_PRINCIPAL_ID(@principal);
        """;

    // The direct operations of the role on a Suppressible table while the transitional difference of 06 §8 lasts.
    private static readonly string[] TransitionalOperations = ["SELECT", "UPDATE", "DELETE"];

    private const string MembershipsSql = "SELECT COUNT(*) FROM sys.database_role_members WHERE member_principal_id = DATABASE_PRINCIPAL_ID(@principal);";

    // Grants on the objects or the schema of retention to anyone but the role, and any WITH GRANT OPTION.
    private const string ForeignGrantsSql = """
        SELECT USER_NAME(g.grantee_principal_id) + N': ' + g.permission_name + N' ' + g.state_desc + N' ON '
               + CASE g.class WHEN 3 THEN N'SCHEMA::' + SCHEMA_NAME(g.major_id) ELSE OBJECT_SCHEMA_NAME(g.major_id) + N'.' + OBJECT_NAME(g.major_id) END
        FROM sys.database_permissions AS g
        WHERE ((g.class = 3 AND g.major_id = SCHEMA_ID(@schema))
               OR (g.class = 1 AND OBJECTPROPERTY(g.major_id, 'SchemaId') = SCHEMA_ID(@schema)))
          AND (g.grantee_principal_id <> DATABASE_PRINCIPAL_ID(@role) OR g.class = 3 OR g.state = 'W');
        """;

    // Database-level permissions (class 0) that reach the objects of retention without naming them: EXECUTE runs every procedure; CONTROL, ALTER and
    // TAKE OWNERSHIP cover every object and schema; ALTER ANY SCHEMA alters or takes the schema; ALTER ANY USER, ALTER ANY ROLE and ALTER ANY APPLICATION
    // ROLE change the owner, the users of the certificates or the role; IMPERSONATE ANY USER (Azure SQL Database only) acts as the owner; ALTER ANY CERTIFICATE changes or drops the
    // certificates. Granted (with or without grant option) to anyone but dbo, each one is a finding; a DENY is not.
    internal static readonly string[] DatabaseWidePermissions =
    [
        "EXECUTE", "CONTROL", "ALTER", "TAKE OWNERSHIP", "ALTER ANY SCHEMA", "ALTER ANY USER", "ALTER ANY ROLE", "ALTER ANY APPLICATION ROLE",
        "IMPERSONATE ANY USER", "ALTER ANY CERTIFICATE",
    ];

    // The fixed roles whose members can do the same: db_owner everything, db_ddladmin alter or drop the procedures, db_securityadmin grant themselves anything.
    internal static readonly string[] DatabaseWideRoles = ["db_owner", "db_ddladmin", "db_securityadmin"];

    private const string DatabaseWideSql = """
        SELECT USER_NAME(g.grantee_principal_id) + N': ' + g.permission_name + N' ' + g.state_desc + N' ON DATABASE'
        FROM sys.database_permissions AS g
        WHERE g.class = 0 AND g.state IN ('G', 'W') AND g.grantee_principal_id <> USER_ID(N'dbo')
          AND g.permission_name IN (SELECT value FROM STRING_SPLIT(@permissions, N'|'));
        SELECT USER_NAME(m.member_principal_id) + N' belongs to ' + USER_NAME(m.role_principal_id)
        FROM sys.database_role_members AS m
        WHERE USER_NAME(m.role_principal_id) IN (SELECT value FROM STRING_SPLIT(@roles, N'|'))
          AND m.member_principal_id NOT IN (USER_ID(N'dbo'), DATABASE_PRINCIPAL_ID());
        """;

    /// <summary>Verifies and throws on any finding, or when the signing step left a certificate of the inventory as it was.</summary>
    /// <param name="connection">An open connection of the migrator.</param>
    /// <param name="inventory">The inventory.</param>
    /// <param name="classification">The classification of the tables.</param>
    /// <param name="catalog">The tables of the database.</param>
    /// <param name="notRotated">The certificates of the inventory the signing step did not rotate (<see cref="RetentionSigning.NotRotated"/>).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="RetentionSignatureException">The signatures, the permissions or the inventory do not match.</exception>
    public static async Task VerifyAsync(
        SqlConnection connection,
        RetentionInventory inventory,
        TableClassification classification,
        IReadOnlyDictionary<string, TableShape> catalog,
        IReadOnlyList<string> notRotated,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notRotated);
        var findings = notRotated
            .Select(static name => $"The certificate {name} of the inventory was not rotated: dropping it would erase something outside its row.")
            .Concat(await FindAsync(connection, inventory, classification, catalog, cancellationToken).ConfigureAwait(false))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (findings.Count > 0)
        {
            throw new RetentionSignatureException(findings);
        }
    }

    /// <summary>The findings, in a stable order (empty when everything matches).</summary>
    public static async Task<IReadOnlyList<string>> FindAsync(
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

        var findings = new List<string>();
        var deployable = inventory.Certificates.Values.Where(certificate => RetentionInventory.IsDeployable(certificate, catalog))
            .ToDictionary(static certificate => certificate.Name, StringComparer.OrdinalIgnoreCase);
        var expectedProcedures = inventory.Procedures.Values.Where(procedure => deployable.ContainsKey(procedure.Certificate))
            .ToDictionary(static procedure => RetentionInventory.Split(procedure.Name).Name, StringComparer.OrdinalIgnoreCase);

        await CheckOwnerAsync(connection, findings, cancellationToken).ConfigureAwait(false);
        await CheckObjectsAsync(connection, expectedProcedures, findings, cancellationToken).ConfigureAwait(false);
        await CheckDefinitionsAsync(connection, inventory, expectedProcedures, findings, cancellationToken).ConfigureAwait(false);
        await CheckSignaturesAsync(connection, expectedProcedures, findings, cancellationToken).ConfigureAwait(false);
        await CheckCertificatesAsync(connection, inventory, deployable, findings, cancellationToken).ConfigureAwait(false);

        foreach (var certificate in deployable.Values)
        {
            var expected = certificate.Permissions
                .SelectMany(static permission => permission.Columns.Count == 0
                    ? [Key("OBJECT_OR_COLUMN", permission.Target, string.Empty, permission.Permission, "G")]
                    : permission.Columns.Select(column => Key("OBJECT_OR_COLUMN", permission.Target, column, permission.Permission, "G")))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            await ComparePermissionsAsync(connection, certificate.Name, expected, $"the user of the certificate {certificate.Name}", findings, cancellationToken)
                .ConfigureAwait(false);
        }

        // 06 §8: only EXECUTE, procedure by procedure, plus the transitional SELECT, UPDATE and DELETE on the Suppressible tables while it lasts.
        var roleExpected = expectedProcedures.Values.Select(static procedure => Key("OBJECT_OR_COLUMN", procedure.Name, string.Empty, "EXECUTE", "G"))
            .Concat(classification.Rules.Values
                .Where(rule => rule.Class == TableClass.Suppressible && catalog.TryGetValue(rule.Table, out var shape) && !shape.IsHistory)
                .SelectMany(static rule => TransitionalOperations.Select(permission => Key("OBJECT_OR_COLUMN", rule.Table, string.Empty, permission, "G"))))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        await ComparePermissionsAsync(connection, RetentionProceduresReader.RetentionRole, roleExpected, "the role jornada_retention_role", findings, cancellationToken)
            .ConfigureAwait(false);

        await using (var command = Command(connection, ForeignGrantsSql))
        {
            command.Parameters.AddWithValue("@role", RetentionProceduresReader.RetentionRole);
            foreach (var grant in await ListAsync(command, cancellationToken).ConfigureAwait(false))
            {
                findings.Add($"Residual grant or delegation on retention: {grant}.");
            }
        }

        await using (var command = Command(connection, DatabaseWideSql))
        {
            command.Parameters.AddWithValue("@permissions", string.Join('|', DatabaseWidePermissions));
            command.Parameters.AddWithValue("@roles", string.Join('|', DatabaseWideRoles));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                findings.Add($"Database-level permission that reaches retention: {reader.GetString(0)}.");
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                findings.Add($"Membership that reaches retention: {reader.GetString(0)}.");
            }
        }

        return [.. findings.Order(StringComparer.Ordinal)];
    }

    private static async Task CheckOwnerAsync(SqlConnection connection, List<string> findings, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, OwnerSql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            findings.Add("The schema retention does not exist.");
            return;
        }

        var name = reader.GetString(0);
        if (!string.Equals(name, Owner, StringComparison.Ordinal))
        {
            findings.Add($"The schema retention belongs to {name}, not to {Owner}.");
            return;
        }

        // A user without login: type S (SQL user) with authentication NONE, never dbo (principal 1).
        if (reader.GetString(1).Trim() != "S" || reader.GetInt32(2) != 0 || reader.GetInt32(3) == 1)
        {
            findings.Add($"{Owner} is not a user without login distinct from dbo.");
        }

        if (reader.GetInt32(4) > 0)
        {
            findings.Add($"{Owner} belongs to a role.");
        }

        if (reader.GetInt32(5) > 0)
        {
            findings.Add($"{Owner} holds a permission (it must hold none, not even CONNECT).");
        }

        if (reader.GetInt32(6) > 0)
        {
            findings.Add($"Someone holds a permission on {Owner} (IMPERSONATE, CONTROL, ALTER or another).");
        }
    }

    // The text of each deployed procedure is the one the signing step runs, so a valid signature over an earlier or another text is a finding. Compared
    // after a normalization that only removes what editors, git and SQL Server change on their own: line endings (CRLF or CR to LF), trailing whitespace of
    // each line, trailing blank lines, and the header of the procedure, which SQL Server stores as "CREATE   PROCEDURE <name>" (the words OR ALTER blanked)
    // and is compared as "CREATE PROCEDURE <name>". Anything else, a comment included, counts.
    private static async Task CheckDefinitionsAsync(
        SqlConnection connection,
        RetentionInventory inventory,
        IReadOnlyDictionary<string, RetentionProcedure> expected,
        List<string> findings,
        CancellationToken cancellationToken)
    {
        foreach (var procedure in expected.Values)
        {
            await using var command = Command(connection, "SELECT OBJECT_DEFINITION(OBJECT_ID(@name));");
            command.Parameters.AddWithValue("@name", procedure.Name);
            var actual = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
            if (actual is not null
                && NormalizeDefinition(actual, procedure.Name) != NormalizeDefinition(inventory.Definitions[procedure.Name], procedure.Name))
            {
                findings.Add($"{procedure.Name} does not have the text the inventory deploys.");
            }
        }
    }

    internal static string NormalizeDefinition(string text, string procedure)
    {
        var lines = string.Join('\n', text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Select(static line => line.TrimEnd()))
            .TrimEnd('\n');
        var header = new Regex(@"\bCREATE\s+(?:OR\s+ALTER\s+)?PROCEDURE\s+" + Regex.Escape(procedure) + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        return header.Replace(lines, "CREATE PROCEDURE " + procedure, 1);
    }

    private static async Task CheckObjectsAsync(
        SqlConnection connection, Dictionary<string, RetentionProcedure> expected, List<string> findings, CancellationToken cancellationToken)
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = Command(connection, ObjectsSql))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var name = reader.GetString(0);
                present.Add(name);
                if (!expected.ContainsKey(name) || reader.GetString(1).Trim() != "P")
                {
                    findings.Add($"retention.{name} is not a procedure of the inventory.");
                    continue;
                }

                if (reader.GetInt32(2) == 1)
                {
                    findings.Add($"retention.{name} has an owner of its own instead of the owner of the schema.");
                }

                if (!reader.IsDBNull(3))
                {
                    findings.Add($"retention.{name} has EXECUTE AS (forbidden, 06 §8).");
                }
            }
        }

        foreach (var missing in expected.Keys.Where(name => !present.Contains(name)))
        {
            findings.Add($"retention.{missing} of the inventory does not exist.");
        }
    }

    private static async Task CheckSignaturesAsync(
        SqlConnection connection, Dictionary<string, RetentionProcedure> expected, List<string> findings, CancellationToken cancellationToken)
    {
        var valid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = Command(connection, SignaturesSql))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var name = reader.GetString(0);
                var certificate = reader.IsDBNull(2) ? null : reader.GetString(2);
                if (!expected.TryGetValue(name, out var procedure) || reader.GetString(1).Trim() != "SPVC"
                    || !string.Equals(certificate, procedure.Certificate, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add($"retention.{name} carries a signature that is not the one of its certificate in the inventory ({certificate ?? "an asymmetric key or an unknown certificate"}).");
                }
                else if (reader.IsDBNull(3) || reader.GetInt32(3) != 1)
                {
                    findings.Add($"retention.{name}: its signature does not match its current definition.");
                }
                else
                {
                    valid.Add(name);
                }
            }
        }

        foreach (var unsigned in expected.Keys.Where(name => !valid.Contains(name)))
        {
            findings.Add($"retention.{unsigned} is not signed by its certificate {expected[unsigned].Certificate}.");
        }
    }

    private static async Task CheckCertificatesAsync(
        SqlConnection connection,
        RetentionInventory inventory,
        Dictionary<string, RetentionCertificate> deployable,
        List<string> findings,
        CancellationToken cancellationToken)
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = Command(connection, CertificatesSql))
        {
            command.Parameters.AddWithValue("@prefix", RetentionInventory.CertificatePrefix);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var name = reader.GetString(0);
                present.Add(name);
                if (!inventory.Certificates.ContainsKey(name) || !deployable.ContainsKey(name))
                {
                    findings.Add($"The certificate {name} is not a deployed certificate of the inventory (residual).");
                    continue;
                }

                if (reader.GetString(1).Trim() != "NA")
                {
                    findings.Add($"The certificate {name} keeps its private key: it must be thrown away after signing.");
                }

                if (reader.IsDBNull(2) || !string.Equals(reader.GetString(2), name, StringComparison.OrdinalIgnoreCase) || reader.GetString(3).Trim() != "C")
                {
                    findings.Add($"The certificate {name} has no user of the same name created from it.");
                }
            }
        }

        foreach (var missing in deployable.Keys.Where(name => !present.Contains(name)))
        {
            findings.Add($"The certificate {missing} of the inventory does not exist.");
        }
    }

    private static async Task ComparePermissionsAsync(
        SqlConnection connection, string principal, HashSet<string> expected, string who, List<string> findings, CancellationToken cancellationToken)
    {
        var actual = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = Command(connection, PermissionsSql))
        {
            command.Parameters.AddWithValue("@principal", principal);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                actual.Add(Key(reader.GetString(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
            }
        }

        foreach (var extra in actual.Where(key => !expected.Contains(key)).Order(StringComparer.Ordinal))
        {
            findings.Add($"{who} holds a permission outside the inventory: {extra}.");
        }

        foreach (var missing in expected.Where(key => !actual.Contains(key)).Order(StringComparer.Ordinal))
        {
            findings.Add($"{who} lacks a permission of the inventory: {missing}.");
        }

        await using var memberships = Command(connection, MembershipsSql);
        memberships.Parameters.AddWithValue("@principal", principal);
        if ((int)(await memberships.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! > 0)
        {
            findings.Add($"{who} belongs to a role (its permissions would add to the inventory).");
        }
    }

    private static string Key(string kind, string target, string column, string permission, string state) =>
        $"{kind} {target}{(column.Length == 0 ? string.Empty : "(" + column + ")")} {permission.Trim()} {state.Trim()}";

    private static SqlCommand Command(SqlConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        if (sql.Contains("@schema", StringComparison.Ordinal))
        {
            command.Parameters.AddWithValue("@schema", RetentionInventory.Schema);
        }

        return command;
    }

    private static async Task<List<string>> ListAsync(SqlCommand command, CancellationToken cancellationToken)
    {
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
