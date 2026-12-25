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
/// role holds exactly <c>EXECUTE</c> on each deployed procedure and <c>SELECT</c>, <c>UPDATE</c> and <c>DELETE</c> on each table of the frozen transitional
/// list that is still Suppressible (PA-107, <see cref="PermissionScriptBuilder.TransitionalRetentionTables"/>, empty since part 33g-1f-2b: so no direct DML
/// on any table), and belongs to no role.</item>
/// <item><b>No residual grants:</b> no permission on a procedure or on the schema to any other principal, none <c>WITH GRANT OPTION</c>, and no certificate of
/// the inventory's prefix that the inventory does not list.</item>
/// <item><b>Nothing that reaches retention from the database level:</b> no principal but <c>dbo</c> holds a database-level permission of
/// <see cref="DatabaseWidePermissions"/> (each one runs, changes or takes the procedures, their schema, their owner or the certificates), and no principal but
/// <c>dbo</c> and the one deploying belongs to <c>db_owner</c>, <c>db_ddladmin</c>, <c>db_securityadmin</c> or <c>db_accessadmin</c>, which imply the same. The product grants none
/// of them: its only database-level grants are the defaults of SQL Server (<c>CONNECT</c> of each user, the two <c>VIEW ANY COLUMN … KEY DEFINITION</c> of
/// <c>public</c>), which reach nothing of <c>retention</c>.</item>
/// </list>
/// <para>
/// <b>Every path to <c>retention</c></b> (review of #515): what reaches the procedures, the certificates, the owner or the role, and where it is checked.
/// Each class of <c>sys.database_permissions</c> and each relation between principals that could reach them is in the table; the other classes (types,
/// assemblies, XML schema collections, Service Broker, full-text, symmetric and asymmetric keys) reach none of them.
/// </para>
/// <para>
/// <b>The closure of principals</b> (review of #515): the principals whose rights include running or changing <c>retention</c> are the role, every current
/// member of the role, the owner and the users of the certificates. Each way to act as a principal or to gain its rights (a class-4 grant on it, owning
/// it, a module that runs as it, a key or certificate mapped to it, a membership) is checked for every principal of the closure, and so is everything
/// they own, which a module <c>EXECUTE AS OWNER</c> could run as.
/// </para>
/// <para>
/// <b>The privileged context</b> (review of #515): <c>dbo</c>, the roles of <see cref="DatabaseWideRoles"/> and every member of them, nested roles and the one
/// deploying included, reach retention by what they are. Nobody may act as them: no module runs as one of them (by name, as <c>SELF</c> or as an
/// <c>OWNER</c> that is one of them), no key or certificate maps to one of them, and nobody holds a class-4 grant on one of them. The one deploying is
/// exempt only from the membership rule, never from these.
/// </para>
/// <para>
/// <b>No way to create such a module later</b> (review of #515): <c>ALTER</c>, <c>CONTROL</c> or <c>TAKE OWNERSHIP</c> on a schema or an object outside
/// <c>retention</c> whose effective owner reaches retention (a module created in a schema of <c>dbo</c> with <c>EXECUTE AS OWNER</c> runs as dbo; an
/// existing module of dbo can be altered into one; a schema transfer needs <c>ALTER</c> on the target schema) is a finding for anyone but <c>dbo</c> and the
/// one deploying, and so are the database-level permissions that create modules (<see cref="DatabaseWidePermissions"/>).
/// </para>
/// <list type="table">
/// <listheader><term>Path</term><description>Why it reaches retention, and the check</description></listheader>
/// <item><term>Class 0 (database)</term><description>a permission of <see cref="DatabaseWidePermissions"/> covers every object, schema, principal or
/// certificate, or creates a module that can run as another principal: none to anyone but <c>dbo</c>.</description></item>
/// <item><term>Class 1 (object) and 3 (schema)</term><description>a grant on a procedure or on <c>retention</c> runs or changes it: only the role's
/// <c>EXECUTE</c>, procedure by procedure, never with grant option. Elsewhere, <c>ALTER</c>, <c>CONTROL</c> or <c>TAKE OWNERSHIP</c> on a schema or an
/// object owned by a principal that reaches retention lets the grantee create or alter a module that runs as that owner: none to anyone but <c>dbo</c> and
/// the one deploying.</description></item>
/// <item><term>Class 4 (database principal)</term><description><c>ALTER</c>, <c>CONTROL</c> or <c>TAKE OWNERSHIP</c> on the role adds members to it;
/// <c>IMPERSONATE</c>, <c>CONTROL</c> or <c>ALTER</c> on a member, the owner or the user of a certificate acts as them or changes them: no grant at all
/// on any principal of the closure, nor on <c>dbo</c> or a member of a fixed role.</description></item>
/// <item><term>Class 25 (certificate)</term><description><c>CONTROL</c> or <c>ALTER</c> on a certificate of the prefix changes or drops it: no grant at all
/// on any of them.</description></item>
/// <item><term>Members of the role</term><description>a member runs the procedures: only users (SQL, Windows or Entra; the identity of the retention host,
/// added by the IaC), each belonging to no other role, so no role, application role, group or user of a certificate, and no identity of another
/// host.</description></item>
/// <item><term>Fixed roles</term><description>members of <see cref="DatabaseWideRoles"/> hold class-0 permissions of the list: nobody but <c>dbo</c> and the
/// one deploying.</description></item>
/// <item><term>Owners</term><description>the owner of a securable controls it: the schema belongs to <c>jornada_retention_owner</c> and no procedure has
/// an owner of its own; the role and every certificate of the prefix belong to <c>dbo</c>.</description></item>
/// <item><term>What the principals of the closure own</term><description>a schema or a module of the owner elsewhere would chain to the procedures
/// without any permission on them, and a module <c>EXECUTE AS OWNER</c> in a schema of a member runs as the member: none of them owns any schema, object,
/// role, certificate or key but the owner's <c>retention</c>.</description></item>
/// <item><term>Keys and certificates mapped to a principal</term><description>a module signed by a key or certificate mapped to a principal gets its
/// permissions: none is mapped to a principal of the closure or of the privileged context but the certificates of the prefix to their own
/// users.</description></item>
/// <item><term>Signatures by a certificate of the prefix elsewhere</term><description>a module signed by one gets its user's permissions: none outside
/// <c>retention</c>, and no countersignature.</description></item>
/// <item><term><c>EXECUTE AS</c></term><description>a module (T-SQL, CLR or the activation of a queue) that runs as a principal of the closure or of the
/// privileged context, by name, as <c>SELF</c> or as <c>OWNER</c>, reaches what it reaches: none, anywhere (and none in <c>retention</c> at
/// all).</description></item>
/// <item><term>The role and the users of the certificates as grantees</term><description>compared exactly with the inventory, in every class, and they
/// belong to no role.</description></item>
/// </list>
/// <para>
/// <b>A <c>DENY</c> is not a reach</b> (resolution of the owner of 23-dic-2026 on #515): every check of a principal other than the role and the users of the
/// certificates counts only <c>GRANT</c> and <c>GRANT_WITH_GRANT_OPTION</c> (<c>state</c> G or W). The role and the users of the certificates are the
/// exception: they are compared with the inventory state included, so a <c>DENY</c> to them is a difference (it would break a procedure), not a reach.
/// </para>
/// <para>
/// Out of scope, because they are not in the database: logins and server-level permissions (in Azure SQL Database the server administrator is
/// <c>dbo</c>) and the IaC that adds the identities to the roles.
/// </para>
/// <para>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. It only reads the catalog.</para>
/// </remarks>
internal static class RetentionSignatureReader
{
    /// <summary>The owner of the schema (06 §8; resolution of the owner of 2026-12-17).</summary>
    public const string Owner = "jornada_retention_owner";

