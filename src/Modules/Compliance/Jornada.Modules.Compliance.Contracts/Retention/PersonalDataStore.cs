using System.Text.RegularExpressions;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// Where a store of personal data lives (06 ENT-PurgeLogEntry <c>Store</c>: <c>Sql</c>, <c>Blob</c>). A closed set: the names are the values the purge
/// log stores.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> exactly the two values of 06. The devices and the caches of the app (06 §8 <c>EmployeeDevice</c>, the offline queue) have no value
/// here, as they have none in the purge log: whether they enter the contract is question 13 of the note of BLK-F1-033 (§9), a proposed change to 06 and
/// then to this type.
/// </remarks>
public enum PersonalDataMedium
{
    /// <summary>A table of Azure SQL, under the row-level security of its schema.</summary>
    Sql,

    /// <summary>A container of Blob Storage (the evidence photos of BLK-F1-023, the files of an export).</summary>
    Blob,
}

/// <summary>
/// One store of personal data that a handler is responsible for (BLK-F1-033 §2): where it lives and its name, an identifier and never free text. The
/// inventory of categories by store (part 33c-2) compares these with the tables and containers it lists.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the store carries its name, not only its medium, because the inventory and the gate of D56 work table by table (§2, item 5): a
/// module with two tables of one category registers two handlers. A table is named <c>schema.Table</c> (the schema of its module in lower case, the table in
/// Pascal case, as every migration of the solution names them) and a container by the rules of Blob Storage (3 to 63 lower-case letters, digits and single
/// hyphens).
/// </remarks>
public sealed partial record PersonalDataStore
{
    /// <summary>A store of <paramref name="medium"/> named <paramref name="name"/>.</summary>
    /// <param name="medium">Where it lives.</param>
    /// <param name="name">Its name: <c>schema.Table</c> for <see cref="PersonalDataMedium.Sql"/>, the container for <see cref="PersonalDataMedium.Blob"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The medium is not one of <see cref="PersonalDataMedium"/>.</exception>
    /// <exception cref="ArgumentException">The name is not an identifier of that medium.</exception>
    public PersonalDataStore(PersonalDataMedium medium, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var valid = medium switch
        {
            PersonalDataMedium.Sql => TableName().IsMatch(name),
            PersonalDataMedium.Blob => ContainerName().IsMatch(name),
            _ => throw new ArgumentOutOfRangeException(nameof(medium), medium, "A store is a table of SQL or a container of Blob Storage."),
        };
        if (!valid)
        {
            throw new ArgumentException($"The name of a store of {medium} is an identifier of that medium.", nameof(name));
        }

        Medium = medium;
        Name = name;
    }

    /// <summary>Where it lives.</summary>
    public PersonalDataMedium Medium { get; }

    /// <summary>Its name: <c>schema.Table</c> or the container.</summary>
    public string Name { get; }

    /// <summary>The table <paramref name="name"/> (<c>schema.Table</c>, as <c>time.PunchLocation</c>).</summary>
    /// <param name="name">The table with its schema.</param>
    public static PersonalDataStore Table(string name) => new(PersonalDataMedium.Sql, name);

    /// <summary>The container <paramref name="name"/> of Blob Storage.</summary>
    /// <param name="name">The container.</param>
    public static PersonalDataStore Container(string name) => new(PersonalDataMedium.Blob, name);

    /// <summary>The medium and the name, as <c>Sql:time.PunchLocation</c>.</summary>
    public override string ToString() => $"{Medium}:{Name}";

    [GeneratedRegex("^[a-z]{2,16}\\.[A-Z][A-Za-z0-9]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex TableName();

    [GeneratedRegex("^(?=.{3,63}$)[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerName();
}
