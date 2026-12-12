using System.Globalization;
using System.Text;

namespace Jornada.Verifier.Cli;

/// <summary>
/// The report of <c>jornada-verify</c> in text, es-MX (BLK-F1-031 part 31b-1): the package, one line per step, the first findings of each step that
/// fails, the start of the chain of anchors accepted without network (SUPUESTO 6 and 39 of the plan), the first break and the first break of a chain
/// (worker and <c>seq</c>), and the result with its exit code. The report itself carries codes, never text (ADR-IMP-012); this is its only reader for
/// people. Every text that comes from the package (paths, the code of verification) goes through <see cref="Escape"/>.
/// </summary>
internal static class ReportText
{
    /// <summary>The findings of a step that the text lists; <c>--json</c> lists them all (up to the 1000 of the report).</summary>
    internal const int ListedFindings = 20;

    /// <summary>The text of the report.</summary>
    /// <param name="report">The report.</param>
    /// <param name="ownKeys">Whether the JWK Set came from <c>--jwks</c> (else it is the one embedded in the CLI).</param>
    internal static string Write(VerifyReportV1 report, bool ownKeys)
    {
        ArgumentNullException.ThrowIfNull(report);
        var text = new StringBuilder();
        Line(text, $"jornada-verify {VerifyCommand.Version} · verificación sin red · llaves: {(ownKeys ? "las de --jwks" : "las de la herramienta")}");
        var package = report.Package;
        Line(text, $"Folio: {package.Folio?.ToString("D") ?? "(no se pudo leer)"}");
        Line(text, $"Código de verificación: {(package.VerificationCode is { } code ? Escape(code) : "(no se pudo leer)")}");
        Line(text, $"SHA-256 de manifest.json: {(package.ManifestSha256 is { } sha256 ? Convert.ToHexStringLower(sha256.Span) : "(no hay un manifest.json legible)")}");
        Line(text, $"Llave de la firma (kid): {package.Kid ?? "(no se pudo leer)"}");
        Line(text, string.Empty);
        foreach (var step in report.Steps)
        {
            Line(text, $"Paso {(int)step.Step} · {StepName(step.Step)}: {Status(step)}");
            foreach (var finding in step.Findings.Take(ListedFindings))
            {
                Line(text, $"    - {Finding(finding)}");
            }

            var rest = step.Findings.Count - Math.Min(step.Findings.Count, ListedFindings) + step.Omitted;
            if (rest > 0)
            {
                Line(text, $"    … y {Count(rest)} más (--json los lista).");
            }
        }

        if (report.AnchorStart is { } start)
        {
            Line(text, string.Empty);
            Line(text, $"Inicio de la cadena de anclajes: sin red se aceptó, sin poder comprobarlo, el enlace del anclaje del {Date(start.Date)} con el del día");
            Line(text, $"anterior (prevAnchorSha256 {Convert.ToHexStringLower(start.PrevAnchorSha256.Span)}). Nada en el paquete prueba ese anclaje anterior;");
            Line(text, "solo la verificación en línea (--online) lo compara con el testigo público.");
        }

        if (report.FirstBreak is { } first)
        {
            Line(text, string.Empty);
            Line(text, $"Primera ruptura: paso {(int)first.Step}, {Finding(first.Finding)}");
            if (report.ChainBreak is { } chain && chain != first)
            {
                Line(text, $"Primera ruptura de una cadena: paso {(int)chain.Step}, {Finding(chain.Finding)}");
            }
        }

        Line(text, string.Empty);
        Line(text, report.Verdict switch
        {
            VerifyVerdict.Intact => $"Resultado: ÍNTEGRO (código {report.ExitCode}): pasaron todos los pasos.",
            VerifyVerdict.Mismatch => $"Resultado: NO COINCIDE (código {report.ExitCode}): el paquete tiene al menos una ruptura.",
            _ => $"Resultado: INCOMPLETO (código {report.ExitCode}): no hay rupturas, pero algo no se pudo evaluar.",
        });
        return text.ToString();
    }

    /// <summary>
    /// A text of the package as the report text shows it: a backslash, and every control or format character (C0, C1, the controls of bidirectional
    /// text, zero-width characters, the separators of line and paragraph), are written <c>\u{XXXX}</c>, so a name cannot move the cursor, color the
    /// terminal, reorder what follows or start a line that looks like the report's own.
    /// </summary>
    internal static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var escaped = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (rune.Value == '\\' || category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
            {
                escaped.Append(CultureInfo.InvariantCulture, $"\\u{{{rune.Value:X4}}}");
            }
            else
            {
                escaped.Append(rune.ToString());
            }
        }

