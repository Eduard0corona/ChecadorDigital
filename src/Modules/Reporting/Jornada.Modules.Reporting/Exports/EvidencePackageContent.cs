using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Verifier;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// The paths and the fixed files of an evidence package (04 REP-028, 05 §5.7, ADR-IMP-010 point 9; BLK-F1-030 part 30d-1): <c>LEEME.txt</c>, the template
/// in <c>plantilla/</c> and the files of the template in <c>datos/</c>. The paths of <c>ledger/</c>, <c>pruebas/</c> and <c>anclajes/</c> are those of
/// <see cref="PackageV1"/>.
/// </summary>
internal static class EvidencePackageContent
{
    /// <summary>The notes for the reader (05 §5.7, 04 REP-028).</summary>
    public const string ReadmePath = "LEEME.txt";

    /// <summary>The folder of the files of the template (04 REP-028: <c>datos/jornadas.csv</c>).</summary>
    public const string DataFolder = "datos/";

    /// <summary>The folder of the template used (04 REP-028: <c>plantilla/{id}.json</c>).</summary>
    public const string TemplateFolder = "plantilla/";

    private const string Line = "\r\n";

    /// <summary>The path of a file of the template in the package: <c>datos/{name}.{extension}</c>.</summary>
    /// <param name="fileName">The name of the file as the generator writes it (<c>jornadas.csv</c>).</param>
    public static string DataPath(string fileName) => DataFolder + fileName;

    /// <summary>
    /// The rows the manifest declares of a file of the template in <c>datos/</c>: those of a CSV, and none (null) for an XLSX (BLK-F1-029 part 29h-1),
    /// since <c>jornada-manifest/v1</c> gives rows only to a <c>.csv</c> or a <c>.jsonl</c>, the files whose lines <c>jornada-verify</c> counts. The
    /// rows of an XLSX still count in the rows of the export (06 ENT-ExportJob <c>RowCount</c>).
    /// </summary>
    /// <param name="file">A file of the template as the generator wrote it.</param>
    public static long? ManifestRows(GeneratedExportFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.FileName.EndsWith(".csv", StringComparison.Ordinal) ? file.RowCount : null;
    }

    /// <summary>
    /// The path of the template version in the package: <c>plantilla/{id}.json</c>, with the id of the version (06 ENT-AuthorityExportTemplate) as a
    /// lowercase UUID. <c>SUPUESTO:</c> the <c>{id}</c> of REP-028 is the id of the version the request chose, the one <c>rep.ExportJob.TemplateId</c>
    /// keeps; its code and number are in the <c>template</c> of the manifest.
    /// </summary>
    /// <param name="templateId">The template version.</param>
    public static string TemplatePath(Guid templateId) => TemplateFolder + LedgerV1.FormatId(templateId) + ".json";

    /// <summary>
    /// The bytes of <c>plantilla/{id}.json</c>: the definition of the template version in the shape of its <c>DefinitionJson</c>
    /// (<see cref="ExportTemplateDefinition.Schema"/>), written again from the parsed definition in its canonical form (JCS, 05 §5.3), so that the same
    /// version always gives the same bytes: <c>separator</c> only in a CSV, <c>title</c> only in a PDF, and the <c>format</c> of a column only when it
    /// is not the one of its kind.
    /// </summary>
    /// <param name="definition">The definition of the template version.</param>
    public static byte[] Template(ExportTemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var files = new JsonArray();
        foreach (var file in definition.Files)
        {
            var node = new JsonObject
            {
                ["name"] = file.Name,
                ["dataset"] = file.Dataset,
                ["format"] = file.Format switch
                {
                    ExportFileFormat.Csv => "csv",
                    ExportFileFormat.Xlsx => "xlsx",
                    ExportFileFormat.Pdf => "pdf",
                    _ => throw new InvalidOperationException($"The export file {file.Name} has a format this version does not name."),
                },
                ["columns"] = new JsonArray([.. file.Columns.Select(static column => (JsonNode)Column(column))]),
            };
            if (file.Format == ExportFileFormat.Csv)
            {
                node["separator"] = file.Separator.ToString();
            }

            if (file.Format == ExportFileFormat.Pdf && file.Title is { } title)
            {
                node["title"] = title;
            }

            files.Add(node);
        }

        return Jcs.Canonicalize(new JsonObject { ["schema"] = ExportTemplateDefinition.Schema, ["files"] = files });
    }

