using System.Globalization;
using System.Security.Cryptography;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Exports.ExportRows;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The text of each value of an export by its kind and the format of its column (RN-242, RF-AUT-006), in the invariant culture, and the instants in ISO
/// 8601 with their offset (RF-AUT-002 CA1).
/// </summary>
public sealed class ExportCellFormatterTests
{
    private static readonly ExportField Text = new("employee.name", ExportFieldType.Text);
    private static readonly ExportField Whole = new("x.whole", ExportFieldType.WholeNumber);
    private static readonly ExportField Coordinate = new("punch.latitude", ExportFieldType.DecimalNumber, Sensitive: true);
    private static readonly ExportField Minutes = new("workday.effectiveMinutes", ExportFieldType.Minutes);
    private static readonly ExportField Date = new("workday.date", ExportFieldType.Date);
    private static readonly ExportField At = new("workday.start", ExportFieldType.Instant);
    private static readonly ExportField Yes = new("workday.noAgreement", ExportFieldType.Boolean);
    private static readonly ExportField Flags = new("workday.flags", ExportFieldType.Flags);
    private static readonly ExportField Hash = new(ExportVocabulary.PunchEntryHash, ExportFieldType.EntryHash);
    private static readonly ExportField Hashes = new(ExportVocabulary.WorkdayEntryHashes, ExportFieldType.EntryHashes);

    [Fact]
    public void An_instant_is_iso_8601_with_the_offset_of_its_zone_always_signed_and_with_milliseconds_only_when_it_has_them()
    {
        var start = Instant.FromUtc(2027, 1, 4, 14, 0);

        Format(At, start.InZone(MexicoCity)).ShouldBe("2027-01-04T08:00:00-06:00");
        Format(At, Instant.FromUtc(2027, 7, 5, 15, 30).InZone(Tijuana)).ShouldBe("2027-07-05T08:30:00-07:00");
        Format(At, start.InUtc()).ShouldBe("2027-01-04T14:00:00+00:00");
        Format(At, start.PlusNanoseconds(250_000_000).InZone(MexicoCity)).ShouldBe("2027-01-04T08:00:00.25-06:00");
        Format(At, start.PlusNanoseconds(7_000_000).InZone(MexicoCity)).ShouldBe("2027-01-04T08:00:00.007-06:00");
    }

    [Theory]
    [InlineData(0, ExportColumnFormat.Default, "0")]
    [InlineData(510, ExportColumnFormat.Default, "510")]
    [InlineData(510, ExportColumnFormat.HoursAndMinutes, "08:30")]
    [InlineData(0, ExportColumnFormat.HoursAndMinutes, "00:00")]
    [InlineData(59, ExportColumnFormat.HoursAndMinutes, "00:59")]
    [InlineData(1500, ExportColumnFormat.HoursAndMinutes, "25:00")]
    [InlineData(60_061, ExportColumnFormat.HoursAndMinutes, "1001:01")]
    [InlineData(-90, ExportColumnFormat.HoursAndMinutes, "-01:30")]
    public void Minutes_are_a_whole_number_or_hours_and_minutes_without_a_limit_of_hours(int minutes, ExportColumnFormat format, string text) =>
        ExportCellFormatter.Format(Minutes, format, minutes).ShouldBe(text);

    [Fact]
    public void A_date_is_iso_or_day_month_and_year()
    {
        var date = new LocalDate(2027, 1, 31);

        Format(Date, date).ShouldBe("2027-01-31");
        ExportCellFormatter.Format(Date, ExportColumnFormat.DayMonthYear, date).ShouldBe("31/01/2027");
        Format(Date, new LocalDate(812, 3, 4)).ShouldBe("0812-03-04");
    }

    [Fact]
    public void Yes_or_no_is_true_and_false_or_si_and_no()
    {
        Format(Yes, true).ShouldBe("true");
        Format(Yes, false).ShouldBe("false");
        ExportCellFormatter.Format(Yes, ExportColumnFormat.YesNo, true).ShouldBe("Sí");
        ExportCellFormatter.Format(Yes, ExportColumnFormat.YesNo, false).ShouldBe("No");
    }

    [Fact]
    public void The_flags_are_joined_with_a_vertical_bar_in_ordinal_order_and_none_is_empty()
    {
        Format(Flags, (string[])["OutOfSequence", "MissingPunch", "ExcessOverLegal"]).ShouldBe("ExcessOverLegal|MissingPunch|OutOfSequence");
        Format(Flags, Array.Empty<string>()).ShouldBe(string.Empty);
    }

