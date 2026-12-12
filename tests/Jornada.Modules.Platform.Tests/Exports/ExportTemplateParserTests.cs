using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Domain.Exports;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Exports;

/// <summary>
/// The <c>DefinitionJson</c> of an authority export template (RN-242, RF-AUT-006): what fits is read as it is, and what does not is rejected with the path
/// and the reason in Spanish, never skipped.
/// </summary>
public sealed class ExportTemplateParserTests
{
    private const string Column = """{ "field": "employee.number", "header": "Número de empleado" }""";

    private const string NameProblem =
        "files[0].name: debe tener de 1 a 31 letras minúsculas sin acento, dígitos o guiones, y empezar con letra o dígito.";

    private const string HeaderProblem =
        "files[0].columns[0].header: el encabezado debe ser un texto de 1 a 80 caracteres sin espacios al inicio ni al final.";

    private const string FormulaProblem = "files[0].columns[0].header: el encabezado no puede empezar con =, +, - ni @.";

    [Fact]
    public void A_template_with_a_file_of_each_format_is_read_with_its_columns_in_order_and_their_formats()
    {
        var json = """
            {
              "schema": "jornada-export-template/v1",
              "files": [
                {
                  "name": "jornadas",
                  "dataset": "workdays",
                  "format": "csv",
                  "separator": ";",
                  "columns": [
                    { "field": "employee.number", "header": "Número de empleado" },
                    { "field": "workday.date", "header": "Fecha", "format": "dd/MM/yyyy" },
                    { "field": "workday.start", "header": "Inicio" },
                    { "field": "workday.effectiveMinutes", "header": "Tiempo efectivo", "format": "hh:mm" },
                    { "field": "workday.ordinaryMinutes", "header": "Minutos ordinarios", "format": "minutes" },
                    { "field": "workday.noAgreement", "header": "Sin convenio aceptado", "format": "si-no" }
                  ]
                },
                {
                  "name": "marcajes",
                  "dataset": "punches",
                  "format": "xlsx",
                  "columns": [
                    { "field": "punch.folio", "header": "Folio" },
                    { "field": "punch.latitude", "header": "Latitud" }
                  ]
                },
                {
                  "name": "plantilla-2027",
                  "dataset": "employees",
                  "format": "pdf",
                  "title": "Trabajadores del periodo",
                  "columns": [ { "field": "employment.end", "header": "Baja", "format": "yyyy-MM-dd" } ]
                }
              ]
            }
            """;

        var definition = ExportTemplateParser.Parse(json, out var problems);

        problems.ShouldBeEmpty();
        definition.ShouldNotBeNull();
        definition.Files.Select(static file => (file.Name, file.Dataset, file.Format, file.Separator, file.Title)).ShouldBe(
        [
            ("jornadas", ExportVocabulary.Workdays, ExportFileFormat.Csv, ';', null),
            ("marcajes", ExportVocabulary.Punches, ExportFileFormat.Xlsx, ',', null),
            ("plantilla-2027", ExportVocabulary.Employees, ExportFileFormat.Pdf, ',', "Trabajadores del periodo"),
        ]);
        definition.Files[0].Columns.ShouldBe(
        [
            new ExportColumnDefinition("employee.number", "Número de empleado"),
            new ExportColumnDefinition("workday.date", "Fecha", ExportColumnFormat.DayMonthYear),
            new ExportColumnDefinition("workday.start", "Inicio"),
            new ExportColumnDefinition("workday.effectiveMinutes", "Tiempo efectivo", ExportColumnFormat.HoursAndMinutes),
            new ExportColumnDefinition("workday.ordinaryMinutes", "Minutos ordinarios"),
            new ExportColumnDefinition("workday.noAgreement", "Sin convenio aceptado", ExportColumnFormat.YesNo),
        ]);
        definition.Files[2].Columns.ShouldBe([new ExportColumnDefinition("employment.end", "Baja")]);
    }

