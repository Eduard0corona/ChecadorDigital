using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// Where a handler writes the data of the titular that an access delivers (<see cref="IPersonalDataHandler.DeliverAsync"/>; BLK-F1-033 part 33i-1a): one
/// <see cref="PersonalDataRecord"/> per item its outcome counts, by the same id. The pipeline compares what was written with the outcome (its count and the
/// SHA-256 of its ids, <see cref="PersonalDataItems"/>) and refuses a delivery that does not match, so a store never reports more or less than it delivers.
/// </summary>
public interface IPersonalDataDelivery
{
    /// <summary>Writes one item of the store.</summary>
    /// <param name="record">The item, by the id its outcome digests, with the fields of the titular it holds.</param>
    /// <exception cref="ArgumentException">An item with that id was already written.</exception>
    void Write(PersonalDataRecord record);
}

/// <summary>
/// One item an access delivers (BLK-F1-033 part 33i-1a): its id, as <see cref="PersonalDataItems"/> writes it, and its fields by name. Only what is the
/// titular's: a field that would name or describe another person is not written (08 §4.10, "sin datos de terceros"), and the handler says so in a field of
/// its own.
/// </summary>
public sealed class PersonalDataRecord
{
    /// <summary>The item <paramref name="id"/> with <paramref name="fields"/>.</summary>
    /// <param name="id">The id: ASCII letters and digits, hyphens and the slash of a composite key (<c>{notificationId}/Push</c>), as its outcome digests it.</param>
    /// <param name="fields">The fields, by a name of ASCII letters, digits and underscores that starts with a lower-case letter (<c>readAt</c>).</param>
    /// <exception cref="ArgumentException">The id or the name of a field is out of form.</exception>
    public PersonalDataRecord(string id, IReadOnlyDictionary<string, PersonalDataValue> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        Id = PersonalDataItems.ItemText(id, nameof(id));
        Fields = PersonalDataValue.Checked(fields, nameof(fields));
    }

    /// <summary>The id of the item.</summary>
    public string Id { get; }

    /// <summary>Its fields, by name.</summary>
    public IReadOnlyDictionary<string, PersonalDataValue> Fields { get; }
}

/// <summary>What a value of a <see cref="PersonalDataRecord"/> is: the types the canonical form of 05 §7.3 admits, and nothing with a fraction.</summary>
public enum PersonalDataValueKind
{
    /// <summary>No value.</summary>
    Null,

    /// <summary>Text, as stored.</summary>
    Text,

    /// <summary>A whole number within ±(2^53 − 1), so JCS writes it exactly.</summary>
    WholeNumber,

    /// <summary>True or false.</summary>
    Boolean,

    /// <summary>An instant, written in RFC 3339 in UTC to the millisecond (<c>2027-07-15T18:00:05.123Z</c>).</summary>
    Instant,

    /// <summary>A calendar date, written <c>YYYY-MM-DD</c>.</summary>
    Date,

    /// <summary>An id, written as the 36 lower-case characters of a UUID.</summary>
    Id,

    /// <summary>Fields by name, nested (the values of a notification).</summary>
    Group,
}

/// <summary>
/// A value an access delivers (BLK-F1-033 part 33i-1a): only what the canonical form of 05 §7.3 writes exactly (strings, safe integers, booleans, null,
/// instants in UTC to the millisecond, dates, lower-case UUIDs and objects), never a number with a fraction. <see cref="Written"/> is what the package of
/// the access writes.
/// </summary>
public sealed partial class PersonalDataValue
{
    /// <summary>The largest integer JCS writes exactly (2^53 − 1).</summary>
    public const long MaxSafeInteger = 9_007_199_254_740_991;

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private PersonalDataValue(PersonalDataValueKind kind, object? written)
    {
        Kind = kind;
        Written = written;
    }

    /// <summary>No value.</summary>
    public static PersonalDataValue Null { get; } = new(PersonalDataValueKind.Null, null);