    [Fact]
    public void An_entryHash_is_its_32_bytes_in_lowercase_hexadecimal_and_several_go_in_the_order_given_joined_with_a_vertical_bar()
    {
        var first = SHA256.HashData("entry 3"u8);
        var second = SHA256.HashData("entry 4"u8);

        // As the *_entry_hash of datos/correcciones.csv (BLK-F1-030 part 30e): lowercase hexadecimal, never formula-guarded.
        Format(Hash, (ReadOnlyMemory<byte>)first).ShouldBe(Convert.ToHexStringLower(first));
        Format(Hash, (ReadOnlyMemory<byte>)first).ShouldBe(Format(Hash, (ReadOnlyMemory<byte>)first).ToLowerInvariant());

        // SUPUESTO 60 of the BLK-F1-031 note: the separator of the flags, in the order of their seq, which the row gives; none is empty.
        ExportCellFormatter.EntryHashSeparator.ShouldBe(ExportCellFormatter.FlagSeparator);
        Format(Hashes, (IReadOnlyList<ReadOnlyMemory<byte>>)[second, first])
            .ShouldBe($"{Convert.ToHexStringLower(second)}|{Convert.ToHexStringLower(first)}", "the formatter does not reorder them: the row gives them by seq");
        Format(Hashes, (IReadOnlyList<ReadOnlyMemory<byte>>)[]).ShouldBe(string.Empty);
        ExportVocabulary.Admits(ExportFieldType.EntryHash, ExportColumnFormat.Default).ShouldBeTrue();
    }

    [Fact]
    public void An_entryHash_that_is_not_of_32_bytes_or_not_bytes_fails_instead_of_being_written()
    {
        Should.Throw<InvalidOperationException>(() => Format(Hash, (ReadOnlyMemory<byte>)new byte[31])).Message.ShouldContain(ExportVocabulary.PunchEntryHash);
        Should.Throw<InvalidOperationException>(() => Format(Hashes, (IReadOnlyList<ReadOnlyMemory<byte>>)[new byte[32], new byte[33]]));
        Should.Throw<InvalidOperationException>(() => Format(Hash, Convert.ToHexStringLower(new byte[32])));
        Should.Throw<InvalidOperationException>(() => Format(Hash, new byte[32]));
        Should.Throw<InvalidOperationException>(() => Format(Hashes, (ReadOnlyMemory<byte>)new byte[32]));
    }

    [Fact]
    public void Numbers_use_the_invariant_culture_whatever_the_culture_of_the_server()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Format(Coordinate, -99.1332081m).ShouldBe("-99.1332081");
            Format(Whole, 1_234_567).ShouldBe("1234567");
            Format(Whole, 9_876_543_210L).ShouldBe("9876543210");
            ExportCellFormatter.Format(Minutes, ExportColumnFormat.Default, 12_345).ShouldBe("12345");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_text_is_written_as_it_is_and_no_value_is_empty()
    {
        Format(Text, "Ana María Pérez").ShouldBe("Ana María Pérez");
        foreach (var field in new[] { Text, Whole, Coordinate, Minutes, Date, At, Yes, Flags, Hash, Hashes })
        {
            Format(field, null).ShouldBe(string.Empty);
        }
    }

    [Fact]
    public void A_value_that_is_not_of_the_kind_of_its_field_fails_instead_of_being_written()
    {
        Should.Throw<InvalidOperationException>(() => Format(Minutes, 510L)).Message.ShouldContain("workday.effectiveMinutes");
        Should.Throw<InvalidOperationException>(() => Format(At, Instant.FromUtc(2027, 1, 4, 14, 0)));
        Should.Throw<InvalidOperationException>(() => Format(Date, "2027-01-31"));
        Should.Throw<InvalidOperationException>(() => Format(Coordinate, 19.43));
        Should.Throw<InvalidOperationException>(() => Format(Text, 1));
        Should.Throw<InvalidOperationException>(() => Format(Yes, "Sí"));
        Should.Throw<InvalidOperationException>(() => Format(Flags, "MissingPunch"));
    }

    [Fact]
    public void A_format_the_kind_of_the_field_does_not_admit_fails() =>
        Should.Throw<InvalidOperationException>(() => ExportCellFormatter.Format(Date, ExportColumnFormat.HoursAndMinutes, new LocalDate(2027, 1, 31)))
            .Message.ShouldContain("HoursAndMinutes");

    private static string Format(ExportField field, object? value) => ExportCellFormatter.Format(field, ExportColumnFormat.Default, value);
}