    [Theory]
    [InlineData(",", ',')]
    [InlineData("|", '|')]
    [InlineData("\\t", '\t')]
    public void A_csv_takes_each_separator_it_admits(string token, char separator)
    {
        var definition = ExportTemplateParser.Parse(Template($$"""{ "name": "a", "dataset": "workdays", "format": "csv", "separator": "{{token}}", "columns": [{{Column}}] }"""), out var problems);

        problems.ShouldBeEmpty();
        definition!.Files[0].Separator.ShouldBe(separator);
    }

    [Theory]
    [InlineData("not json", "La definición: no es un JSON válido.")]
    [InlineData("""{ "schema": "jornada-export-template/v1", "files": [], }""", "La definición: no es un JSON válido.")]
    [InlineData("""/* comment */ { "schema": "jornada-export-template/v1", "files": [] }""", "La definición: no es un JSON válido.")]
    [InlineData("[]", "La definición: debe ser un objeto.")]
    [InlineData("""{ "schema": "jornada-export-template/v1", "files": [], "extra": 1 }""", "La definición: la propiedad \"extra\" no existe; las válidas son: schema, files.")]
    [InlineData("""{ "schema": "jornada-export-template/v2", "files": [] }""", "schema: debe ser \"jornada-export-template/v1\".")]
    [InlineData("""{ "files": [] }""", "schema: debe ser \"jornada-export-template/v1\".")]
    [InlineData("""{ "schema": "jornada-export-template/v1", "files": [] }""", "files: debe ser una lista de 1 a 10 archivos.")]
    [InlineData("""{ "schema": "jornada-export-template/v1", "files": {} }""", "files: debe ser una lista de 1 a 10 archivos.")]
    [InlineData("""{ "schema": "jornada-export-template/v1", "schema": "jornada-export-template/v1", "files": [] }""", "La definición: la propiedad \"schema\" está repetida.")]
    public void A_definition_that_is_not_an_object_of_the_schema_with_its_files_is_rejected(string json, string problem)
    {
        ExportTemplateParser.Parse(json, out var problems).ShouldBeNull();

        problems.ShouldContain(problem);
    }