        return escaped.ToString();
    }

    /// <summary>The name of a step in es-MX.</summary>
    internal static string StepName(VerifyStep step) => step switch
    {
        VerifyStep.Files => "Archivos contra manifest.json",
        VerifyStep.Signature => "Firma de manifest.jws",
        VerifyStep.Chains => "Cadenas de registros (ledger/)",
        VerifyStep.Proofs => "Pruebas de inclusión (pruebas/)",
        VerifyStep.Anchors => "Cadena de anclajes (anclajes/)",
        VerifyStep.Data => "Datos contra las entradas (datos/)",
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "A report has six steps."),
    };

    /// <summary>Why a step was not evaluated, in es-MX.</summary>
    internal static string ReasonText(VerifyReason reason) => reason switch
    {
        VerifyReason.NoKeys => "no hay llaves para verificar la firma (la herramienta aún no trae las de producción; use --jwks con el JWKS publicado)",
        VerifyReason.NoManifest => "no hay un manifest.json que se pueda usar",
        VerifyReason.UnsupportedVersion => "manifest.json es de una versión que esta herramienta no conoce",
        VerifyReason.NotImplemented => "esta versión de la herramienta aún no evalúa este paso",
        VerifyReason.NoAnchors => "el manifiesto no tiene un rango de anclajes: nada liga las cadenas a un anclaje",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "A reason of the report."),
    };

    /// <summary>What a finding means, in es-MX.</summary>
    internal static string CodeText(VerifyFindingCode code) => code switch
    {
        VerifyFindingCode.MissingManifest => "el paquete no tiene manifest.json",
        VerifyFindingCode.DuplicateEntry => "la ruta está más de una vez en el paquete",
        VerifyFindingCode.CaseCollision => "otra ruta del paquete solo difiere en mayúsculas y minúsculas",
        VerifyFindingCode.UnreadableEntry => "no se puede leer: dañada, cifrada, con una compresión no admitida o con un error de lectura",
        VerifyFindingCode.TooLarge => "es más grande de lo que la herramienta lee en memoria",
        VerifyFindingCode.ManifestNotCanonical => "manifest.json no está en su forma canónica",
        VerifyFindingCode.ManifestMalformed => "manifest.json tiene un valor fuera de su forma",
        VerifyFindingCode.ManifestNotSorted => "manifest.json tiene una lista fuera de orden",
        VerifyFindingCode.ManifestInconsistent => "manifest.json tiene valores que no concuerdan entre sí",
        VerifyFindingCode.MissingFile => "el manifiesto lo lista y el paquete no lo tiene",
        VerifyFindingCode.ExtraFile => "el paquete lo tiene y el manifiesto no lo lista",
        VerifyFindingCode.SizeMismatch => "su tamaño no es el que dice el manifiesto",
        VerifyFindingCode.Sha256Mismatch => "su SHA-256 no es el que dice el manifiesto: se cambiaron sus bytes",
        VerifyFindingCode.MalformedLines => "sus líneas no se pueden contar",
        VerifyFindingCode.RowsMismatch => "su número de líneas no es el que dice el manifiesto",
        VerifyFindingCode.TemplateNotListed => "el manifiesto no lista el archivo de su plantilla",
        VerifyFindingCode.LedgerNotListed => "el manifiesto no lista el archivo de una de sus cadenas",
        VerifyFindingCode.BaseProofNotListed => "el manifiesto no lista la prueba del día base de un tramo",
        VerifyFindingCode.AnchorNotListed => "el manifiesto no lista el anclaje de un día de su rango",
        VerifyFindingCode.MissingSignature => "el paquete no tiene manifest.jws",
        VerifyFindingCode.MalformedJws => "manifest.jws no es un JWS compacto con la carga separada",
        VerifyFindingCode.NotCanonicalHeader => "el encabezado de manifest.jws no está en su forma canónica",
        VerifyFindingCode.UnsupportedHeader => "el encabezado de manifest.jws no es el del perfil (ES256 y su kid)",
        VerifyFindingCode.MalformedSignature => "la firma de manifest.jws no tiene la forma de ES256",
        VerifyFindingCode.UnknownKid => "las llaves no incluyen la llave (kid) con la que se firmó",
        VerifyFindingCode.MalformedKey => "la llave del kid no es una llave pública válida de P-256",
        VerifyFindingCode.BadSignature => "la firma no corresponde: se cambió el manifiesto, el encabezado o la firma, o firmó otra llave",
        VerifyFindingCode.UnexpectedFile => "el manifiesto lista un archivo que no es de ninguna cadena, prueba o día del rango",
        VerifyFindingCode.MissingEntries => "el archivo de la cadena termina antes de su último seq",
        VerifyFindingCode.ExtraEntries => "el archivo de la cadena tiene líneas después de su último seq",
        VerifyFindingCode.MalformedEntry => "la línea no es una entrada de jornada-ledger/v1",
        VerifyFindingCode.WrongChain => "la entrada es de otro tenant o de otro trabajador",
        VerifyFindingCode.SeqMismatch => "el seq de la entrada no es el de su lugar: se quitó, repitió o movió una línea",
        VerifyFindingCode.MissingBase => "la prueba del día base del tramo falta, se repite, no se puede leer o no es una prueba",
        VerifyFindingCode.BaseNotLeaf => "la hoja de la prueba del día base no es la entrada anterior al tramo",
        VerifyFindingCode.LeafMismatch => "el hash recalculado no es el de la hoja de un día probado: se cambió una entrada del tramo",
        VerifyFindingCode.CutoffMismatch => "el hash recalculado no es el del corte del manifiesto",
        VerifyFindingCode.ProofNotCanonical => "la prueba no está en su forma canónica",
        VerifyFindingCode.MalformedProof => "no es una prueba de jornada-proof/v1",
        VerifyFindingCode.WrongEmployee => "la hoja de la prueba es de otro trabajador que su ruta",
        VerifyFindingCode.MissingAnchor => "el paquete no tiene, en su rango, el anclaje del día de la prueba",
        VerifyFindingCode.AnchorSha256Mismatch => "el SHA-256 del anclaje no es el que dice la prueba",
        VerifyFindingCode.AnchorNotCanonical => "el anclaje no está en su forma canónica",
        VerifyFindingCode.MalformedAnchor => "no es un anclaje de jornada-anchor/v1",
        VerifyFindingCode.WrongTenant => "es de otro tenant que el manifiesto",
        VerifyFindingCode.WrongDate => "es de otro día que su ruta, o el anclaje es de otro día que la prueba",
        VerifyFindingCode.WrongEmployer => "la razón social de la prueba no está en el anclaje, o es otra",
        VerifyFindingCode.LeafCountMismatch => "el número de hojas de la prueba no es el de su razón social en el anclaje",
        VerifyFindingCode.TenantLeafCountMismatch => "el número de hojas del tenant en la prueba no es el del anclaje",
        VerifyFindingCode.LeafPathMismatch => "la hoja con su ruta de auditoría no da la raíz de su razón social: se alteró la hoja o su ruta",
        VerifyFindingCode.TenantPathMismatch => "la razón social con su ruta no da la raíz del tenant del anclaje",
        VerifyFindingCode.DayGap => "falta el anclaje de un día del rango, u otro día está en su lugar",
        VerifyFindingCode.PrevAnchorMismatch => "el anclaje no enlaza con el SHA-256 del anterior: se reescribió un anclaje",
        VerifyFindingCode.TenantRootMismatch => "la raíz del tenant no es la de las razones sociales y la bitácora que lista el anclaje",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "A code of the report."),
    };

    private static string Status(VerifyStepReportV1 step) => step.Status switch
    {
        VerifyStatus.Passed => "aprobado",
        VerifyStatus.Failed => $"NO COINCIDE ({Count(step.Findings.Count + step.Omitted)} {(step.Findings.Count + step.Omitted == 1 ? "hallazgo" : "hallazgos")})",
        _ => $"no evaluado: {ReasonText(step.Reason!.Value)}",
    };

    private static string Finding(VerifyFindingV1 finding)
    {
        var text = new StringBuilder();
        text.Append(finding.Path.Length > 0 ? Escape(finding.Path) : "(sin ruta)").Append(": ").Append(CodeText(finding.Code));
        if (finding.Code == VerifyFindingCode.RowsMismatch)
        {
            text.Append(CultureInfo.InvariantCulture, $" (dice {Count(finding.Expected!.Value)}, tiene {Count(finding.Actual!.Value)})");
        }

        if (finding.Employee is { } employee)
        {
            text.Append(CultureInfo.InvariantCulture, $"; trabajador {employee:D}, seq {finding.Seq}")
                .Append(finding.FromSeq == finding.Seq
                    ? string.Empty
                    : string.Create(CultureInfo.InvariantCulture, $" (el cambio está entre los seq {finding.FromSeq} y {finding.Seq})"));
        }

        return text.Append(CultureInfo.InvariantCulture, $" [{finding.Code}]").ToString();
    }

    private static string Count(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Line(StringBuilder text, string line) => text.Append(line).Append('\n');
}
