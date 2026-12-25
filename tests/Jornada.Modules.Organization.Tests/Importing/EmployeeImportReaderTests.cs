using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Jornada.Modules.Organization.Importing;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The CSV of the import of workers as a spreadsheet writes it (RF-ADM-007, UX-079; BLK-F1-009 part 9f-1): the encoding and the separator, the header
/// against the template, each value converted and validated, and the problems by row and column without the values.
/// </summary>
public sealed class EmployeeImportReaderTests
{
    private static readonly LocalDate Today = new(2026, 12, 5);

    private const string Header = "numero_empleado,rfc_razon_social,nombre,primer_apellido,correo,celular,fecha_ingreso,periodicidad_pago,centro";

    [Fact]
    public void RF_ADM_007_a_file_of_the_template_in_utf8_with_commas_gives_its_rows_normalized_to_the_vocabulary_of_the_api()
    {
        var file = Read(
            "﻿" + EmployeeImportColumns.TemplateHeader + "\r\n"
            + " e-001 ,cpr990101ab1,Ana María,Zamora,Peña,,ana@example.com,55 1234 5678,hegg560427mvzrrl04,,123-4567-890-1,,sí,2026-01-15,01/06/2020,Quincenal,no,CDMX-01,ADM,Analista,E-000\r\n"
            + "E-002,CPR990101AB1,Bruno,Ríos,,Bruno R.,,+14155550123,,,,,,15/1/2026,,semanal,X,CDMX-01,,,\r\n");

        file.Separator.ShouldBe(',');
        file.EncodingName.ShouldBe("utf-8");
        file.Columns.ShouldBe(EmployeeImportColumns.All);
        file.Rows.Count.ShouldBe(2);

        var ana = file.Rows[0];
        ana.Errors.ShouldBeEmpty();
        ana.RowNumber.ShouldBe(2);
        ana.EmployerRfc.ShouldBe("CPR990101AB1");
        ana.WorkSiteCode.ShouldBe("CDMX-01");
        ana.DepartmentCode.ShouldBe("ADM");
        ana.ManagerEmployeeNumber.ShouldBe("E-000");
        ana.Position.ShouldBe("Analista");
        ana.Employment.EmployerId.ShouldBeNull("the employer is resolved against the organization later");
        ana.Employment.EmployeeNumber.ShouldBe("E-001");
        ana.Employment.HireDate.ShouldBe("2026-01-15");
        ana.Employment.SeniorityDate.ShouldBe("2020-06-01");
        ana.Employment.PayPeriodFrequency.ShouldBe("Semimonthly");
        ana.Employment.IsTrustedPosition.ShouldBe(false);
        ana.Person.GivenNames.ShouldBe("Ana María");
        ana.Person.SecondFamilyName.ShouldBe("Peña");
        ana.Person.DisplayName.ShouldBeNull();
        ana.Person.Phone.ShouldBe("+525512345678");
        ana.Person.Curp.ShouldBe("HEGG560427MVZRRL04");
        ana.Person.Nss.ShouldBe("12345678901");
        ana.Person.OvertimeRestricted.ShouldBe(true);
        ana.Person.UsesKioskOnly.ShouldBe(false);

        var bruno = file.Rows[1];
        bruno.Errors.ShouldBeEmpty();
        bruno.Person.DisplayName.ShouldBe("Bruno R.");
        bruno.Person.Email.ShouldBeNull();
        bruno.Person.Phone.ShouldBe("+14155550123");
        bruno.Employment.HireDate.ShouldBe("2026-01-15");
        bruno.Employment.PayPeriodFrequency.ShouldBe("Weekly");
        bruno.Employment.IsTrustedPosition.ShouldBe(true);
        bruno.DepartmentCode.ShouldBeNull();
        bruno.ManagerEmployeeNumber.ShouldBeNull();
    }

    [Fact]
    public void RF_ADM_007_a_file_of_excel_in_spanish_comes_in_windows_1252_with_semicolons_and_keeps_its_accents()
    {
        var bytes = Encoding.Latin1.GetBytes(
            "Número_Empleado;RFC razón social;Nombre;Primer-Apellido;fecha_ingreso;periodicidad_pago;centro\r\n"
            + "E-003;CPR990101AB1;Íñigo;Núñez;2026-02-01;Catorcenal;CDMX-01\r\n");
        bytes.ShouldContain((byte)0xF1, "ñ is one byte in Windows-1252, and not valid UTF-8");

        var (file, problem) = EmployeeImportReader.Read(bytes, Today);

        problem.ShouldBeNull();
        file.ShouldNotBeNull();
        file.Separator.ShouldBe(';');
        file.EncodingName.ShouldBe("windows-1252");
        var row = file.Rows.ShouldHaveSingleItem();
        row.Errors.ShouldBeEmpty();
        row.Person.GivenNames.ShouldBe("Íñigo");
        row.Person.FamilyName.ShouldBe("Núñez");
        row.Employment.PayPeriodFrequency.ShouldBe("Biweekly14");
        row.Person.UsesKioskOnly.ShouldBe(true, "without e-mail nor mobile the worker punches at a kiosk only (RF-ADM-006 CA1)");
    }

