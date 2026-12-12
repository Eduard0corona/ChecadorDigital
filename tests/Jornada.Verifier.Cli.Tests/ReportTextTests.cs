using System.Text;
using Shouldly;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>
/// The text of the report (BLK-F1-031 part 31b-1): es-MX, a line per step, the findings, the start of the chain of anchors accepted without network
/// (SUPUESTO 6 and 39 of the plan), the first break with the worker and the <c>seq</c>, the result with its exit code; every code and reason has its
/// text; and a name in the package cannot write control characters to the terminal.
/// </summary>
public sealed class ReportTextTests
{
    [Fact]
    public void The_text_of_the_intact_package_has_a_line_per_step_the_start_of_the_anchors_and_the_result()
    {
        var text = TextOf(Vectors.Case("intact, with the published keys"), keys: "published");

        text.ShouldContain("Folio: 0193f300-0000-7000-8000-000000000045\n");
        text.ShouldContain("Código de verificación: K9M4-XP3D-V7Q2\n");
        text.ShouldContain("SHA-256 de manifest.json: 5c1502f498f80793de7c1758c249038002e8a6cae43ac42585b04907c7cdaf93\n");
        text.ShouldContain("Llave de la firma (kid): export-signing-v1\n");
        text.ShouldContain("llaves: las de --jwks");
        text.ShouldContain("Paso 1 · Archivos contra manifest.json: aprobado\n");
        text.ShouldContain("Paso 2 · Firma de manifest.jws: aprobado\n");
        text.ShouldContain("Paso 3 · Cadenas de registros (ledger/): aprobado\n");
        text.ShouldContain("Paso 4 · Pruebas de inclusión (pruebas/): aprobado\n");
        text.ShouldContain("Paso 5 · Cadena de anclajes (anclajes/): aprobado\n");
        text.ShouldContain("Paso 6 · Datos contra las entradas (datos/): no evaluado: esta versión de la herramienta aún no evalúa este paso\n");
        text.ShouldContain("el enlace del anclaje del 2027-01-14 con el del día");
        text.ShouldContain("(prevAnchorSha256 c327a0870848d2967926044586fbd13c455c8053e965afe01ca43d5d0d17b987)");
        text.ShouldContain("solo la verificación en línea (--online) lo compara con el testigo público.");
        text.ShouldNotContain("Primera ruptura");
        text.ShouldEndWith("\nResultado: INCOMPLETO (código 3): no hay rupturas, pero algo no se pudo evaluar.\n");
        text.ShouldNotContain("\r");
    }

    [Fact]
    public void Without_keys_the_text_says_where_the_keys_come_from()
    {
        var text = TextOf(Vectors.Case("intact, with the published keys"), keys: null);

        text.ShouldContain("llaves: las de la herramienta");
        text.ShouldContain("Paso 2 · Firma de manifest.jws: no evaluado: no hay llaves para verificar la firma");
        text.ShouldContain("use --jwks con el JWKS publicado");
    }

    [Fact]
    public void A_changed_byte_is_named_with_its_file_and_is_the_first_break()
    {
        var text = TextOf(Vectors.Case("one byte of marcajes.csv changed (TST-045)"), keys: "published");

        text.ShouldContain("Paso 1 · Archivos contra manifest.json: NO COINCIDE (1 hallazgo)\n");
        text.ShouldContain("    - datos/marcajes.csv: su SHA-256 no es el que dice el manifiesto: se cambiaron sus bytes [Sha256Mismatch]\n");
        text.ShouldContain("Primera ruptura: paso 1, datos/marcajes.csv: su SHA-256 no es el que dice el manifiesto");
        text.ShouldEndWith("Resultado: NO COINCIDE (código 1): el paquete tiene al menos una ruptura.\n");
    }

    [Fact]
    public void A_broken_chain_names_the_worker_and_the_seq_and_the_range_where_the_change_is()
    {
        var vector = Vectors.Case("an entry of A changed (seq 4), not signed again: step 1 sees the file and the chain names the worker (TST-041)");
        var report = Report(vector, "published");
        var chain = report.ChainBreak.ShouldNotBeNull();
        (chain.Finding.Seq, chain.Finding.FromSeq).ShouldBe((6, 3));

        var text = ReportText.Write(report, ownKeys: true);

        text.ShouldContain("Primera ruptura: paso 1, ");
        text.ShouldContain(
            $"Primera ruptura de una cadena: paso 3, {chain.Finding.Path}: el hash recalculado no es el de la hoja de un día probado: se cambió una entrada del tramo; "
            + $"trabajador {chain.Finding.Employee:D}, seq 6 (el cambio está entre los seq 3 y 6) [LeafMismatch]\n");
    }

    [Fact]
    public void A_break_found_at_its_own_seq_does_not_repeat_the_range()
    {
        var report = Report(Vectors.Case("a line of A removed (seq 8)"), "published");

        var text = ReportText.Write(report, ownKeys: true);

        text.ShouldContain(", seq 8 [SeqMismatch]");
        text.ShouldNotContain("el cambio está entre");
    }

