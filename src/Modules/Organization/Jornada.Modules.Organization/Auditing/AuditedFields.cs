using System.Globalization;
using System.Text.Json.Nodes;
using Jornada.Application.Auditing;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Jornada.Modules.Organization.Auditing;

/// <summary>
/// The columns of a row of <c>org</c> that its audited commands write to the audit log (06 ENT-AuditEntry, RF-ADM-017), and which of them are personal
/// (06 §1 <b>DP</b>): a personal field goes only as whether it changed and its digest (<see cref="AuditChange.Personal"/>), never in clear. A column the
/// list does not name never reaches the audit log; every mapped column is named here or as unaudited, which a test checks (<c>AuditedFieldsTests</c>):
/// a new column compiles, but breaks that test until it has a decision.
/// </summary>
/// <typeparam name="TEntity">The row.</typeparam>
internal sealed class AuditedFields<TEntity>
    where TEntity : class
{
    private readonly List<Field> fields = [];

    private readonly HashSet<string> unaudited = new(StringComparer.Ordinal);

    /// <summary>The properties this list decides about: audited or not.</summary>
    public IEnumerable<string> Properties => fields.Select(static audited => audited.Property).Concat(unaudited);

    /// <summary>A column without personal data: its values reach the audit log.</summary>
    /// <param name="property">The property of the row.</param>
    /// <param name="json">Whether it holds a JSON document (an address), which the audit log keeps as an object.</param>
    public AuditedFields<TEntity> Plain(string property, bool json = false) => Add(property, json, static _ => false);

    /// <summary>A column with personal data: only whether it changed and the digest of the new value.</summary>
    /// <param name="property">The property of the row.</param>
    public AuditedFields<TEntity> Personal(string property) => Add(property, json: false, static _ => true);

    /// <summary>A column that is personal only for some rows (the name of an employer that is a natural person, 06 ENT-Employer).</summary>
    /// <param name="property">The property of the row.</param>
    /// <param name="personal">Whether the row, before or after the change, makes it personal.</param>
    /// <param name="json">Whether it holds a JSON document, kept as an object while it is not personal.</param>
    public AuditedFields<TEntity> PersonalWhen(string property, Func<EntityEntry<TEntity>, bool> personal, bool json = false) => Add(property, json, personal);

    /// <summary>Columns that never reach the audit log: the key, the tenant, who stamped the row and when, its version, caches.</summary>
    /// <param name="properties">The properties of the row.</param>
    public AuditedFields<TEntity> Unaudited(params string[] properties)
    {
        foreach (var property in properties)
        {
            if (!unaudited.Add(property) || fields.Exists(field => field.Property == property))
            {
                throw new InvalidOperationException($"{typeof(TEntity).Name}.{property} is listed twice.");
            }
        }

        return this;
    }

    /// <summary>
    /// What the command changed on the row, read from the change tracker before it saves: every field with a value for a new row (before is null) or a
    /// deleted one (after is null); for a changed one, only the fields whose value is not the one it was read with. Empty when nothing changed: the
    /// command then records nothing.
    /// </summary>
    /// <param name="entry">The row, tracked and not yet saved.</param>
    public List<AuditChange> Changes(EntityEntry<TEntity> entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var added = entry.State == EntityState.Added;
        var deleted = entry.State == EntityState.Deleted;
        List<AuditChange> changes = [];
        foreach (var field in fields)
        {
            var property = entry.Property(field.Property);
            var before = added ? null : property.OriginalValue;
            var after = deleted ? null : property.CurrentValue;
            if (Equals(before, after))
            {
                continue;
            }

            changes.Add(field.Personal(entry)
                ? AuditChange.Personal(field.Name, Text(before), Text(after))
                : AuditChange.Plain(field.Name, Node(before, field.Json), Node(after, field.Json)));
        }

        return changes;
    }

    /// <summary>
    /// What the command changed on a row of history (an adscription, a manager, a team), as one field of the entry: an object with the columns that
    /// changed before (null for a new row) and after (null for a deleted one). Null when nothing changed. Such a row has nothing personal: a personal
    /// column fails here instead of reaching the audit log in clear.
    /// </summary>
    /// <param name="entry">The row, tracked and not yet saved.</param>
    /// <param name="field">The name of the field: the kind of the row and its key.</param>
    public AuditChange? Row(EntityEntry<TEntity> entry, string field)
    {
        var changes = Changes(entry);
        if (changes.Count == 0)
        {
            return null;
        }

        var before = entry.State == EntityState.Added ? null : new JsonObject();
        var after = entry.State == EntityState.Deleted ? null : new JsonObject();
        foreach (var change in changes)
        {
            if (change is not PlainChange plain)
            {
                throw new InvalidOperationException($"{typeof(TEntity).Name}.{change.Field} is personal: a row of history goes as one field only without personal data.");
            }

            before?.Add(plain.Field, plain.Before);
            after?.Add(plain.Field, plain.After);
        }

        return AuditChange.Plain(field, before, after);
    }

    /// <summary>
    /// The name of a field in the audit log: the one of the API (07), the property in camel case without the <c>Json</c> of a document column
    /// (<c>FiscalAddressJson</c> is <c>fiscalAddress</c>).
    /// </summary>
    internal static string FieldName(string property)
    {
        var name = property.EndsWith("Json", StringComparison.Ordinal) ? property[..^4] : property;
        return string.Concat(char.ToLowerInvariant(name[0]).ToString(), name[1..]);
    }

    /// <summary>
    /// A value as the canonical JSON of the audit log admits it (<c>jornada-audit/v1</c>: strings, integers, booleans, objects and arrays): an id and a
    /// date as their text, an instant in RFC 3339 with milliseconds, a decimal as its invariant text (never a JSON number with a fraction).
    /// </summary>
    internal static JsonNode? Node(object? value, bool json = false) => value switch
    {
        null => null,
        string text when json => JsonNode.Parse(text),
        string text => JsonValue.Create(text),
        bool flag => JsonValue.Create(flag),
        short or int or long => JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture)),
        _ => JsonValue.Create(Text(value)),
    };

    /// <summary>The text of a value (<see cref="Node"/>); a personal field is digested over it.</summary>
    internal static string? Text(object? value) => value switch
    {
        null => null,
        string text => text,
        Guid id => id.ToString("D"),
        UserId user => user.Value.ToString("D"),
        DateOnly date => date.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture),
        DateTime instant => DateTime.SpecifyKind(instant, DateTimeKind.Utc).ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'", CultureInfo.InvariantCulture),
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        short or int or long => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"A {value.GetType().Name} has no form in the audit log: give it one before auditing it."),
    };

    private AuditedFields<TEntity> Add(string property, bool json, Func<EntityEntry<TEntity>, bool> personal)
    {
        if (unaudited.Contains(property) || fields.Exists(field => field.Property == property))
        {
            throw new InvalidOperationException($"{typeof(TEntity).Name}.{property} is listed twice.");
        }

        fields.Add(new Field(property, FieldName(property), json, personal));
        return this;
    }

    private sealed record Field(string Property, string Name, bool Json, Func<EntityEntry<TEntity>, bool> Personal);
}