    [Fact]
    public void RF_ADM_007_a_unicode_text_of_excel_comes_in_utf16_with_tabs()
    {
        var text = "numero_empleado\trfc_razon_social\tnombre\tprimer_apellido\tfecha_ingreso\tperiodicidad_pago\tcentro\r\nE-004\tCPR990101AB1\tZoé\tLópez\t2026-03-01\tmensual\tCDMX-01\r\n";
        byte[] bytes = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)];

        var (file, problem) = EmployeeImportReader.Read(bytes, Today);

        problem.ShouldBeNull();
        file!.Separator.ShouldBe('\t');
        file.EncodingName.ShouldBe("utf-16");
        file.Rows.ShouldHaveSingleItem().Person.GivenNames.ShouldBe("Zoé");
    }

    [Fact]
    public void RF_ADM_007_quoted_values_keep_their_separators_quotes_and_line_breaks_and_rows_are_numbered_as_in_the_spreadsheet()
    {
        var file = Read(
            Header + ",puesto\n"
            + "E-005,CPR990101AB1,\"Luis, Jr.\",\"O\"\"Neil\",,,2026-01-01,mensual,CDMX-01,\"Jefe de\nturno\"\n"
            + "\n"
            + ",,,,,,,,,\n"
            + "E-006,CPR990101AB1,Eva,Sol,,,2026-01-01,mensual,CDMX-01,");

        file.Rows.Select(static row => row.RowNumber).ShouldBe([2, 5], "a blank row is skipped but keeps its number; a line break between quotes is the same row");
        file.Rows[0].Errors.ShouldBeEmpty();
        file.Rows[0].Person.GivenNames.ShouldBe("Luis, Jr.");
        file.Rows[0].Person.FamilyName.ShouldBe("O\"Neil");
        file.Rows[0].Position.ShouldBe("Jefe de\nturno");
        file.Rows[1].Errors.ShouldBeEmpty();
        file.Rows[1].Position.ShouldBeNull();
    }

    [Fact]
    public void RF_ADM_007_CA1_a_file_of_500_rows_with_12_errors_shows_the_12_with_their_row_column_and_reason_and_the_rest_are_valid()
    {
        var lines = new StringBuilder(Header + "\n");
        string[] broken =
        [
            "E-{0},CPR990101AB1,,Zamora,,,2026-01-01,mensual,CDMX-01", // no given names
            "E-{0},CPR990101AB1,Ana,,,,2026-01-01,mensual,CDMX-01", // no family name
            "E-{0},CPR990101AB1,Ana,Zamora,no-es-correo,,2026-01-01,mensual,CDMX-01",
            "E-{0},CPR990101AB1,Ana,Zamora,,55-1234,2026-01-01,mensual,CDMX-01", // a mobile of 6 digits
            "E-{0},CPR990101AB1,Ana,Zamora,,,31/02/2026,mensual,CDMX-01", // a day that does not exist
            "E-{0},CPR990101AB1,Ana,Zamora,,,01/01/26,mensual,CDMX-01", // a year of two digits
            "E-{0},CPR990101AB1,Ana,Zamora,,,2026-01-01,diario,CDMX-01",
            "E-{0},CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,", // no work site
            "E {0},CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01", // a space in the number
            "E-{0},,Ana,Zamora,,,2026-01-01,mensual,CDMX-01", // no employer
            "E-{0},CPR990101AB1,Ana,Zamora,,,,mensual,CDMX-01", // no hire date
            "E-{0},CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01,sobra", // one value too many
        ];
        for (var index = 1; index <= 500; index++)
        {
            var line = index % 40 == 0 ? broken[(index / 40) - 1] : "E-{0},CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01";
            lines.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, line, index)).Append('\n');
        }

        var file = Read(lines.ToString());

        file.Rows.Count.ShouldBe(500);
        file.Rows.Count(static row => row.IsValid).ShouldBe(488);
        var errors = file.Rows.Where(static row => !row.IsValid).Select(static row => (row.RowNumber, row.Errors.ShouldHaveSingleItem().Column)).ToList();
        errors.ShouldBe(
        [
            (41, "nombre"), (81, "primer_apellido"), (121, "correo"), (161, "celular"), (201, "fecha_ingreso"), (241, "fecha_ingreso"),
            (281, "periodicidad_pago"), (321, "centro"), (361, "numero_empleado"), (401, "rfc_razon_social"), (441, "fecha_ingreso"), (481, null),
        ]);
        file.Rows.SelectMany(static row => row.Errors).ShouldAllBe(static error => error.Message.Length > 0);
    }

    [Fact]
    public void RF_ADM_007_the_reasons_of_a_row_never_carry_its_values()
    {
        var file = Read(
            EmployeeImportColumns.TemplateHeader + "\n"
            + "E-007,CPR990101AB1,Ana,Zamora,,,ana@@example.com,99,HEGG560427MVZRRL05,ABC123,123,2030-01-01,quizá,2026-01-01,2026-02-01,mensual,tal vez,CDMX-01,,,E-007\n");

        var row = file.Rows.ShouldHaveSingleItem();
        row.Errors.Select(static error => error.Column).ShouldBe(
            ["celular", "fecha_nacimiento", "jefe_numero_empleado", "sin_horas_extra", "puesto_de_confianza", "correo", "curp", "rfc", "nss", "fecha_antiguedad"],
            ignoreOrder: true);
        var reasons = string.Join("\n", row.Errors.Select(static error => error.Message));
        foreach (var value in new[] { "ana@@example.com", "HEGG560427MVZRRL05", "ABC123", "2030-01-01", "quizá", "tal vez", "E-007" })
        {
            reasons.ShouldNotContain(value);
        }
    }

    [Fact]
    public void TST_088_a_date_of_birth_in_the_file_becomes_only_the_days_of_16_and_18_and_is_never_kept()
    {
        var file = Read(
            Header + ",fecha_nacimiento\n"
            + "E-010,CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01,2011-03-20\n" // 15: turns 16 in 2027
            + "E-011,CPR990101AB1,Luis,Mora,,,2026-01-01,mensual,CDMX-01,20/07/2009\n" // 17: turns 18 in 2027
            + "E-012,CPR990101AB1,Eva,Sol,,,2026-01-01,mensual,CDMX-01,1990-05-05\n" // of age
            + "E-013,CPR990101AB1,Zoé,Paz,,,2026-01-01,mensual,CDMX-01,2012-02-29\n" // born on 29 February
            + "E-014,CPR990101AB1,Iván,Gil,,,2026-01-01,mensual,CDMX-01,2008-12-05\n"); // turns 18 today

        file.Rows.ShouldAllBe(static row => row.IsValid);
        (file.Rows[0].Person.Age16Date, file.Rows[0].Person.MajorityDate).ShouldBe(("2027-03-20", "2029-03-20"));
        (file.Rows[1].Person.Age16Date, file.Rows[1].Person.MajorityDate).ShouldBe(((string?)null, "2027-07-20"));
        (file.Rows[2].Person.Age16Date, file.Rows[2].Person.MajorityDate).ShouldBe(((string?)null, (string?)null));
        (file.Rows[3].Person.Age16Date, file.Rows[3].Person.MajorityDate).ShouldBe(("2028-02-29", "2030-03-01"), "2028 is a leap year; 2030 is not");
        (file.Rows[4].Person.Age16Date, file.Rows[4].Person.MajorityDate).ShouldBe(((string?)null, (string?)null));

        // The rows are what is kept of the file (ImportJobRow): the date of birth is in none of them, in any form.
        var kept = JsonSerializer.Serialize(file.Rows);
        foreach (var birth in new[] { "2011-03-20", "20/07/2009", "2009-07-20", "1990-05-05", "2012-02-29", "2008-12-05" })
        {
            kept.ShouldNotContain(birth);
        }
    }

    [Fact]
    public void RF_ADM_007_a_number_or_a_curp_repeated_in_the_file_is_an_error_of_the_later_row_and_never_two_workers()
    {
        var file = Read(
            Header + ",curp\n"
            + "E-020,CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01,HEGG560427MVZRRL04\n"
            + "e-020,CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01,\n" // the same number once normalized
            + "E-020,OTR990101AB2,Ana,Zamora,,,2026-01-01,mensual,CDMX-01,\n" // the same number in another employer
            + "E-021,CPR990101AB1,Eva,Sol,,,2026-01-01,mensual,CDMX-01,hegg560427mvzrrl04\n");

        file.Rows[0].Errors.ShouldBeEmpty();
        file.Rows[1].Errors.ShouldHaveSingleItem().ShouldBe(new ImportCellError("numero_empleado", "El número de empleado ya viene en la fila 2 con la misma razón social."));
        file.Rows[2].Errors.ShouldBeEmpty();
        file.Rows[3].Errors.ShouldHaveSingleItem().ShouldBe(new ImportCellError("curp", "La CURP ya viene en la fila 2."));
    }

    [Theory]
    [InlineData("", "ImportFileEmpty")]
    [InlineData("﻿", "ImportFileEmpty")]
    [InlineData("numero_empleado,rfc_razon_social,nombre,primer_apellido,fecha_ingreso,periodicidad_pago,centro,color\n", "ImportUnknownColumn")]
    [InlineData("E-001,CPR990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01\n", "ImportUnknownColumn")] // a file without its header
    [InlineData("numero_empleado,rfc_razon_social,nombre,primer_apellido,fecha_ingreso,periodicidad_pago,centro,Nombre\n", "ImportRepeatedColumn")]
    [InlineData("numero_empleado,nombre,primer_apellido,fecha_ingreso\n", "ImportMissingColumns")]
    [InlineData("numero_empleado,rfc_razon_social,nombre,primer_apellido,fecha_ingreso,periodicidad_pago,centro\nE-001,\"CPR,Ana,Zamora\n", "ImportFileMalformed")]
    [InlineData("numero_empleado\0rfc", "ImportFileNotText")]
    public void RF_ADM_007_a_file_that_cannot_be_read_is_refused_whole_with_its_reason(string text, string code)
    {
        var (file, problem) = EmployeeImportReader.Read(Encoding.UTF8.GetBytes(text), Today);

        file.ShouldBeNull();
        problem.ShouldNotBeNull().Code.ShouldBe(code);
        ImportFailureCodes.IsKnown(problem.Code).ShouldBeTrue("the job keeps the code of the reader in FailureCode, a closed list (9f-2b-2)");
        problem.Message.ShouldNotContain("E-001");
        problem.Message.ShouldNotContain("color");
    }

    [Fact]
    public void RF_ADM_007_the_missing_columns_are_named_and_trailing_empty_columns_of_a_spreadsheet_are_ignored()
    {
        var (_, problem) = EmployeeImportReader.Read(Encoding.UTF8.GetBytes("numero_empleado,nombre,primer_apellido,fecha_ingreso\n"), Today);
        problem!.Message.ShouldBe("Faltan columnas de la plantilla: rfc_razon_social, periodicidad_pago, centro.");

        var file = Read(Header + ",,\nE-030,CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01,,\n");
        file.Rows.ShouldHaveSingleItem().Errors.ShouldBeEmpty();
    }

    [Fact]
    public void RF_ADM_007_a_file_of_more_than_20000_rows_or_20_mb_is_refused()
    {
        var rows = new StringBuilder(Header + "\n");
        for (var index = 0; index <= ImportLimits.MaxRows; index++)
        {
            rows.Append("E-1,CPR990101AB1,Ana,Zamora,,,2026-01-01,mensual,CDMX-01\n");
        }

        EmployeeImportReader.Read(Encoding.UTF8.GetBytes(rows.ToString()), Today).Problem.ShouldNotBeNull().Code.ShouldBe(ImportFailureCodes.TooManyRows);
        EmployeeImportReader.Read(new byte[ImportLimits.MaxBytes + 1], Today).Problem.ShouldNotBeNull().Code.ShouldBe(ImportFailureCodes.FileTooLarge);
    }

    [Fact]
    public void RF_ADM_007_a_file_of_20000_rows_is_read_in_a_few_seconds()
    {
        var text = new StringBuilder(EmployeeImportColumns.TemplateHeader + "\r\n");
        for (var index = 1; index <= ImportLimits.MaxRows; index++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"E-{index},CPR990101AB1,Ana María,Zamora,Peña,,ana{index}@example.com,55{index:D8},,,,,no,15/01/2026,,quincenal,no,CDMX-01,ADM,Analista,E-1\r\n");
        }

        var bytes = Encoding.UTF8.GetBytes(text.ToString());
        var watch = Stopwatch.StartNew();
        var (file, problem) = EmployeeImportReader.Read(bytes, Today);
        watch.Stop();

        problem.ShouldBeNull();
        file!.Rows.Count.ShouldBe(ImportLimits.MaxRows);
        file.Rows.Count(static row => row.IsValid).ShouldBe(ImportLimits.MaxRows - 1, "the first row names itself as its manager");
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("Numero Empleado", "numero_empleado")]
    [InlineData("  NÚMERO-EMPLEADO ", "numero_empleado")]
    [InlineData("Periodicidad de pago", null)]
    [InlineData("jefe_numero_empleado", "jefe_numero_empleado")]
    public void RF_ADM_007_a_header_names_its_column_without_minding_case_accents_or_how_words_are_joined(string header, string? column) =>
        (EmployeeImportColumns.Named(header)?.Name).ShouldBe(column);

    private static EmployeeImportFile Read(string text)
    {
        var (file, problem) = EmployeeImportReader.Read(Encoding.UTF8.GetBytes(text), Today);
        problem.ShouldBeNull(problem?.Message);
        return file.ShouldNotBeNull();
    }
}
