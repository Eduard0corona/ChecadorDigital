using System.Text;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Verifier;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The fixed files of the evidence package (04 REP-028; BLK-F1-030 part 30d-1): the code of verification, the template in its canonical form and the
/// notes for the reader.
/// </summary>
public sealed class EvidencePackageContentTests
{
    private static readonly Guid Folio = Guid.Parse("0199e000-0000-7000-8000-00000000f001");

    [Fact]
    public void A_code_of_verification_is_12_characters_of_crockford_base32_in_three_groups_drawn_at_random()
    {
        var codes = Enumerable.Range(0, 2_000).Select(static _ => VerificationCodes.New()).ToList();
        codes.ShouldAllBe(code => VerificationCodes.IsValid(code) && code.Length == 14 && code[4] == '-' && code[9] == '-');
        codes.Distinct(StringComparer.Ordinal).Count().ShouldBe(codes.Count);
        codes.SelectMany(static code => code.Replace("-", string.Empty, StringComparison.Ordinal)).Distinct().Order()
            .ShouldBe(VerificationCodes.Alphabet.Order(), "every character of the alphabet appears, and nothing else");

        // The form of 07 and of the manifest: no I, L, O or U, no lowercase, three groups of 4.
        VerificationCodes.IsValid("V7Q2-K9M4-XP3D").ShouldBeTrue();
        foreach (var wrong in new[] { "V7Q2-K9M4-XP3I", "V7Q2-K9M4-XP3L", "V7Q2-K9M4-XP3O", "V7Q2-K9M4-XP3U", "v7q2-k9m4-xp3d", "V7Q2K9M4XP3D", "V7Q2-K9M4-XP3D\n", "", null })
        {
            VerificationCodes.IsValid(wrong).ShouldBeFalse(wrong);
        }
    }

    [Fact]
    public void The_template_goes_in_the_package_as_the_canonical_form_of_its_definition()
    {
        var definition = new ExportTemplateDefinition(
        [
            new ExportFileDefinition("jornadas", ExportVocabulary.Workdays, ExportFileFormat.Csv, ';', null,
            [
                new ExportColumnDefinition("workday.date", "Fecha", ExportColumnFormat.DayMonthYear),
                new ExportColumnDefinition("workday.effectiveMinutes", "Horas efectivas", ExportColumnFormat.HoursAndMinutes),
                new ExportColumnDefinition("workday.isHoliday", "¿Festivo?", ExportColumnFormat.YesNo),
                new ExportColumnDefinition("employee.name", "Nombre"),
            ]),
            new ExportFileDefinition("resumen", ExportVocabulary.Employees, ExportFileFormat.Pdf, ',', "Resumen \"oficial\"", [new ExportColumnDefinition("employee.name", "Nombre")]),
        ]);

        var bytes = EvidencePackageContent.Template(definition);

        Jcs.IsCanonical(bytes).ShouldBeTrue();
        Encoding.UTF8.GetString(bytes).ShouldBe(
            "{\"files\":["
            + "{\"columns\":[{\"field\":\"workday.date\",\"format\":\"dd/MM/yyyy\",\"header\":\"Fecha\"},"
            + "{\"field\":\"workday.effectiveMinutes\",\"format\":\"hh:mm\",\"header\":\"Horas efectivas\"},"
            + "{\"field\":\"workday.isHoliday\",\"format\":\"si-no\",\"header\":\"¿Festivo?\"},"
            + "{\"field\":\"employee.name\",\"header\":\"Nombre\"}],"
            + "\"dataset\":\"workdays\",\"format\":\"csv\",\"name\":\"jornadas\",\"separator\":\";\"},"
            + "{\"columns\":[{\"field\":\"employee.name\",\"header\":\"Nombre\"}],\"dataset\":\"employees\",\"format\":\"pdf\",\"name\":\"resumen\","
            + "\"title\":\"Resumen \\\"oficial\\\"\"}],"
            + "\"schema\":\"jornada-export-template/v1\"}");
        EvidencePackageContent.Template(definition).ShouldBe(bytes, "the same version, the same bytes");
        EvidencePackageContent.TemplatePath(Guid.Parse("0199E000-0000-7000-8000-0000000007E1")).ShouldBe("plantilla/0199e000-0000-7000-8000-0000000007e1.json");
        PackageV1.IsPath(EvidencePackageContent.TemplatePath(Guid.NewGuid())).ShouldBeTrue();
        PackageV1.IsPath(EvidencePackageContent.ReadmePath).ShouldBeTrue();
    }

