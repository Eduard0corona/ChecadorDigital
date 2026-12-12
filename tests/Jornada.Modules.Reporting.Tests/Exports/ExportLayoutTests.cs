using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Exports.ExportRows;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The columns of a file for one request (RN-242): the order and the headers of the template, and the exact coordinates empty unless the request includes
/// them (PRV-035, RF-AUT-002 CA2).
/// </summary>
public sealed class ExportLayoutTests
{
    private static readonly ExportFileDefinition Punches = File(
        ExportVocabulary.Punches,
        new ExportColumnDefinition("punch.folio", "Folio"),
        new ExportColumnDefinition("punch.latitude", "Latitud"),
        new ExportColumnDefinition("punch.longitude", "Longitud"),
        new ExportColumnDefinition("punch.municipalityCode", "Municipio"));

    [Fact]
    public void The_cells_follow_the_order_and_the_formats_of_the_template()
    {
        var file = File(
            ExportVocabulary.Workdays,
            new ExportColumnDefinition("workday.date", "Fecha", ExportColumnFormat.DayMonthYear),
            new ExportColumnDefinition("employee.number", "Número"),
            new ExportColumnDefinition("workday.effectiveMinutes", "Horas", ExportColumnFormat.HoursAndMinutes),
            new ExportColumnDefinition("workday.effectiveMinutes", "Minutos"),
            new ExportColumnDefinition("workday.start", "Inicio"));
        var row = new DictionaryRow(new()
        {
            ["workday.date"] = new LocalDate(2027, 1, 4),
            ["employee.number"] = "E-0042",
            ["workday.effectiveMinutes"] = 480,
            ["workday.start"] = Instant.FromUtc(2027, 1, 4, 15, 2).InZone(MexicoCity),
        });

        var layout = ExportLayout.For(file, includeSensitive: false);

        layout.Headers.ShouldBe(["Fecha", "Número", "Horas", "Minutos", "Inicio"]);
        layout.Cells(row).ShouldBe(["04/01/2027", "E-0042", "08:00", "480", "2027-01-04T09:02:00-06:00"]);
    }

    [Fact]
    public void By_default_the_exact_coordinates_stay_as_empty_columns_and_their_values_are_never_read()
    {
        var row = new DictionaryRow(new() { ["punch.folio"] = "P-1", ["punch.municipalityCode"] = "19039" });

        var layout = ExportLayout.For(Punches, includeSensitive: false);

        layout.Headers.ShouldBe(["Folio", "Latitud", "Longitud", "Municipio"]);
        layout.Columns.Select(static column => column.Withheld).ShouldBe([false, true, true, false]);
        layout.Cells(row).ShouldBe(["P-1", string.Empty, string.Empty, "19039"]);
        row.Read.ShouldBe(["punch.folio", "punch.municipalityCode"]);
    }

    [Fact]
    public void A_request_that_includes_them_with_a_justification_gets_the_exact_coordinates()
    {
        var row = new DictionaryRow(new()
        {
            ["punch.folio"] = "P-1",
            ["punch.latitude"] = 25.6866142m,
            ["punch.longitude"] = -100.3161126m,
            ["punch.municipalityCode"] = "19039",
        });

        var layout = ExportLayout.For(Punches, includeSensitive: true);

        layout.Columns.ShouldAllBe(static column => !column.Withheld);
        layout.Cells(row).ShouldBe(["P-1", "25.6866142", "-100.3161126", "19039"]);
    }

    [Fact]
    public void A_value_the_row_lacks_is_an_empty_cell()
    {
        var row = new DictionaryRow(new() { ["punch.folio"] = "P-1", ["punch.municipalityCode"] = null });

        ExportLayout.For(Punches, includeSensitive: false).Cells(row).ShouldBe(["P-1", string.Empty, string.Empty, string.Empty]);
    }

    [Fact]
    public void A_file_that_names_a_field_its_data_set_lacks_fails_instead_of_dropping_the_column()
    {
        var file = File(ExportVocabulary.Workdays, new ExportColumnDefinition("punch.folio", "Folio"));

        Should.Throw<InvalidOperationException>(() => ExportLayout.For(file, includeSensitive: false)).Message.ShouldContain("punch.folio");
    }
}
