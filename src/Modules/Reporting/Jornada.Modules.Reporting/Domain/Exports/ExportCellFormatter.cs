using System.Globalization;
using Jornada.Modules.Platform.Contracts.Exports;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// The text of a value of an export, by the kind of its field and the format of its column (RN-242, RF-AUT-006): the same for every file of text, so a CSV
/// and a PDF of the same template say the same thing. Always the invariant culture: a decimal point, never a comma, whatever the culture of the server.
/// </summary>
/// <remarks>
/// The value a row gives for each kind: <see cref="string"/> for text, <see cref="int"/> or <see cref="long"/> for an integer, <see cref="decimal"/> for a
/// decimal, <see cref="int"/> for minutes, <see cref="LocalDate"/> for a date, <see cref="ZonedDateTime"/> for an instant (in the zone its key says,
/// <see cref="ExportField.Key"/>), <see cref="bool"/> for yes or no, a sequence of <see cref="string"/> for the flags, a
/// <see cref="ReadOnlyMemory{T}"/> of 32 bytes for an <c>entryHash</c> and a sequence of them, already in the order of their <c>seq</c>, for several; null
/// for no value. Any other is a defect of the source of the rows and fails loudly instead of writing something the template did not ask for.
/// </remarks>
internal static class ExportCellFormatter
{
    /// <summary>The flags of a workday are joined with this character, never a comma or a semicolon, which may be the separator of the CSV.</summary>
    public const char FlagSeparator = '|';

    /// <summary>
    /// The hashes of <c>workday.entryHashes</c> are joined with this character, as the flags (BLK-F1-031 part 31c-1, <c>SUPUESTO</c> 60): never a comma or
    /// a semicolon, and a CSV whose separator is this one quotes the cell (RFC 4180). A hash in hexadecimal never holds it.
    /// </summary>
    public const char EntryHashSeparator = FlagSeparator;

    /// <summary>The bytes of an <c>entryHash</c> (SHA-256, <c>jornada-ledger/v1</c>).</summary>
    private const int EntryHashBytes = 32;

    private static readonly LocalDatePattern DayMonthYear = LocalDatePattern.CreateWithInvariantCulture("dd'/'MM'/'uuuu");

    /// <summary>
    /// ISO 8601 with the offset of the zone, always with its sign (<c>2027-01-04T08:00:00-06:00</c>), and the milliseconds only when there are any
    /// (RF-AUT-002 CA1: "inicio y fin en ISO 8601 con desplazamiento").
    /// </summary>
    private static readonly OffsetDateTimePattern Offset = OffsetDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss;FFFo<+HH:mm>");

    /// <summary>The text of <paramref name="value"/> in a column of <paramref name="field"/> with the format <paramref name="format"/>.</summary>
    /// <param name="field">The field of the column.</param>
    /// <param name="format">The format of the column, one <paramref name="field"/> admits.</param>
    /// <param name="value">The value the row gives; null writes nothing.</param>
    /// <exception cref="InvalidOperationException">The format or the value does not fit the kind of the field.</exception>
    public static string Format(ExportField field, ExportColumnFormat format, object? value)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!ExportVocabulary.Admits(field.Type, format))
        {
            throw new InvalidOperationException($"The export field {field.Key} of kind {field.Type} does not admit the format {format}.");
        }

        return (field.Type, value) switch
        {
            (_, null) => string.Empty,
            (ExportFieldType.Text, string text) => text,
            (ExportFieldType.WholeNumber, int number) => number.ToString(CultureInfo.InvariantCulture),
            (ExportFieldType.WholeNumber, long number) => number.ToString(CultureInfo.InvariantCulture),
            (ExportFieldType.DecimalNumber, decimal number) => number.ToString(CultureInfo.InvariantCulture),
            (ExportFieldType.Minutes, int minutes) => format == ExportColumnFormat.HoursAndMinutes
                ? HoursAndMinutes(minutes)
                : minutes.ToString(CultureInfo.InvariantCulture),
            (ExportFieldType.Date, LocalDate date) => (format == ExportColumnFormat.DayMonthYear ? DayMonthYear : LocalDatePattern.Iso).Format(date),
            (ExportFieldType.Instant, ZonedDateTime at) => Offset.Format(at.ToOffsetDateTime()),
            (ExportFieldType.Boolean, bool yes) => format == ExportColumnFormat.YesNo ? (yes ? "Sí" : "No") : (yes ? "true" : "false"),
            (ExportFieldType.Flags, IEnumerable<string> flags) => string.Join(FlagSeparator, flags.Order(StringComparer.Ordinal)),
            (ExportFieldType.EntryHash, ReadOnlyMemory<byte> hash) => Hex(field, hash),
            (ExportFieldType.EntryHashes, IEnumerable<ReadOnlyMemory<byte>> hashes) => string.Join(EntryHashSeparator, hashes.Select(hash => Hex(field, hash))),
            _ => throw new InvalidOperationException(
                $"The value of the export field {field.Key} is a {value.GetType().Name}, which is not a value of kind {field.Type}."),
        };
    }

    /// <summary>
    /// The text of a wall clock with its offset, as an instant is written (ISO 8601, the offset always signed, the milliseconds only when there are any):
    /// the clock a device declared (<c>punch.deviceClock</c>, D50), written as it declared it and never as a certified time (RN-007).
    /// </summary>
    /// <param name="clock">The clock with its offset.</param>
    public static string Text(OffsetDateTime clock) => Offset.Format(clock);

    /// <summary>An <c>entryHash</c> in lowercase hexadecimal, as <c>datos/correcciones.csv</c> writes it (BLK-F1-030 part 30e).</summary>
    private static string Hex(ExportField field, ReadOnlyMemory<byte> hash) => hash.Length == EntryHashBytes
        ? Convert.ToHexStringLower(hash.Span)
        : throw new InvalidOperationException($"The value of the export field {field.Key} is a hash of {hash.Length} bytes, not of {EntryHashBytes}.");

    /// <summary>Whole hours and minutes, the hours without a limit (<c>25:00</c>): a total of a period passes 24 hours and is never rounded (RN-034).</summary>
    private static string HoursAndMinutes(int minutes)
    {
        var total = Math.Abs((long)minutes);
        return string.Create(CultureInfo.InvariantCulture, $"{(minutes < 0 ? "-" : string.Empty)}{total / 60:00}:{total % 60:00}");
    }
}