    [Fact]
    public void The_notes_say_what_the_package_is_its_scope_reason_and_reference_how_to_verify_it_and_that_offline_hours_are_estimates()
    {
        var bytes = EvidencePackageContent.Readme(
            Folio, "V7Q2-K9M4-XP3D", new DateInterval(new LocalDate(2027, 3, 1), new LocalDate(2027, 3, 31)), "Lawsuit", "Expediente 12/2027\r\nfoja 3");

        bytes.Take(3).ShouldBe(Encoding.UTF8.GetPreamble(), "UTF-8 with BOM, like the CSV files");
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        text.Replace("\r\n", string.Empty, StringComparison.Ordinal).ShouldNotContain('\n');
        text.Replace("\r\n", string.Empty, StringComparison.Ordinal).ShouldNotContain('\r');
        text.ShouldEndWith("\r\n");
        text.ShouldContain("Folio: 0199e000-0000-7000-8000-00000000f001\r\n");
        text.ShouldContain("Código de verificación: V7Q2-K9M4-XP3D\r\n");
        text.ShouldContain("Periodo: del 2027-03-01 al 2027-03-31\r\n");
        text.ShouldContain("Motivo: Juicio\r\n");
        text.ShouldContain("Referencia: Expediente 12/2027  foja 3\r\n", Case.Sensitive, "the reference on one line");
        text.ShouldContain("CÓMO VERIFICAR");
        text.ShouldContain("jornada-verify");
        text.ShouldContain("/.well-known/jwks.json");
        text.ShouldContain("Las horas de los marcajes capturados sin conexión son estimaciones", Case.Sensitive);
        text.ShouldContain("no llevan prueba de inclusión");
        text.ShouldContain("5. Cada seq de datos/correcciones.csv (evento_seq, original_seq, aplicacion_seq) está en un tramo de ledger/", Case.Sensitive);
        text.ShouldContain("(evento_entry_hash, original_entry_hash, aplicacion_entry_hash, en hexadecimal) es el de esa entrada recalculado en el paso 3", Case.Sensitive);
        text.ShouldContain("TEXTOS DE LAS CORRECCIONES");
        text.ShouldContain("con motivo_suprimido o justificacion_suprimida en true", Case.Sensitive);
        text.ShouldContain("La sal de los compromisos no va en el paquete", Case.Sensitive);
        text.ShouldContain("apóstrofo (') para que una hoja de cálculo no lo ejecute como fórmula. En datos/correcciones.csv también lo lleva un valor en base64url", Case.Sensitive);
        text.ShouldContain("Ese apóstrofo no es parte del\r\nvalor: para comparar un compromiso con la cadena, se quita el apóstrofo inicial.", Case.Sensitive);
        text.ShouldContain("y convenios.csv, los actos de cada persona trabajadora sobre el convenio de", Case.Sensitive);
        text.ShouldContain("Igual, cada seq de datos/convenios.csv\r\n   está en un tramo de ledger/{trabajador_id}.jsonl, su entry_hash es el de esa entrada", Case.Sensitive);
        text.ShouldContain("el paso 5 se hace con los archivos de\r\ndatos/correcciones.csv, datos/convenios.csv y ledger/.", Case.Sensitive);
        text.ShouldContain("CONVENIOS DE REGISTRO");
        text.ShouldContain("en la sección anterior_al_periodo, su último acto anterior al primer día del periodo", Case.Sensitive);
        text.ShouldContain("lleva una sola fila en la sección sin_convenio", Case.Sensitive);
        text.ShouldContain("El paquete no lleva el número de la versión, si después se publicó otra, ni la\r\nreferencia que RH registró con un papel", Case.Sensitive);

        // The same request, the same bytes.
        EvidencePackageContent.Readme(
            Folio, "V7Q2-K9M4-XP3D", new DateInterval(new LocalDate(2027, 3, 1), new LocalDate(2027, 3, 31)), "Lawsuit", "Expediente 12/2027\r\nfoja 3")
            .ShouldBe(bytes);
    }

    [Theory]
    [InlineData("Inspection", "Inspección")]
    [InlineData("Lawsuit", "Juicio")]
    [InlineData("InternalAudit", "Auditoría interna")]
    [InlineData("EmployeeRequest", "Solicitud del trabajador")]
    [InlineData("Other", "Otro")]
    [InlineData("Arbitration", "Arbitration")]
    [InlineData("7", "7")]
    public void Each_reason_has_the_name_the_web_gives_it(string code, string label) => EvidencePackageContent.ReasonLabel(code).ShouldBe(label);

    [Fact]
    public void The_manifest_declares_the_rows_of_a_csv_of_the_template_and_none_of_an_xlsx_as_jornada_manifest_v1_asks()
    {
        var csv = new GeneratedExportFile("jornadas.csv", AuthorityExportGenerator.CsvContentType, 4, new byte[32], 120);
        var xlsx = new GeneratedExportFile("jornadas.xlsx", AuthorityExportGenerator.XlsxContentType, 4, new byte[32], 4_096);

        (EvidencePackageContent.ManifestRows(csv), EvidencePackageContent.ManifestRows(xlsx)).ShouldBe((4L, (long?)null));
        EvidencePackageContent.DataPath(xlsx.FileName).ShouldBe("datos/jornadas.xlsx");
    }
}
