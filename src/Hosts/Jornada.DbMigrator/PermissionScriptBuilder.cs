using System.Globalization;
using System.Text;

namespace Jornada.DbMigrator;

/// <summary>
/// Writes the T-SQL that gives every classified table the permissions and the protection trigger of its class (06 §5.1, §5.2), from the classification and the
/// catalog. Idempotent: for each table it first revokes everything from the application roles and drops the trigger of another class, so a table that changes
/// class keeps nothing of the old one. Never a <c>GRANT</c> of <c>UPDATE</c> or <c>DELETE</c> at schema level, and never a table <c>DENY</c> together with a column
/// <c>GRANT</c> of the same permission (in SQL Server the column grant would win).
/// </summary>
/// <remarks>
/// The retention role gets direct <c>SELECT</c>, <c>UPDATE</c> and <c>DELETE</c> only on the tables of <see cref="TransitionalRetentionTables"/> that are still
/// Suppressible (resolution of the owner of 23-dic-2026 on #515, PA-107: frozen at the twelve tables of that day, three since part 33g-1f-2a and none since
/// part 33g-1f-2b; a new Suppressible table gets no direct DML, and a table classified out of Suppressible loses it, because every classified table first loses
/// every grant of the role): the transitional difference of 06 §8, which the resolutions of the owner of 19 and 22-dic-2026 kept until the consumers that
/// suppressed with direct DML moved to signed procedures (ADR-IMP-015, point 3; no real purge is enabled while it lasts), and which the verification of the
/// migrator expects exactly (<see cref="RetentionSignatureReader"/>). Everywhere else, append-only tables included, it acts only through the procedures of the
/// <c>retention</c> schema, which carry their permissions by module signing (decided by the owner on 2026-11-29): each procedure is signed with a certificate whose user gets just what that procedure needs, and the role gets <c>EXECUTE</c>
/// (<see cref="RetentionProceduresReader"/>). This builder grants the retention role nothing on an append-only table. Inside a signed procedure the trigger still
/// decides: <c>IS_MEMBER</c> looks at the caller, the purge flag must be set, and an <c>UPDATE</c> never passes (06 §5.2).
/// </remarks>
internal static class PermissionScriptBuilder
{
    private const string AppRole = "[jornada_app_role]";
    private const string RetentionRole = "[jornada_retention_role]";
    private const string ReaderRole = "[jornada_reader_role]";

    /// <summary>
    /// The reviewed list of the transitional grant (resolution of the owner of 23-dic-2026 on #515, PA-107: «Congelar como máximo las doce tablas actuales de la
    /// concesión transitoria. Usar la intersección de la lista explícita revisada y las que siguen siendo Suppressible. Una nueva tabla no hereda DML
    /// directo.»). Only ever shrinks: a table leaves it when its consumer moves to a signed procedure (33g-1b to 33g-1f) or when nothing uses the direct DML
    /// of the role on it; none is ever added.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Part 33g-1f-2a (note of BLK-F1-033, §36) took out nine of the twelve: <c>time.PunchLocation</c> and <c>time.PunchNetwork</c>, which the handlers suppress
    /// only through their signed procedures (33g-1e, 33g-1e2), and <c>att.AttendanceNote</c>, <c>notif.MissingPunchEscalationNotice</c>,
    /// <c>notif.MissingPunchReconciliation</c>, <c>org.KioskPairingCode</c>, <c>req.RequestNote</c>, <c>time.EmployeePunchState</c> and <c>time.PunchNote</c>,
    /// whose every path of retention fails closed or does not apply, so no code of the product uses the grant on them.
    /// </para>
    /// <para>
    /// Part 33g-1f-2b (note of BLK-F1-033, §37; delegated resolutions of the owner of 25-dic-2026 on #525 and #527, open questions 118 and 120) took out the
    /// last three: <c>compl.AuditEntryNetwork</c>, whose only user of the grant was a helper of the tests (the purge of R-AUD will go by its own signed path,
    /// network first, in the same transaction), and <c>notif.Notification</c> with <c>notif.NotificationDelivery</c>, whose handlers now call the signed
    /// boundary <c>retention.usp_SuppressNotifications</c> before reading anything and fail closed. The list is empty and stays: it can never grow again, and
    /// the verification of the migrator still derives from it, through <see cref="HasTransitionalGrant"/>, that the role holds no direct DML on any table.
    /// </para>
    /// </remarks>
    internal static readonly IReadOnlySet<string> TransitionalRetentionTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the retention role keeps the transitional direct DML on the table: listed and still Suppressible (PA-107).</summary>
    internal static bool HasTransitionalGrant(TableRule rule) =>
        rule.Class == TableClass.Suppressible && TransitionalRetentionTables.Contains(rule.Table);