    private const string OwnerSql = """
        SELECT p.name, p.type, p.authentication_type, p.principal_id,
               (SELECT COUNT(*) FROM sys.database_role_members AS m WHERE m.member_principal_id = p.principal_id),
               (SELECT COUNT(*) FROM sys.database_permissions AS g WHERE g.grantee_principal_id = p.principal_id AND g.state IN ('G', 'W')),
               (SELECT COUNT(*) FROM sys.database_permissions AS g WHERE g.class = 4 AND g.major_id = p.principal_id AND g.state IN ('G', 'W'))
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
          AND g.state IN ('G', 'W')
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
        // Each creates a module that can run as another principal (EXECUTE AS on a procedure, a function, a CLR module, the activation of a queue or a
        // database DDL trigger): in a schema of the privileged context it would run as dbo. A view, a synonym, a type, a default or a rule cannot.
        "CREATE PROCEDURE", "CREATE FUNCTION", "CREATE ASSEMBLY", "CREATE QUEUE", "ALTER ANY DATABASE DDL TRIGGER",
    ];

    // The fixed roles whose members can do the same: db_owner everything, db_ddladmin alter or drop the procedures, db_securityadmin grant themselves anything,
    // db_accessadmin ALTER ANY USER.
    internal static readonly string[] DatabaseWideRoles = ["db_owner", "db_ddladmin", "db_securityadmin", "db_accessadmin"];

    // Every other path of the table in the remarks, over the closure of principals (the role, its members, the owner and the users of the certificates):
    // grants on them and on the certificates, members of the role, owners, what they own, keys mapped to them, signatures by the certificates outside
    // retention, and modules that run as them, EXECUTE AS OWNER included.
    private const string PathsSql = """
        SET NOCOUNT ON;
        DECLARE @dbo int = USER_ID(N'dbo'), @roleId int = DATABASE_PRINCIPAL_ID(@role), @ownerId int = DATABASE_PRINCIPAL_ID(@owner);
        DECLARE @certificates TABLE (name sysname, owner_id int, user_id int, thumbprint varbinary(32));
        INSERT INTO @certificates
        SELECT c.name, c.principal_id, u.principal_id, c.thumbprint
        FROM sys.certificates AS c LEFT JOIN sys.database_principals AS u ON u.sid = c.sid
        WHERE LEFT(c.name, LEN(@prefix)) = @prefix;
        -- The closure: the principals whose rights include running or changing retention. @core are the role, the owner and the users of the
        -- certificates; the members of the role run the procedures too, so @principals adds them (review of #515).
        DECLARE @core TABLE (principal_id int);
        INSERT INTO @core SELECT @roleId UNION SELECT @ownerId UNION SELECT user_id FROM @certificates WHERE user_id IS NOT NULL;
        DECLARE @principals TABLE (principal_id int);
        INSERT INTO @principals SELECT principal_id FROM @core UNION SELECT member_principal_id FROM sys.database_role_members WHERE role_principal_id = @roleId;
        -- The privileged context: dbo, the fixed roles that reach everything and every member of them, nested roles included, the one deploying too.
        -- Acting as any of them reaches retention, so nothing may run as them or impersonate, control or alter them (review of #515).
        DECLARE @privileged TABLE (principal_id int);
        WITH fixed AS (SELECT DATABASE_PRINCIPAL_ID(value) AS principal_id FROM STRING_SPLIT(@roles, N'|')),
             members AS (SELECT m.member_principal_id AS principal_id FROM sys.database_role_members AS m WHERE m.role_principal_id IN (SELECT principal_id FROM fixed)
                         UNION ALL
                         SELECT m.member_principal_id FROM sys.database_role_members AS m JOIN members AS x ON m.role_principal_id = x.principal_id)
        INSERT INTO @privileged SELECT @dbo UNION SELECT principal_id FROM fixed WHERE principal_id IS NOT NULL UNION SELECT principal_id FROM members
        OPTION (MAXRECURSION 32);
        DECLARE @reach TABLE (principal_id int);
        INSERT INTO @reach SELECT principal_id FROM @principals UNION SELECT principal_id FROM @privileged;

        SELECT N'Grant on a principal of retention: ' + USER_NAME(g.grantee_principal_id) + N': ' + g.permission_name + N' ' + g.state_desc
               + N' ON ' + USER_NAME(g.major_id) + N'.'
        FROM sys.database_permissions AS g
        WHERE g.class = 4 AND g.major_id IN (SELECT principal_id FROM @principals) AND g.major_id <> @ownerId AND g.state IN ('G', 'W')
        UNION ALL
        SELECT N'Grant on a privileged principal: ' + USER_NAME(g.grantee_principal_id) + N': ' + g.permission_name + N' ' + g.state_desc
               + N' ON ' + USER_NAME(g.major_id) + N'.'
        FROM sys.database_permissions AS g
        WHERE g.class = 4 AND g.major_id IN (SELECT principal_id FROM @privileged) AND g.major_id NOT IN (SELECT principal_id FROM @principals) AND g.state IN ('G', 'W')
        UNION ALL
        SELECT N'Grant on a securable owned by a principal that reaches retention: ' + USER_NAME(g.grantee_principal_id) + N': ' + g.permission_name + N' '
               + g.state_desc + N' ON ' + CASE WHEN g.class = 3 THEN N'SCHEMA::' + s.name COLLATE DATABASE_DEFAULT
                                               ELSE s.name COLLATE DATABASE_DEFAULT + N'.' + o.name COLLATE DATABASE_DEFAULT END + N'.'
        FROM sys.database_permissions AS g
        LEFT JOIN sys.objects AS o ON g.class = 1 AND o.object_id = g.major_id
        JOIN sys.schemas AS s ON s.schema_id = CASE WHEN g.class = 3 THEN g.major_id ELSE o.schema_id END
        WHERE g.class IN (1, 3) AND g.state IN ('G', 'W') AND g.permission_name IN (N'ALTER', N'CONTROL', N'TAKE OWNERSHIP')
          AND s.schema_id <> SCHEMA_ID(@schema) AND g.grantee_principal_id NOT IN (@dbo, DATABASE_PRINCIPAL_ID())
          AND COALESCE(o.principal_id, s.principal_id) IN (SELECT principal_id FROM @reach)
        UNION ALL
        SELECT N'Grant on a certificate of retention: ' + USER_NAME(g.grantee_principal_id) + N': ' + g.permission_name + N' ' + g.state_desc
               + N' ON CERTIFICATE::' + c.name COLLATE DATABASE_DEFAULT + N'.'
        FROM sys.database_permissions AS g JOIN sys.certificates AS c ON c.certificate_id = g.major_id
        WHERE g.class = 25 AND c.thumbprint IN (SELECT thumbprint FROM @certificates) AND g.state IN ('G', 'W')
        UNION ALL
        SELECT N'Unexpected member of ' + @role + N': ' + p.name COLLATE DATABASE_DEFAULT + N' (' + p.type_desc COLLATE DATABASE_DEFAULT + N').'
        FROM sys.database_role_members AS m JOIN sys.database_principals AS p ON p.principal_id = m.member_principal_id
        WHERE m.role_principal_id = @roleId AND (p.type NOT IN ('S', 'U', 'E') OR p.principal_id IN (SELECT principal_id FROM @core))
        UNION ALL
        SELECT N'Unexpected member of ' + @role + N': ' + USER_NAME(m.member_principal_id) + N' (it also belongs to ' + USER_NAME(o.role_principal_id) + N').'
        FROM sys.database_role_members AS m JOIN sys.database_role_members AS o ON o.member_principal_id = m.member_principal_id
        WHERE m.role_principal_id = @roleId AND o.role_principal_id <> @roleId
        UNION ALL
        SELECT @role + N' belongs to ' + ISNULL(USER_NAME(p.owning_principal_id), N'nobody') + N', not to dbo.'
        FROM sys.database_principals AS p WHERE p.principal_id = @roleId AND ISNULL(p.owning_principal_id, 0) <> @dbo
        UNION ALL
        SELECT N'The certificate ' + name COLLATE DATABASE_DEFAULT + N' belongs to ' + ISNULL(USER_NAME(owner_id), N'nobody') + N', not to dbo.'
        FROM @certificates WHERE ISNULL(owner_id, 0) <> @dbo
        UNION ALL
        SELECT USER_NAME(s.principal_id) + N' owns the schema ' + s.name COLLATE DATABASE_DEFAULT + N'.'
        FROM sys.schemas AS s WHERE s.principal_id IN (SELECT principal_id FROM @principals) AND NOT (s.name = @schema AND s.principal_id = @ownerId)
        UNION ALL
        SELECT USER_NAME(o.principal_id) + N' owns ' + OBJECT_SCHEMA_NAME(o.object_id) + N'.' + o.name COLLATE DATABASE_DEFAULT + N'.'
        FROM sys.objects AS o WHERE o.principal_id IN (SELECT principal_id FROM @principals)
        UNION ALL
        SELECT USER_NAME(p.owning_principal_id) + N' owns the principal ' + p.name COLLATE DATABASE_DEFAULT + N'.'
        FROM sys.database_principals AS p WHERE p.owning_principal_id IN (SELECT principal_id FROM @principals)
        UNION ALL
        SELECT USER_NAME(k.principal_id) + N' owns the key or certificate ' + k.name COLLATE DATABASE_DEFAULT + N'.'
        FROM (SELECT name, principal_id FROM sys.certificates UNION ALL SELECT name, principal_id FROM sys.asymmetric_keys
              UNION ALL SELECT name, principal_id FROM sys.symmetric_keys) AS k
        WHERE k.principal_id IN (SELECT principal_id FROM @principals)
        UNION ALL
        SELECT N'The key or certificate ' + k.name COLLATE DATABASE_DEFAULT + N' maps to ' + p.name COLLATE DATABASE_DEFAULT + N', a principal that reaches retention.'
        FROM (SELECT name, sid, thumbprint FROM sys.certificates UNION ALL SELECT name, sid, thumbprint FROM sys.asymmetric_keys) AS k
        JOIN sys.database_principals AS p ON p.sid = k.sid
        WHERE p.principal_id IN (SELECT principal_id FROM @reach) AND k.thumbprint NOT IN (SELECT thumbprint FROM @certificates)
        UNION ALL
        SELECT N'The certificate ' + c.name COLLATE DATABASE_DEFAULT + N' signs ' + ISNULL(OBJECT_SCHEMA_NAME(cp.major_id) + N'.' + OBJECT_NAME(cp.major_id), cp.class_desc COLLATE DATABASE_DEFAULT)
               + N' outside retention or countersigns it.'
        FROM sys.crypt_properties AS cp JOIN @certificates AS c ON c.thumbprint = cp.thumbprint
        WHERE cp.class <> 1 OR cp.crypt_type <> 'SPVC' OR OBJECTPROPERTY(cp.major_id, 'SchemaId') <> SCHEMA_ID(@schema)
        UNION ALL
        SELECT ISNULL(OBJECT_SCHEMA_NAME(m.object_id) + N'.', N'') + ISNULL(OBJECT_NAME(m.object_id), N'(a database trigger)') + N' runs as '
               + USER_NAME(m.principal_id) + N' (EXECUTE AS).'
        FROM (SELECT x.object_id, CASE WHEN x.execute_as_principal_id = -2 THEN COALESCE(o.principal_id, s.principal_id) ELSE x.execute_as_principal_id END
              FROM (SELECT object_id, execute_as_principal_id FROM sys.sql_modules UNION ALL SELECT object_id, execute_as_principal_id FROM sys.assembly_modules
                    UNION ALL SELECT object_id, execute_as_principal_id FROM sys.service_queues) AS x
              LEFT JOIN sys.objects AS o ON o.object_id = x.object_id LEFT JOIN sys.schemas AS s ON s.schema_id = o.schema_id) AS m (object_id, principal_id)
        WHERE m.principal_id IN (SELECT principal_id FROM @reach);
        """;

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

        // 06 §8: only EXECUTE, procedure by procedure, plus the transitional SELECT, UPDATE and DELETE on the frozen list ∩ Suppressible (PA-107), empty since
        // part 33g-1f-2b: a direct grant given back by hand on any table is a finding.
        var roleExpected = expectedProcedures.Values.Select(static procedure => Key("OBJECT_OR_COLUMN", procedure.Name, string.Empty, "EXECUTE", "G"))
            .Concat(classification.Rules.Values
                .Where(rule => PermissionScriptBuilder.HasTransitionalGrant(rule) && catalog.TryGetValue(rule.Table, out var shape) && !shape.IsHistory)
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

        await using (var command = Command(connection, PathsSql))
        {
            command.Parameters.AddWithValue("@prefix", RetentionInventory.CertificatePrefix);
            command.Parameters.AddWithValue("@role", RetentionProceduresReader.RetentionRole);
            command.Parameters.AddWithValue("@owner", Owner);
            command.Parameters.AddWithValue("@roles", string.Join('|', DatabaseWideRoles));
            findings.AddRange(await ListAsync(command, cancellationToken).ConfigureAwait(false));
        }

        return [.. findings.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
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
