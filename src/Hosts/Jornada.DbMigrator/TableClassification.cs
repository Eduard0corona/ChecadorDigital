using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jornada.DbMigrator;

/// <summary>The class of a table (06 §5.1): it decides the permissions of the application roles on it and its protection trigger.</summary>
public enum TableClass
{
    /// <summary>Evidence: SELECT and INSERT only, UPDATE and DELETE denied and stopped by an <c>INSTEAD OF</c> trigger (05 §5.2).</summary>
    AppendOnly,

    /// <summary>INSERT, and UPDATE of a closed list of status columns only (an <c>AFTER UPDATE</c> trigger refuses the rest); never DELETE.</summary>
    ContentImmutable,

    /// <summary>Personal data kept apart from the evidence: the application inserts, the retention role updates and deletes it (06 §8).</summary>
    Suppressible,

    /// <summary>Rebuildable read models: full DML.</summary>
    Projection,

    /// <summary>Configuration and requests: full DML (no soft delete: a status column).</summary>
    Mutable,
}

/// <summary>How one table is classified.</summary>
/// <param name="Table">The table, <c>schema.Table</c>.</param>
/// <param name="Class">Its class.</param>
/// <param name="RetentionDelete">For an append-only table of limited life (06 §5.1): the retention role may also delete with <c>Jornada.PurgeMode = 'Retention'</c>.</param>
/// <param name="MutableColumns">For a content-immutable table: the only columns the application may update.</param>
/// <param name="AppUpdateColumns">For a suppressible table: the columns the application may update (an upload status, say).</param>
/// <param name="SetOnceColumns">
/// For a content-immutable table: columns written once (06 ENT-TimesheetObjectionCase, BLK-F1-028 part 28f-2): the application may set them while they are
/// null, and the trigger refuses an update that changes a value already written, back to null included.
/// </param>
public sealed record TableRule(
    string Table,
    TableClass Class,
    bool RetentionDelete = false,
    IReadOnlyList<string>? MutableColumns = null,
    IReadOnlyList<string>? AppUpdateColumns = null,
    IReadOnlyList<string>? SetOnceColumns = null);

/// <summary>
/// The classification of the business tables (06 §5.1), read from <c>db/security/table-classes.json</c> embedded in this assembly. Every table of a business schema
/// must be in it (the gate of the migrator fails otherwise); a listed table that does not exist yet is fine (the block that creates it lists it in the same PR).
/// </summary>
public sealed class TableClassification
{
    private const string ResourceName = "db/security/table-classes.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Creates a classification.</summary>
    /// <param name="rules">One rule per table.</param>
    public TableClassification(IEnumerable<TableRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Rules = rules.ToDictionary(static rule => rule.Table, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The rules by table (<c>schema.Table</c>, compared ignoring case as SQL Server does).</summary>
    public IReadOnlyDictionary<string, TableRule> Rules { get; }

    /// <summary>The classification of <c>db/security/table-classes.json</c>.</summary>
    public static TableClassification Embedded { get; } = Load();

    /// <summary>Reads a classification from the JSON of <c>table-classes.json</c>.</summary>
    public static TableClassification FromJson(string json)
    {
        var document = JsonSerializer.Deserialize<Document>(json, JsonOptions) ?? throw new InvalidOperationException("table-classes.json is empty.");
        return new TableClassification(document.Tables.Select(static pair => pair.Value with { Table = pair.Key }));
    }

    private static TableClassification Load()
    {
        using var stream = typeof(TableClassification).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"{ResourceName} is not embedded in the migrator.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    private sealed record Document(Dictionary<string, TableRule> Tables);
}