    /// <summary>The script, or an empty string when no classified table exists yet.</summary>
    /// <exception cref="InvalidOperationException">A rule does not fit its table (an append-only table without a primary key, a listed column that does not exist).</exception>
    public static string Build(TableClassification classification, IReadOnlyDictionary<string, TableShape> catalog)
    {
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentNullException.ThrowIfNull(catalog);

        var sql = new StringBuilder();
        foreach (var rule in classification.Rules.Values.OrderBy(static rule => rule.Table, StringComparer.OrdinalIgnoreCase))
        {
            if (!catalog.TryGetValue(rule.Table, out var shape) || shape.IsHistory)
            {
                continue; // listed ahead of its block, or a history table (its owner decides)
            }

            var (schema, table) = Split(rule.Table);
            var target = $"{Quote(schema)}.{Quote(table)}";
            var appendOnlyTrigger = $"{Quote(schema)}.{Quote($"TR_{table}_AppendOnly")}";
            var contentTrigger = $"{Quote(schema)}.{Quote($"TR_{table}_ContentImmutable")}";

            sql.AppendLine(CultureInfo.InvariantCulture, $"-- {rule.Table}: {rule.Class}");
            sql.AppendLine(CultureInfo.InvariantCulture, $"REVOKE SELECT, INSERT, UPDATE, DELETE, REFERENCES ON {target} FROM {AppRole}, {RetentionRole}, {ReaderRole};");
            if (rule.Class != TableClass.AppendOnly)
            {
                sql.AppendLine(CultureInfo.InvariantCulture, $"DROP TRIGGER IF EXISTS {appendOnlyTrigger};");
            }

            if (rule.Class != TableClass.ContentImmutable)
            {
                sql.AppendLine(CultureInfo.InvariantCulture, $"DROP TRIGGER IF EXISTS {contentTrigger};");
            }

            if (rule.Class != TableClass.ContentImmutable && rule.SetOnceColumns is { Count: > 0 })
            {
                throw new InvalidOperationException($"{rule.Table}: setOnceColumns only applies to a ContentImmutable table.");
            }

            sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT SELECT ON {target} TO {ReaderRole};");
            switch (rule.Class)
            {
                case TableClass.AppendOnly:
                    sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT SELECT, INSERT ON {target} TO {AppRole};");
                    sql.AppendLine(CultureInfo.InvariantCulture, $"DENY UPDATE, DELETE ON {target} TO {AppRole};");
                    sql.AppendLine(Exec(AppendOnlyTrigger(rule, shape, target, appendOnlyTrigger)));
                    break;

                case TableClass.ContentImmutable:
                    var mutable = Columns(rule, rule.MutableColumns, shape, nameof(TableRule.MutableColumns));
                    if (mutable.Count == 0)
                    {
                        throw new InvalidOperationException($"{rule.Table} is ContentImmutable without mutableColumns: classify it AppendOnly instead.");
                    }

                    var setOnce = Columns(rule, rule.SetOnceColumns, shape, nameof(TableRule.SetOnceColumns));
                    foreach (var column in setOnce.Where(column => mutable.Contains(column, StringComparer.OrdinalIgnoreCase)))
                    {
                        throw new InvalidOperationException($"{rule.Table}: {column} is in both mutableColumns and setOnceColumns.");
                    }

                    // SQL Server changes a rowversion on every update and the application never writes it: it cannot keep a value written once (8192799434).
                    foreach (var column in setOnce.Where(column => shape.RowVersionColumns.Contains(column, StringComparer.OrdinalIgnoreCase)))
                    {
                        throw new InvalidOperationException($"{rule.Table}: {column} is a rowversion column, which cannot be in setOnceColumns.");
                    }

                    sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT SELECT, INSERT ON {target} TO {AppRole};");
                    sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT UPDATE ({string.Join(", ", mutable.Concat(setOnce).Select(Quote))}) ON {target} TO {AppRole};");
                    sql.AppendLine(Exec(ContentImmutableTrigger(rule, shape, mutable, setOnce, target, contentTrigger)));
                    break;

                case TableClass.Suppressible:
                    sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT SELECT, INSERT ON {target} TO {AppRole};");
                    var appUpdates = Columns(rule, rule.AppUpdateColumns, shape, nameof(TableRule.AppUpdateColumns));
                    if (appUpdates.Count > 0)
                    {
                        sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT UPDATE ({string.Join(", ", appUpdates.Select(Quote))}) ON {target} TO {AppRole};");
                    }

                    if (HasTransitionalGrant(rule))
                    {
                        sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT SELECT, UPDATE, DELETE ON {target} TO {RetentionRole};");
                    }

                    break;

                case TableClass.Projection:
                case TableClass.Mutable:
                    sql.AppendLine(CultureInfo.InvariantCulture, $"GRANT SELECT, INSERT, UPDATE, DELETE ON {target} TO {AppRole};");
                    break;

                default:
                    throw new InvalidOperationException($"{rule.Table}: unknown class {rule.Class}.");
            }
        }

        return sql.ToString();
    }