    [Fact]
    public void A_step_with_many_findings_lists_the_first_twenty_and_counts_the_rest_with_the_omitted_ones()
    {
        var report = Report(Vectors.Case("the anchors 1003 days beyond the listed ones: 1000 listed, 3 omitted"), "published");
        var failed = report.Steps.First(static step => step.Omitted > 0);

        var text = ReportText.Write(report, ownKeys: true);

        text.ShouldContain($"NO COINCIDE ({failed.Findings.Count + failed.Omitted} hallazgos)");
        text.ShouldContain($"    … y {failed.Findings.Count - ReportText.ListedFindings + failed.Omitted} más (--json los lista).\n");
    }

    [Fact]
    public void Every_case_of_the_vectors_has_its_text_and_its_result_is_its_exit_code()
    {
        foreach (var vector in Vectors.Cases.Select(static item => item!.AsObject()))
        {
            var report = Report(vector, vector["jwks"]?.GetValue<string>());
            var text = ReportText.Write(report, ownKeys: true);
            var name = vector["name"]!.GetValue<string>();

            text.ShouldContain($"(código {vector["expected"]!["exitCode"]!.GetValue<int>()})", Case.Sensitive, name);
            for (var step = 1; step <= 6; step++)
            {
                text.ShouldContain($"\nPaso {step} · ", Case.Sensitive, name);
            }

            text.ShouldNotContain("\u001b", Case.Sensitive, name);
        }
    }

    [Fact]
    public void Every_code_reason_and_step_has_its_text_in_es_MX()
    {
        foreach (var code in Enum.GetValues<VerifyFindingCode>())
        {
            ReportText.CodeText(code).ShouldNotBeNullOrWhiteSpace(code.ToString());
        }

        foreach (var reason in Enum.GetValues<VerifyReason>())
        {
            ReportText.ReasonText(reason).ShouldNotBeNullOrWhiteSpace(reason.ToString());
        }

        foreach (var step in Enum.GetValues<VerifyStep>())
        {
            ReportText.StepName(step).ShouldNotBeNullOrWhiteSpace(step.ToString());
        }

        Enum.GetValues<VerifyFindingCode>().Select(ReportText.CodeText).Distinct(StringComparer.Ordinal).Count()
            .ShouldBe(Enum.GetValues<VerifyFindingCode>().Length, "two codes would read the same");
    }

    [Theory]
    [InlineData("datos/marcajes.csv", "datos/marcajes.csv")]
    [InlineData("datos/añadidos/ñandú ☃ 😀.csv", "datos/añadidos/ñandú ☃ 😀.csv")]
    [InlineData("a\\b", "a\\u{005C}b")]
    [InlineData("a\u001b[2Jb", "a\\u{001B}[2Jb")]
    [InlineData("a\nPaso 1 · falso", "a\\u{000A}Paso 1 · falso")]
    [InlineData("a\r\tb\0", "a\\u{000D}\\u{0009}b\\u{0000}")]
    [InlineData("\u202Etxt.exe", "\\u{202E}txt.exe")]
    [InlineData("a\u200Bb\u2028c\u2029d\u0085e\uFEFF", "a\\u{200B}b\\u{2028}c\\u{2029}d\\u{0085}e\\u{FEFF}")]
    [InlineData("a\uE000b\U000F0000", "a\\u{E000}b\\u{F0000}")]
    [InlineData("\uFFFD", "\uFFFD")]
    public void A_name_from_the_package_cannot_write_control_characters_to_the_terminal(string name, string shown)
    {
        ReportText.Escape(name).ShouldBe(shown);
    }

    [Fact]
    public void The_paths_of_the_findings_are_escaped_in_the_text_and_kept_in_the_JSON()
    {
        using var folder = new TempFolder();
        var entries = Vectors.Entries(Vectors.Case("intact, with the published keys"));
        var package = folder.Write("paquete.zip", Vectors.Zip([.. entries, ("datos/\u001b[31mrojo\u202E.csv", "x"u8.ToArray())]));

        var text = Cli.Text(Cli.Run(package).Output);
        var json = Cli.Text(Cli.Run(package, "--json").Output);

        text.ShouldContain("    - datos/\\u{001B}[31mrojo\\u{202E}.csv: el paquete lo tiene y el manifiesto no lo lista [ExtraFile]\n");
        text.ShouldNotContain("\u001b");
        json.ShouldContain("{\"code\":\"ExtraFile\",\"path\":\"datos/\\u001b[31mrojo\u202E.csv\"}");
    }

    private static VerifyReportV1 Report(System.Text.Json.Nodes.JsonObject vector, string? keys)
    {
        var entries = Vectors.Entries(vector);
        var unreadable = vector["unreadable"]!.AsArray().Select(static item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var source = new PackageSource([.. entries.Select(static entry => entry.Path)], index => unreadable.Contains(entries[index].Path)
            ? throw new IOException("The entry cannot be read.")
            : new MemoryStream(entries[index].Content, writable: false));
        var jwks = keys is null ? null : JwksV1.Parse(Encoding.UTF8.GetBytes(Vectors.Jwks(keys)));
        return PackageVerifierV1.Verify(source, jwks, new PackageVerifierOptions
        {
            Tool = VerifyCommand.Tool,
            MaxEntryBytes = vector["maxEntryBytes"]?.GetValue<long>() ?? PackageVerifierV1.DefaultMaxEntryBytes,
        });
    }

    private static string TextOf(System.Text.Json.Nodes.JsonObject vector, string? keys) => ReportText.Write(Report(vector, keys), ownKeys: keys is not null);
}