    /// <summary>What it is.</summary>
    public PersonalDataValueKind Kind { get; }

    /// <summary>
    /// What the package writes: null; a <see cref="string"/> (a text, an instant, a date or an id); a <see cref="long"/>; a <see cref="bool"/>; or, for
    /// <see cref="PersonalDataValueKind.Group"/>, the fields by name.
    /// </summary>
    public object? Written { get; }

    /// <summary>A text, or <see cref="Null"/> for null.</summary>
    /// <exception cref="ArgumentException">The text is not well-formed Unicode (a lone surrogate).</exception>
    public static PersonalDataValue Text(string? text)
    {
        if (text is null)
        {
            return Null;
        }

        if (!IsWellFormed(text))
        {
            throw new ArgumentException("A text of a delivery is well-formed Unicode.", nameof(text));
        }

        return new(PersonalDataValueKind.Text, text);
    }

    /// <summary>A whole number within ±<see cref="MaxSafeInteger"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It is beyond what JCS writes exactly.</exception>
    public static PersonalDataValue WholeNumber(long value)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxSafeInteger);
        ArgumentOutOfRangeException.ThrowIfLessThan(value, -MaxSafeInteger);
        return new(PersonalDataValueKind.WholeNumber, value);
    }

    /// <summary>True or false.</summary>
    public static PersonalDataValue Boolean(bool value) => new(PersonalDataValueKind.Boolean, value);

    /// <summary>An instant in UTC to the millisecond (what is finer is truncated, as <c>datetime2(3)</c> keeps it), or <see cref="Null"/> for null.</summary>
    public static PersonalDataValue Instant(Instant? value) =>
        value is { } instant ? new(PersonalDataValueKind.Instant, InstantText.Format(instant)) : Null;

    /// <summary>A calendar date, or <see cref="Null"/> for null.</summary>
    public static PersonalDataValue Date(LocalDate? value) =>
        value is { } date ? new(PersonalDataValueKind.Date, LocalDatePattern.Iso.Format(date)) : Null;

    /// <summary>An id, or <see cref="Null"/> for null.</summary>
    /// <exception cref="ArgumentException">It is the empty id.</exception>
    public static PersonalDataValue Id(Guid? value)
    {
        if (value is not { } id)
        {
            return Null;
        }

        if (id == Guid.Empty)
        {
            throw new ArgumentException("An id of a delivery is never the empty one.", nameof(value));
        }

        return new(PersonalDataValueKind.Id, id.ToString("D", CultureInfo.InvariantCulture));
    }

    /// <summary>Fields by name.</summary>
    /// <exception cref="ArgumentException">The name of a field is out of form.</exception>
    public static PersonalDataValue Group(IReadOnlyDictionary<string, PersonalDataValue> fields) =>
        new(PersonalDataValueKind.Group, Checked(fields, nameof(fields)));

    /// <summary>A copy of <paramref name="fields"/> whose names are ASCII letters, digits and underscores from a lower-case letter, with their values.</summary>
    internal static ReadOnlyDictionary<string, PersonalDataValue> Checked(IReadOnlyDictionary<string, PersonalDataValue> fields, string parameter)
    {
        ArgumentNullException.ThrowIfNull(fields, parameter);
        var copy = new Dictionary<string, PersonalDataValue>(StringComparer.Ordinal);
        foreach (var (name, value) in fields)
        {
            if (name is null || !FieldName().IsMatch(name) || value is null)
            {
                throw new ArgumentException("A field of a delivery has a name of ASCII letters, digits and underscores, from a lower-case letter, and a value.", parameter);
            }

            copy.Add(name, value);
        }

        return new ReadOnlyDictionary<string, PersonalDataValue>(copy);
    }

    private static bool IsWellFormed(string text)
    {
        for (var index = 0; index < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(index), out _, out var consumed) != System.Buffers.OperationStatus.Done)
            {
                return false;
            }

            index += consumed;
        }

        return true;
    }

    [GeneratedRegex("^[a-z][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex FieldName();
}