    [Theory]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv", "columns": [{ "field": "employee.number", "header": "\ud800" }] }""")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv", "columns": [{ "field": "employee.number", "header": "N\udc00" }] }""")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv", "\udc00": 1, "columns": [{{Column}}] }""")]
    public void A_text_or_a_name_with_a_lone_surrogate_of_utf16_is_a_definition_that_is_not_json_never_an_exception(string file)
    {
        ExportTemplateParser.Parse(Template(file.Replace("{{Column}}", Column, StringComparison.Ordinal)), out var problems).ShouldBeNull();

        problems.ShouldBe(["La definición: no es un JSON válido."]);
    }

    [Fact]
    public void A_pair_of_surrogates_of_utf16_is_read_as_its_character()
    {
        var definition = ExportTemplateParser.Parse(
            Template("""{ "name": "a", "dataset": "workdays", "format": "csv", "columns": [{ "field": "employee.number", "header": "N\ud83d\ude00" }] }"""),
            out var problems);

        problems.ShouldBeEmpty();
        definition!.Files[0].Columns[0].Header.ShouldBe("N\U0001F600");
    }

    [Fact]
    public void A_definition_longer_than_its_limit_is_rejected_before_it_is_read()
    {
        var json = Template(CsvFile("a")) + new string(' ', ExportTemplateParser.MaxJsonLength);

        ExportTemplateParser.Parse(json, out var problems).ShouldBeNull();

        problems.ShouldBe(["La definición: mide más de 64 KiB."]);
    }

    [Fact]
    public void A_template_with_more_files_than_its_limit_is_rejected()
    {
        var files = string.Join(", ", Enumerable.Range(0, ExportTemplateParser.MaxFiles + 1).Select(static index => CsvFile($"a{index}")));

        ExportTemplateParser.Parse(Template(files), out var problems).ShouldBeNull();

        problems.ShouldBe(["files: debe ser una lista de 1 a 10 archivos."]);
    }

    [Theory]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv", "columns": [COLUMN], "sheet": "x" }""",
        "files[0]: la propiedad \"sheet\" no existe; las válidas son: name, dataset, format, separator, title, columns.")]
    [InlineData("""{ "name": "a", "name": "b", "dataset": "workdays", "format": "csv", "columns": [COLUMN] }""", "files[0]: la propiedad \"name\" está repetida.")]
    [InlineData("\"a\"", "files[0]: debe ser un objeto.")]
    [InlineData("""{ "dataset": "workdays", "format": "csv", "columns": [COLUMN] }""", NameProblem)]
    [InlineData("""{ "name": "Jornadas", "dataset": "workdays", "format": "csv", "columns": [COLUMN] }""", NameProblem)]
    [InlineData("""{ "name": "-jornadas", "dataset": "workdays", "format": "csv", "columns": [COLUMN] }""", NameProblem)]
    [InlineData("""{ "name": "jornadas_2027", "dataset": "workdays", "format": "csv", "columns": [COLUMN] }""", NameProblem)]
    [InlineData("""{ "name": "jornadas-del-periodo-de-inspeccion", "dataset": "workdays", "format": "csv", "columns": [COLUMN] }""", NameProblem)]
    [InlineData("""{ "name": "a", "dataset": "corrections", "format": "csv", "columns": [COLUMN] }""", "files[0].dataset: debe ser uno de: workdays, punches, employees.")]
    [InlineData("""{ "name": "a", "format": "csv", "columns": [COLUMN] }""", "files[0].dataset: debe ser uno de: workdays, punches, employees.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "json", "columns": [COLUMN] }""", "files[0].format: debe ser csv, xlsx o pdf.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "CSV", "columns": [COLUMN] }""", "files[0].format: debe ser csv, xlsx o pdf.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv", "separator": ":", "columns": [COLUMN] }""",
        "files[0].separator: debe ser \",\", \";\", \"|\" o un tabulador.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "xlsx", "separator": ";", "columns": [COLUMN] }""", "files[0].separator: solo aplica a un archivo csv.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv", "title": "Jornadas", "columns": [COLUMN] }""", "files[0].title: solo aplica a un archivo pdf.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "xlsx", "title": "Jornadas", "columns": [COLUMN] }""", "files[0].title: solo aplica a un archivo pdf.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "pdf", "columns": [COLUMN] }""",
        "files[0].title: el título de un pdf debe ser un texto de 1 a 120 caracteres sin espacios al inicio ni al final.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "pdf", "title": "=HYPERLINK(1)", "columns": [COLUMN] }""",
        "files[0].title: el título de un pdf no puede empezar con =, +, - ni @.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv", "columns": [] }""", "files[0].columns: debe ser una lista de 1 a 60 columnas.")]
    [InlineData("""{ "name": "a", "dataset": "workdays", "format": "csv" }""", "files[0].columns: debe ser una lista de 1 a 60 columnas.")]
    public void A_file_with_an_unknown_property_a_bad_name_or_a_dataset_format_separator_or_title_it_does_not_admit_is_rejected(string file, string problem)
    {
        ExportTemplateParser.Parse(Template(file.Replace("COLUMN", Column, StringComparison.Ordinal)), out var problems).ShouldBeNull();

        problems.ShouldContain(problem);
    }

    [Fact]
    public void Two_files_with_the_same_name_are_rejected_even_with_another_format()
    {
        var json = Template(CsvFile("jornadas") + ", " + CsvFile("jornadas").Replace("\"csv\"", "\"xlsx\"", StringComparison.Ordinal));

        ExportTemplateParser.Parse(json, out var problems).ShouldBeNull();

        problems.ShouldBe(["files[1]: el nombre \"jornadas\" ya lo usa otro archivo de la plantilla."]);
    }

    [Fact]
    public void A_file_with_more_columns_than_its_limit_is_rejected()
    {
        var columns = string.Join(
            ", ",
            Enumerable.Range(0, ExportTemplateParser.MaxColumns + 1).Select(static index => $$"""{ "field": "employee.number", "header": "Número {{index}}" }"""));

        ExportTemplateParser.Parse(Template($$"""{ "name": "a", "dataset": "workdays", "format": "csv", "columns": [{{columns}}] }"""), out var problems).ShouldBeNull();

        problems.ShouldBe(["files[0].columns: debe ser una lista de 1 a 60 columnas."]);
    }

    [Theory]
    [InlineData("""{ "field": "employee.number", "header": "Número", "width": 10 }""",
        "files[0].columns[0]: la propiedad \"width\" no existe; las válidas son: field, header, format.")]
    [InlineData("""{ "header": "Número" }""", "files[0].columns[0].field: es obligatorio.")]
    [InlineData("""{ "field": 1, "header": "Número" }""", "files[0].columns[0].field: es obligatorio.")]
    [InlineData("""{ "field": "punch.folio", "header": "Folio" }""", "files[0].columns[0].field: el campo \"punch.folio\" no existe en este conjunto de datos.")]
    [InlineData("""{ "field": "employee.curp", "header": "CURP" }""", "files[0].columns[0].field: el campo \"employee.curp\" no existe en este conjunto de datos.")]
    [InlineData("""{ "field": "Workday.date", "header": "Fecha" }""", "files[0].columns[0].field: el campo \"Workday.date\" no existe en este conjunto de datos.")]
    [InlineData("""{ "field": "employee.number" }""", HeaderProblem)]
    [InlineData("""{ "field": "employee.number", "header": "" }""", HeaderProblem)]
    [InlineData("""{ "field": "employee.number", "header": " Número" }""", HeaderProblem)]
    [InlineData("""{ "field": "employee.number", "header": "Número\n" }""", HeaderProblem)]
    [InlineData("""{ "field": "employee.number", "header": "Número\tde empleado" }""",
        "files[0].columns[0].header: el encabezado no puede tener saltos de línea, tabuladores ni otros caracteres de control.")]
    [InlineData("""{ "field": "employee.number", "header": "=1+1" }""", FormulaProblem)]
    [InlineData("""{ "field": "employee.number", "header": "+52" }""", FormulaProblem)]
    [InlineData("""{ "field": "employee.number", "header": "-x" }""", FormulaProblem)]
    [InlineData("""{ "field": "employee.number", "header": "@SUM(A1)" }""", FormulaProblem)]
    [InlineData("""{ "field": "workday.date", "header": "Fecha", "format": "MM/dd/yyyy" }""",
        "files[0].columns[0].format: debe ser minutes, hh:mm, yyyy-MM-dd, dd/MM/yyyy, true-false o si-no.")]
    [InlineData("""{ "field": "workday.date", "header": "Fecha", "format": 1 }""",
        "files[0].columns[0].format: debe ser minutes, hh:mm, yyyy-MM-dd, dd/MM/yyyy, true-false o si-no.")]
    [InlineData("""{ "field": "workday.date", "header": "Fecha", "format": "hh:mm" }""", "files[0].columns[0].format: \"hh:mm\" no aplica al campo \"workday.date\".")]
    [InlineData("""{ "field": "workday.start", "header": "Inicio", "format": "yyyy-MM-dd" }""",
        "files[0].columns[0].format: \"yyyy-MM-dd\" no aplica al campo \"workday.start\".")]
    [InlineData("""{ "field": "workday.exempt", "header": "Exento", "format": "minutes" }""",
        "files[0].columns[0].format: \"minutes\" no aplica al campo \"workday.exempt\".")]
    [InlineData("""{ "field": "employee.name", "header": "Nombre", "format": "si-no" }""", "files[0].columns[0].format: \"si-no\" no aplica al campo \"employee.name\".")]
    [InlineData("""{ "field": "workday.entryHashes", "header": "Hashes", "format": "minutes" }""",
        "files[0].columns[0].format: \"minutes\" no aplica al campo \"workday.entryHashes\".")]
    [InlineData("""{ "field": "punch.entryHash", "header": "Hash" }""",
        "files[0].columns[0].field: el campo \"punch.entryHash\" no existe en este conjunto de datos.")]
    public void A_column_with_an_unknown_property_a_field_its_dataset_lacks_a_bad_header_or_a_format_its_kind_does_not_admit_is_rejected(string column, string problem)
    {
        ExportTemplateParser.Parse(Template($$"""{ "name": "a", "dataset": "workdays", "format": "csv", "columns": [{{column}}] }"""), out var problems).ShouldBeNull();

        problems.ShouldContain(problem);
    }

    [Fact]
    public void The_references_to_the_chain_are_columns_of_the_workdays_and_the_punches_that_a_template_names_like_any_other_with_the_default_format()
    {
        var definition = ExportTemplateParser.Parse(
            Template("""
                { "name": "jornadas", "dataset": "workdays", "format": "csv", "separator": "|",
                  "columns": [ { "field": "workday.date", "header": "Fecha" }, { "field": "workday.entryHashes", "header": "Hashes de los marcajes" } ] },
                { "name": "marcajes", "dataset": "punches", "format": "csv",
                  "columns": [ { "field": "punch.folio", "header": "Folio" }, { "field": "punch.entryHash", "header": "Hash" } ] }
                """),
            out var problems);

        problems.ShouldBeEmpty();
        definition.ShouldNotBeNull().Files.SelectMany(static file => file.Columns).Select(static column => (column.Field, column.Format)).ShouldBe(
        [
            ("workday.date", ExportColumnFormat.Default),
            (ExportVocabulary.WorkdayEntryHashes, ExportColumnFormat.Default),
            ("punch.folio", ExportColumnFormat.Default),
            (ExportVocabulary.PunchEntryHash, ExportColumnFormat.Default),
        ]);
    }

    [Fact]
    public void Two_columns_of_a_file_with_the_same_header_in_any_case_are_rejected_but_the_same_field_with_two_formats_is_not()
    {
        var repeated = Template("""
            { "name": "a", "dataset": "workdays", "format": "csv", "columns": [
              { "field": "workday.effectiveMinutes", "header": "Tiempo efectivo" },
              { "field": "workday.effectiveMinutes", "header": "TIEMPO EFECTIVO", "format": "hh:mm" } ] }
            """);
        var twoFormats = Template("""
            { "name": "a", "dataset": "workdays", "format": "csv", "columns": [
              { "field": "workday.effectiveMinutes", "header": "Minutos efectivos" },
              { "field": "workday.effectiveMinutes", "header": "Horas efectivas", "format": "hh:mm" } ] }
            """);

        ExportTemplateParser.Parse(repeated, out var problems).ShouldBeNull();
        problems.ShouldBe(["files[0].columns[1].header: el encabezado \"TIEMPO EFECTIVO\" ya lo usa otra columna del archivo."]);
        ExportTemplateParser.Parse(twoFormats, out problems).ShouldNotBeNull();
        problems.ShouldBeEmpty();
    }

    [Fact]
    public void Every_problem_is_reported_with_its_path_up_to_the_limit()
    {
        var columns = string.Join(", ", Enumerable.Range(0, 30).Select(static index => $$"""{ "field": "unknown.{{index}}", "header": "C{{index}}" }"""));

        ExportTemplateParser.Parse(Template($$"""{ "name": "A", "dataset": "workdays", "format": "csv", "columns": [{{columns}}] }"""), out var problems).ShouldBeNull();

        problems.Count.ShouldBe(ExportTemplateParser.MaxProblems);
        problems[0].ShouldBe(NameProblem);
        problems[1].ShouldBe("files[0].columns[0].field: el campo \"unknown.0\" no existe en este conjunto de datos.");
    }

    private static string Template(string files) => $$"""{ "schema": "jornada-export-template/v1", "files": [{{files}}] }""";

    private static string CsvFile(string name) => $$"""{ "name": "{{name}}", "dataset": "workdays", "format": "csv", "columns": [{{Column}}] }""";
}