    /// <summary>
    /// The bytes of <c>LEEME.txt</c> (04 REP-028): what the package is, its scope, reason and reference, its contents, how to verify it, the texts of the
    /// corrections, the acts on the agreement and the note of probative scope on the hours of the punches captured offline (RN-007), in Spanish of
    /// Mexico, UTF-8 with BOM and CRLF like the CSV files. Fixed text but for the folio, the code of verification, the period, the reason and the
    /// reference, the same values as <c>manifest.json</c>: no name, no RFC, no id of a worker. The reference is written on one line (a control character
    /// becomes a space).
    /// </summary>
    /// <param name="folio">The folio of the package (the export).</param>
    /// <param name="verificationCode">Its code of verification.</param>
    /// <param name="dates">The period.</param>
    /// <param name="reasonCode">The reason (<see cref="ExportReasonCode"/>).</param>
    /// <param name="reference">The reference.</param>
    public static byte[] Readme(Guid folio, string verificationCode, DateInterval dates, string reasonCode, string reference)
    {
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(reference);
        var text = new StringBuilder();
        void Add(string line = "") => text.Append(line).Append(Line);

        Add("PAQUETE PROBATORIO DEL REGISTRO DE JORNADA");
        Add();
        Add(FormattableString.Invariant($"Folio: {LedgerV1.FormatId(folio)}"));
        Add($"Código de verificación: {verificationCode}");
        Add(FormattableString.Invariant($"Periodo: del {Day(dates.Start)} al {Day(dates.End)}"));
        Add($"Motivo: {ReasonLabel(reasonCode)}");
        Add($"Referencia: {OneLine(reference)}");
        Add();
        Add("QUÉ ES");
        Add("Este paquete contiene el registro electrónico de jornada de las personas trabajadoras de la razón social, los centros de trabajo y el");
        Add("periodo que declara manifest.json, con la evidencia de integridad para que un tercero lo verifique sin acceso a los sistemas del patrón:");
        Add("la cadena de hashes de cada persona trabajadora, los anclajes diarios en almacenamiento inmutable y las pruebas de inclusión. El");
        Add("manifiesto (manifest.json) declara el alcance, el motivo, el corte de cada cadena, la versión del sistema y de la plantilla, y el SHA-256,");
        Add("el tamaño y las filas de cada archivo; manifest.jws es su firma electrónica.");
        Add();
        Add("CONTENIDO");
        Add("- manifest.json: el manifiesto (jornada-manifest/v1).");
        Add("- manifest.jws: la firma JWS ES256 de los bytes exactos de manifest.json, con la carga separada (jornada-signature/v1).");
        Add("- datos/: los archivos de la plantilla de formato; correcciones.csv, la bitácora de toda corrección del periodo por sección con el seq");
        Add("  y el hash de la entrada de la cadena de cada evento; y convenios.csv, los actos de cada persona trabajadora sobre el convenio de");
        Add("  registro de la razón social tal como los registra su cadena, con el seq y el hash de su entrada; los CSV van en UTF-8 con BOM.");
        Add("- plantilla/: la versión de la plantilla de formato usada.");
        Add("- ledger/{id}.jsonl: los tramos de la cadena canónica de cada persona trabajadora (jornada-ledger/v1), una entrada por línea.");
        Add("- pruebas/{fecha}/{id}.json: la prueba de inclusión de la última entrada de una persona trabajadora en un día UTC anclado (jornada-proof/v1).");
        Add("- anclajes/{fecha}.json: el anclaje diario de cada día del paquete, tal como se guardó en almacenamiento inmutable (jornada-anchor/v1).");
        Add();
        Add("CÓMO VERIFICAR");
        Add("1. Cada archivo listado en manifest.json está en el paquete con su tamaño y su SHA-256, y no hay ningún otro.");
        Add("2. manifest.jws verifica sobre los bytes de manifest.json con la llave pública de su \"kid\", publicada en /.well-known/jwks.json del");
        Add("   sitio de verificación.");
        Add("3. Cada tramo de ledger/ se recalcula línea por línea desde la hoja de la prueba de su día base (o desde la génesis si empieza en la");
        Add("   entrada 1); el tramo que termina en el corte termina en el hash que declara manifest.json.");
        Add("4. Cada prueba de pruebas/ verifica contra el anclaje de su día en anclajes/, y cada anclaje está encadenado al del día anterior.");
        Add("5. Cada seq de datos/correcciones.csv (evento_seq, original_seq, aplicacion_seq) está en un tramo de ledger/{trabajador_id}.jsonl, y su");
        Add("   hash (evento_entry_hash, original_entry_hash, aplicacion_entry_hash, en hexadecimal) es el de esa entrada recalculado en el paso 3; la");
        Add("   entrada de un evento_seq tiene por source el evento_id, y la de un original_seq, el marcaje_id. Igual, cada seq de datos/convenios.csv");
        Add("   está en un tramo de ledger/{trabajador_id}.jsonl, su entry_hash es el de esa entrada, y la entrada es de type AgreementAccepted, tiene");
        Add("   por source el acto_id y su body dice la version_convenio_id, la accion, el canal y el contenido_sha256 (en base64url) de la fila.");
        Add("La herramienta jornada-verify y el verificador de referencia en Python hacen los pasos 1 a 4; el paso 5 se hace con los archivos de");
        Add("datos/correcciones.csv, datos/convenios.csv y ledger/. El folio o el código de verificación permiten consultar el paquete en el sitio de");
        Add("verificación.");
        Add();
        Add("TEXTOS DE LAS CORRECCIONES");
        Add("datos/correcciones.csv lleva el texto del motivo de cada corrección (motivo_texto) y el de la justificación de la resolución del patrón");
        Add("(justificacion_texto, en la fila de su evento EmployerResolved; en las demás filas, justificacion_texto y justificacion_suprimida van");
        Add("vacías). La respuesta de la persona trabajadora y la evidencia van solo como compromiso (nota_compromiso, evidencia_compromiso), sin");
        Add("su texto. Un texto que la política de retención suprimió va vacío, con motivo_suprimido o justificacion_suprimida en true, y su");
        Add("compromiso se conserva; un texto no suprimido nunca va vacío.");
        Add("La sal de los compromisos no va en el paquete: un texto no se puede comprobar contra su compromiso con los archivos del paquete.");
        Add("En los CSV, un texto escrito por una persona que empieza con =, +, -, @, un tabulador o un retorno de carro lleva antepuesto un");
        Add("apóstrofo (') para que una hoja de cálculo no lo ejecute como fórmula. En datos/correcciones.csv también lo lleva un valor en base64url");
        Add("que empieza con - (motivo_compromiso, evento_contenido_sha256, nota_compromiso, evidencia_compromiso). Ese apóstrofo no es parte del");
        Add("valor: para comparar un compromiso con la cadena, se quita el apóstrofo inicial. Los *_entry_hash, en hexadecimal, nunca lo llevan.");
        Add();
        Add("CONVENIOS DE REGISTRO");
        Add("datos/convenios.csv lleva, de cada persona trabajadora del paquete, sus actos sobre el convenio de registro de la razón social (una");
        Add("aceptación o un rechazo en la app o el portal, o una aceptación en papel, por el contrato colectivo o por el reglamento interior que");
        Add("registró RH), tomados de su cadena: en la sección anterior_al_periodo, su último acto anterior al primer día del periodo y, si fue un");
        Add("rechazo, también su última aceptación anterior; en la sección en_el_periodo, cada acto del periodo hasta el corte. Una persona");
        Add("trabajadora sin ningún acto hasta el fin del periodo lleva una sola fila en la sección sin_convenio. La fecha (registrado_en) es la");
        Add("hora del servidor que registró el acto, en la zona de referencia de la persona trabajadora; contenido_sha256 es el SHA-256 del texto");
        Add("de la versión aceptada o rechazada, en hexadecimal. El paquete no lleva el número de la versión, si después se publicó otra, ni la");
        Add("referencia que RH registró con un papel: la cadena no los registra.");
        Add();
        Add("NOTA DE ALCANCE PROBATORIO");
        Add("Las horas de los marcajes capturados sin conexión son estimaciones: no son tiempos certificados ni prueba independiente de cuándo");
        Add("ocurrió el marcaje. La ventana que acompaña a cada una (la última sincronización verificada, cuando existe, y la recepción) solo sirve");
        Add("para evaluar su plausibilidad.");
        Add("Los días posteriores al último día anclado, y los días con entradas posteriores al corte, no llevan prueba de inclusión: sus entradas");
        Add("se enlazan por la cadena con la base de su tramo y con el corte que declara el manifiesto, pero ningún anclaje prueba cuándo existieron.");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>The name of a reason in the package, as the web names it; the code itself for a reason this version does not know.</summary>
    /// <param name="reasonCode">The code (<see cref="ExportReasonCode"/>).</param>
    internal static string ReasonLabel(string reasonCode) =>
        Enum.TryParse<ExportReasonCode>(reasonCode, ignoreCase: false, out var reason) && Enum.IsDefined(reason)
            ? reason switch
            {
                ExportReasonCode.Inspection => "Inspección",
                ExportReasonCode.Lawsuit => "Juicio",
                ExportReasonCode.InternalAudit => "Auditoría interna",
                ExportReasonCode.EmployeeRequest => "Solicitud del trabajador",
                _ => "Otro",
            }
            : reasonCode;

    private static JsonObject Column(ExportColumnDefinition column)
    {
        var node = new JsonObject { ["field"] = column.Field, ["header"] = column.Header };
        if (column.Format != ExportColumnFormat.Default)
        {
            node["format"] = column.Format switch
            {
                ExportColumnFormat.HoursAndMinutes => "hh:mm",
                ExportColumnFormat.DayMonthYear => "dd/MM/yyyy",
                ExportColumnFormat.YesNo => "si-no",
                _ => throw new InvalidOperationException($"The column {column.Field} has a format this version does not name."),
            };
        }

        return node;
    }

    private static string Day(LocalDate date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string OneLine(string text) =>
        string.Create(text.Length, text, static (span, value) =>
        {
            for (var index = 0; index < value.Length; index++)
            {
                span[index] = char.IsControl(value[index]) ? ' ' : value[index];
            }
        });
}