    // 06 §5.2: the only way out is a DELETE (never an UPDATE) by the retention role with the purge flag of the session; everything else throws.
    private static string AppendOnlyTrigger(TableRule rule, TableShape shape, string target, string trigger)
    {
        if (shape.KeyColumns.Count == 0)
        {
            throw new InvalidOperationException($"{rule.Table} is AppendOnly without a primary key: its trigger could not delete exactly the purged rows.");
        }

        var modes = rule.RetentionDelete ? "'TenantPurge', 'Archive', 'Retention'" : "'TenantPurge', 'Archive'";
        var join = string.Join(" AND ", shape.KeyColumns.Select(column => $"d.{Quote(column)} = t.{Quote(column)}"));
        return $"""
            CREATE OR ALTER TRIGGER {trigger} ON {target}
            INSTEAD OF UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF IS_MEMBER(N'jornada_retention_role') = 1
                   AND CAST(SESSION_CONTEXT(N'Jornada.PurgeMode') AS varchar(16)) IN ({modes})
                   AND NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    DELETE t FROM {target} AS t JOIN deleted AS d ON {join};
                    RETURN;
                END;
                THROW 51000, N'{Literal(rule.Table)} es append-only: UPDATE y DELETE están prohibidos (05 §5.2).', 1;
            END;
            """;
    }

    private static string ContentImmutableTrigger(
        TableRule rule, TableShape shape, IReadOnlyList<string> mutable, IReadOnlyList<string> setOnce, string target, string trigger)
    {
        // UPDATE() of a rowversion column is true on every update (SQL Server sets it), so counting it as content would refuse every change of state.
        var frozen = shape.Columns
            .Where(column => !mutable.Contains(column, StringComparer.OrdinalIgnoreCase)
                && !setOnce.Contains(column, StringComparer.OrdinalIgnoreCase)
                && !shape.RowVersionColumns.Contains(column, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var condition = string.Join(" OR ", frozen.Select(column => $"UPDATE({Quote(column)})"));
        return $"""
            CREATE OR ALTER TRIGGER {trigger} ON {target}
            AFTER UPDATE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF {condition}
                    THROW 51001, N'{Literal(rule.Table)}: solo se actualizan sus columnas de estado (06 §5.1).', 1;
            {SetOnceGuard(rule, shape, setOnce)}END;
            """;
    }

    // A column written once (06 ENT-TimesheetObjectionCase, part 28f-2): the update that finds a value already written and leaves another one, null
    // included, throws. Rows are matched by the primary key, which an update of this class can never change (the key is not a mutable column).
    private static string SetOnceGuard(TableRule rule, TableShape shape, IReadOnlyList<string> setOnce)
    {
        if (setOnce.Count == 0)
        {
            return string.Empty;
        }

        if (shape.KeyColumns.Count == 0)
        {
            throw new InvalidOperationException($"{rule.Table} has setOnceColumns without a primary key: its trigger could not compare each row with its old value.");
        }

        // The guard pairs each new row with its old one by the key: an update that could change the key would leave rows without a pair and erase a value
        // written once without the error (review 5088437955), so the key can be neither mutable nor written once.
        foreach (var column in shape.KeyColumns.Where(column => setOnce.Concat(rule.MutableColumns ?? []).Contains(column, StringComparer.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"{rule.Table} has setOnceColumns and lets the application update {column}, a column of its primary key.");
        }

        var join = string.Join(" AND ", shape.KeyColumns.Select(column => $"d.{Quote(column)} = i.{Quote(column)}"));
        var changed = string.Join(
            " OR ",
            setOnce.Select(column => $"(d.{Quote(column)} IS NOT NULL AND (i.{Quote(column)} IS NULL OR i.{Quote(column)} <> d.{Quote(column)}))"));
        return $"""
                IF EXISTS (SELECT 1 FROM inserted AS i JOIN deleted AS d ON {join} WHERE {changed})
                    THROW 51002, N'{Literal(rule.Table)}: {Literal(string.Join(", ", setOnce))} se escribe una sola vez (06 §5.1).', 1;

            """;
    }

    private static List<string> Columns(TableRule rule, IReadOnlyList<string>? columns, TableShape shape, string property)
    {
        var listed = (columns ?? []).ToList();
        foreach (var column in listed.Where(column => !shape.Columns.Contains(column, StringComparer.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"{rule.Table}: {property} names the column {column}, which the table does not have.");
        }

        return listed;
    }

    // CREATE TRIGGER must be the first statement of its batch: it runs through EXEC inside the one batch of the security scripts.
    private static string Exec(string statement) => $"EXEC (N'{Literal(statement)}');";

    private static (string Schema, string Table) Split(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == name.Length - 1 || name.IndexOf('.', dot + 1) >= 0)
        {
            throw new InvalidOperationException($"'{name}' in table-classes.json is not schema.Table.");
        }

        return (name[..dot], name[(dot + 1)..]);
    }

    private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static string Literal(string text) => text.Replace("'", "''", StringComparison.Ordinal);
}
