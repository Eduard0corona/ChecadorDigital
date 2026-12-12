using System.Text;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The file <c>datos/correcciones.csv</c> of the package for the authority (<see cref="CorrectionsExportFile"/>, 04 REP-028, RN-164, RF-COR-005 CA2;
/// BLK-F1-030 part 30e): its columns, its sections, one row per event of the bitácora, the punch as recorded, proposed and in force, the reference zone,
/// the texts of the reason and the justification (and only those), what is guarded against formulas (the texts and the values in base64url, not the
/// hashes in hex), which entries of the chain its rows reference, with their hash, and whose an <c>AddPunch</c> not applied is.
/// </summary>
public sealed class CorrectionsExportFileTests
{
    private const string Mty = "America/Monterrey";

    private const string ReasonText = "Olvidé registrar mi entrada";

    private static readonly Guid Employer = Guid.Parse("0199f000-0000-7000-8000-0000000000e1");

    private static readonly Guid OtherEmployer = Guid.Parse("0199f000-0000-7000-8000-0000000000e2");

    private static readonly Guid Monterrey = Guid.Parse("0199f000-0000-7000-8000-0000000005a1");

    private static readonly Guid Tijuana = Guid.Parse("0199f000-0000-7000-8000-0000000005a2");

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199f000-0000-7000-8000-00000000a001"));

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199f000-0000-7000-8000-00000000b001"));

    private static readonly UserId AnaUser = UserId.From(Guid.Parse("0199f000-0000-7000-8000-00000000b002"));

    private static readonly DateInterval Period = new(new LocalDate(2027, 3, 2), new LocalDate(2027, 3, 4));

    private static readonly AuthorityExportPlan Plan = new(
        Employer, new HashSet<Guid> { Monterrey }, new HashSet<EmployeeId>(), Period, false, new ExportTemplateDefinition([ExportSources.File("trabajadores", ExportVocabulary.Employees)]));

    private static readonly AuthorityExportGenerator.ExportWorker Worker = new(
        Ana, [new EmployerEmployment(Ana, Guid.CreateVersion7(), "001", new LocalDate(2020, 1, 1), null, [new AdscriptionPeriod(Monterrey, Mty, new LocalDate(2020, 1, 1), null)])]);

    private static readonly DateTimeZone MtyZone = DateTimeZoneProviders.Tzdb[Mty];

    private static readonly DateTimeZone TijuanaZone = DateTimeZoneProviders.Tzdb["America/Tijuana"];

    [Fact]
    [Trait("TST", "TST-026")]
    public void The_header_has_the_columns_of_REP_028_in_spanish_once_each_and_the_texts_and_the_values_in_base64url_are_guarded_against_formulas()
    {
        CorrectionsExportFile.Headers.Count.ShouldBe(48);
        CorrectionsExportFile.Headers.Distinct(StringComparer.Ordinal).Count().ShouldBe(CorrectionsExportFile.Headers.Count);
        CorrectionsExportFile.Headers.ShouldAllBe(header => header.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '_'));
        CorrectionsExportFile.Headers.Take(14).ShouldBe(
        [
            "seccion", "correccion_id", "correccion_padre_id", "trabajador_id", "numero_trabajador", "fecha_jornada", "zona_referencia", "tipo", "origen",
            "estado", "motivo", "motivo_texto", "motivo_suprimido", "motivo_compromiso",
        ]);
        CorrectionsExportFile.Headers.ShouldContain("original_hora");
        CorrectionsExportFile.Headers.ShouldContain("propuesto_hora");
        CorrectionsExportFile.Headers.ShouldContain("vigente_hora");
        CorrectionsExportFile.Headers.TakeLast(7).ShouldBe(
            ["evento_seq", "evento_entry_hash", "evento_contenido_sha256", "nota_compromiso", "justificacion_texto", "justificacion_suprimida", "evidencia_compromiso"]);

        // Each seq with its hash beside it; no column for the text of the answer of the worker nor of the evidence (REP-028: only their commitment).
        foreach (var seq in new[] { "original", "aplicacion", "evento" })
        {
            var headers = CorrectionsExportFile.Headers.ToList();
            headers.IndexOf($"{seq}_entry_hash").ShouldBe(headers.IndexOf($"{seq}_seq") + 1);
        }

        CorrectionsExportFile.Headers.Where(static header => header.EndsWith("_texto", StringComparison.Ordinal)).ShouldBe(["motivo_texto", "justificacion_texto"]);
        // The texts a person typed and the values in base64url, whose alphabet has "-"; never a hash in hex, whose alphabet cannot start a formula.
        CorrectionsExportFile.Guarded.Count.ShouldBe(CorrectionsExportFile.Headers.Count);
        CorrectionsExportFile.Headers.Where((_, index) => CorrectionsExportFile.Guarded[index]).ShouldBe(
        [
            "numero_trabajador", "motivo_texto", "motivo_compromiso", "evento_contenido_sha256", "nota_compromiso", "justificacion_texto", "evidencia_compromiso",
        ]);
        (CorrectionsExportFile.FileName, CorrectionsExportFile.ReservedTemplateName, CorrectionsExportFile.Separator).ShouldBe(("correcciones.csv", "correcciones", ','));
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public void The_sections_go_in_the_order_of_REP_028_and_each_status_of_RN_187_is_in_exactly_one_of_them()
    {
        CorrectionsExportFile.Sections.Select(static section => section.Code)
            .ShouldBe(["aceptada", "no_aceptada_resuelta_por_empleador", "rechazada", "sin_respuesta", "pendiente", "retirada"]);
        CorrectionsExportFile.Sections.SelectMany(static section => section.Statuses).ShouldBe(Enum.GetValues<CorrectionStatusCode>(), ignoreOrder: true);
        CorrectionsExportFile.Sections.Single(static section => section.Code == "pendiente").Statuses
            .ShouldBe([CorrectionStatusCode.PendingEmployee, CorrectionStatusCode.PendingApproval]);
    }

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("RF", "RF-COR-005")]
    public void RF_COR_005_CA2_a_correction_resolved_by_the_employer_is_in_the_section_of_those_not_accepted_with_its_rejection_among_its_events()
    {
        var target = Punch(seq: 5, recorded: At(3, 14), recordedType: PunchTypeCode.ClockIn, at: At(3, 13), status: PunchStatusCode.Valid);
        var correction = Correction(CorrectionStatusCode.EmployerResolved, target: target, applied: At(10, 17)) with
        {
            ResponseDueAt = At(13, 17),
            Events =
            [
                Event(11, "Proposed", null, "PendingEmployee", "Proposer", Hr, At(8, 17)),
                Event(14, "Rejected", "PendingEmployee", "Rejected", "AffectedEmployee", AnaUser, At(9, 15), note: "bm90YQ"),
                Event(15, "EmployerResolved", "Rejected", "EmployerResolved", "Hr", Hr, At(10, 17), note: "anVzdGlmaWNh", evidence: "-ZXZpZGVuY2lh_") with
                {
                    Justification = new NoteTextForExport("La persona trabajadora registró su salida en el kiosco de la planta."),
                },
            ],
        };

        var section = CorrectionsExportFile.Sections.Single(section => section.Statuses.Contains(correction.Status)).Code;
        var rows = Rows(section, correction);

        section.ShouldBe("no_aceptada_resuelta_por_empleador");
        rows.Count.ShouldBe(3, "one row per event of its bitácora");
        rows.ShouldAllBe(row => row["seccion"] == "no_aceptada_resuelta_por_empleador" && row["estado"] == "EmployerResolved");
        rows.Select(static row => (row["evento"], row["evento_estado_anterior"], row["evento_estado"], row["evento_rol"], row["evento_seq"])).ShouldBe(
        [
            ("Proposed", "", "PendingEmployee", "Proposer", "11"),
            ("Rejected", "PendingEmployee", "Rejected", "AffectedEmployee", "14"),
            ("EmployerResolved", "Rejected", "EmployerResolved", "Hr", "15"),
        ]);

        // The punch as it was recorded, what the correction proposed and what is in force; the times in the zone of the punch, with its offset.
        var row = rows[2];
        (row["correccion_id"], row["trabajador_id"], row["numero_trabajador"], row["fecha_jornada"], row["zona_referencia"])
            .ShouldBe((correction.CorrectionId.ToString("D"), Ana.Value.ToString("D"), "001", "2027-03-03", Mty));
        (row["tipo"], row["origen"], row["motivo"], row["motivo_compromiso"], row["propuesta_por"])
            .ShouldBe(("ChangeTime", "Hr", "ForgotToPunch", "cmVhc29u", Hr.Value.ToString("D")));
        (row["motivo_texto"], row["motivo_suprimido"]).ShouldBe((ReasonText, "false"));
        (row["propuesta_en"], row["plazo_respuesta"], row["aplicada_en"])
            .ShouldBe(("2027-03-08T11:00:00-06:00", "2027-03-13T11:00:00-06:00", "2027-03-10T11:00:00-06:00"));
        (row["marcaje_id"], row["marcaje_folio"], row["original_tipo"], row["original_hora"], row["original_seq"])
            .ShouldBe((target.PunchId.ToString("D"), "F-0005", "ClockIn", "2027-03-03T08:00:00-06:00", "5"));
        (row["propuesto_tipo"], row["propuesto_hora"], row["propuesto_fecha_jornada"]).ShouldBe(("", "2027-03-03T07:00:00-06:00", ""));
        (row["vigente_tipo"], row["vigente_hora"], row["vigente_estado"], row["vigente_fecha_jornada"], row["aplicacion_seq"])
            .ShouldBe(("ClockIn", "2027-03-03T07:00:00-06:00", "Valid", "2027-03-03", ""));
        (row["evento_autor"], row["evento_en_nombre_de"], row["evento_en"], row["evento_contenido_sha256"], row["nota_compromiso"], row["evidencia_compromiso"])
            .ShouldBe((Hr.Value.ToString("D"), "", "2027-03-10T11:00:00-06:00", Sha(15), "anVzdGlmaWNh", "-ZXZpZGVuY2lh_"));

        // The justification of the resolution goes as text on the row of its event (RN-164); the comment of the rejection and the evidence only as their
        // commitment (REP-028, PRV-035).
        (row["justificacion_texto"], row["justificacion_suprimida"]).ShouldBe(("La persona trabajadora registró su salida en el kiosco de la planta.", "false"));
        rows.Take(2).ShouldAllBe(static other => other["justificacion_texto"] == "" && other["justificacion_suprimida"] == "");
        rows[1]["nota_compromiso"].ShouldBe("bm90YQ", "the comment of the rejection is its commitment, never its text (PRV-035)");
    }

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("PRV", "PRV-035")]
    public void A_text_the_retention_suppressed_is_empty_and_says_so_and_its_commitment_stays()
    {
        var correction = Correction(CorrectionStatusCode.EmployerResolved, target: null, applied: At(10, 17)) with
        {
            Kind = "AddPunch",
            Reason = new NoteTextForExport(null),
            Events =
            [
                Event(11, "Proposed", null, "PendingEmployee", "Proposer", Hr, At(8, 17)),
                Event(15, "EmployerResolved", "Rejected", "EmployerResolved", "Hr", Hr, At(10, 17), note: "anVzdGlmaWNh") with
                {
                    Justification = new NoteTextForExport(null),
                },
            ],
        };

        var rows = Rows("no_aceptada_resuelta_por_empleador", correction);

        rows.ShouldAllBe(static row => row["motivo_texto"] == "" && row["motivo_suprimido"] == "true" && row["motivo_compromiso"] == "cmVhc29u");
        (rows[1]["justificacion_texto"], rows[1]["justificacion_suprimida"], rows[1]["nota_compromiso"]).ShouldBe(("", "true", "anVzdGlmaWNh"));
        (rows[0]["justificacion_texto"], rows[0]["justificacion_suprimida"]).ShouldBe(("", ""), "an event that has no justification says nothing of it");
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public void Each_entry_a_row_references_has_its_entry_hash_beside_its_seq_in_lowercase_hex_and_only_those_are_asked()
    {
        var created = Punch(seq: 12, recorded: At(3, 23), recordedType: PunchTypeCode.ClockOut, at: At(3, 23), status: PunchStatusCode.Valid);
        var target = Punch(seq: 5, recorded: At(3, 14), recordedType: PunchTypeCode.ClockIn, at: At(3, 14), status: PunchStatusCode.Valid);
        var correction = Correction(CorrectionStatusCode.Accepted, target: target, applied: At(9, 15)) with
        {
            Created = created,
            ApplicationSeq = 12,
            Events =
            [
                Event(11, "Proposed", null, "PendingEmployee", "Proposer", Hr, At(8, 17)),
                Event(13, "Accepted", "PendingEmployee", "Accepted", "AffectedEmployee", AnaUser, At(9, 15)),
            ],
        };
        List<long> asked = [];

        var rows = Rows("aceptada", correction, seq =>
        {
            asked.Add(seq);
            return Hash(seq);
        });

        (rows[0]["original_seq"], rows[0]["original_entry_hash"]).ShouldBe(("5", string.Concat(Enumerable.Repeat("a5", 32))));
        (rows[0]["aplicacion_seq"], rows[0]["aplicacion_entry_hash"]).ShouldBe(("12", string.Concat(Enumerable.Repeat("ac", 32))));
        rows.Select(static row => (row["evento_seq"], row["evento_entry_hash"]))
            .ShouldBe([("11", string.Concat(Enumerable.Repeat("ab", 32))), ("13", string.Concat(Enumerable.Repeat("ad", 32)))]);
        asked.Distinct().ShouldBe(CorrectionsExportFile.ReferencedSeqs(correction), ignoreOrder: true);

        // A correction without an original nor an application leaves their hash empty, as their seq.
        var pending = Rows("pendiente", Correction(CorrectionStatusCode.PendingEmployee, target: null, applied: null) with { Kind = "AddPunch" }).ShouldHaveSingleItem();
        (pending["original_seq"], pending["original_entry_hash"], pending["aplicacion_seq"], pending["aplicacion_entry_hash"]).ShouldBe(("", "", "", ""));

        // An entry whose hash the ledger did not give stops the file: the writer refuses it.
        Should.Throw<InvalidOperationException>(() => CorrectionsExportFile.Rows("aceptada", Worker, correction, MtyZone, static _ => throw new InvalidOperationException()).ToList());
    }

    [Theory]
    [Trait("TST", "TST-026")]
    [InlineData(CorrectionStatusCode.Rejected, "rechazada")]
    [InlineData(CorrectionStatusCode.NoResponse, "sin_respuesta")]
    [InlineData(CorrectionStatusCode.PendingEmployee, "pendiente")]
    [InlineData(CorrectionStatusCode.PendingApproval, "pendiente")]
    [InlineData(CorrectionStatusCode.Withdrawn, "retirada")]
    public void A_correction_not_applied_is_in_its_section_with_the_punch_in_force_as_it_was_recorded_and_no_application(CorrectionStatusCode status, string code)
    {
        var target = Punch(seq: 5, recorded: At(3, 14), recordedType: PunchTypeCode.ClockIn, at: At(3, 14), status: PunchStatusCode.Valid);
        var correction = Correction(status, target: target, applied: null);

        var section = CorrectionsExportFile.Sections.Single(section => section.Statuses.Contains(status)).Code;
        var row = Rows(section, correction).ShouldHaveSingleItem();

        section.ShouldBe(code);
        (row["seccion"], row["estado"], row["aplicada_en"], row["aplicacion_seq"]).ShouldBe((code, status.ToString(), "", ""));
        (row["original_hora"], row["propuesto_hora"], row["vigente_hora"]).ShouldBe(("2027-03-03T08:00:00-06:00", "2027-03-03T07:00:00-06:00", "2027-03-03T08:00:00-06:00"));
        CorrectionsExportFile.ReferencedSeqs(correction).ShouldBe([11L, 5L]);
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public void A_punch_added_by_a_correction_is_in_force_without_an_original_and_its_entry_is_the_application()
    {
        var created = Punch(seq: 12, recorded: At(3, 23), recordedType: PunchTypeCode.ClockOut, at: At(3, 23), status: PunchStatusCode.Valid);
        var correction = Correction(CorrectionStatusCode.Accepted, target: null, applied: At(9, 15)) with
        {
            Kind = "AddPunch",
            ProposedType = PunchTypeCode.ClockOut,
            ProposedOccurredAt = At(3, 23),
            Created = created,
            ApplicationSeq = 12,
            Events =
            [
                Event(11, "Proposed", null, "PendingEmployee", "Proposer", Hr, At(8, 17)),
                Event(13, "Accepted", "PendingEmployee", "Accepted", "AffectedEmployee", AnaUser, At(9, 15)),
            ],
        };

        var rows = Rows("aceptada", correction);

        rows.Count.ShouldBe(2);
        (rows[1]["marcaje_id"], rows[1]["original_tipo"], rows[1]["original_hora"], rows[1]["original_seq"]).ShouldBe((created.PunchId.ToString("D"), "", "", ""));
        (rows[1]["vigente_tipo"], rows[1]["vigente_hora"], rows[1]["aplicacion_seq"]).ShouldBe(("ClockOut", "2027-03-03T17:00:00-06:00", "12"));
        CorrectionsExportFile.ReferencedSeqs(correction).ShouldBe([11L, 13L, 12L]);
    }

    [Fact]
    public void A_correction_without_events_has_one_row_with_the_cells_of_the_event_empty()
    {
        var correction = Correction(CorrectionStatusCode.PendingEmployee, target: null, applied: null) with { Kind = "AddPunch", Events = [] };

        var cells = CorrectionsExportFile.Rows("pendiente", Worker, correction, MtyZone, Hash).ShouldHaveSingleItem();

        cells.Count.ShouldBe(CorrectionsExportFile.Headers.Count);
        cells.Skip(CorrectionsExportFile.Headers.ToList().IndexOf("evento_id")).ShouldAllBe(static cell => cell.Length == 0);
        CorrectionsExportFile.ReferencedSeqs(correction).ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public async Task The_file_is_the_csv_of_an_export_with_its_header_even_without_rows_and_the_number_of_the_worker_and_a_commitment_are_guarded()
    {
        var (empty, none) = await WriteAsync([]);
        none.ShouldBe(0);
        empty.ShouldBe([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(string.Join(',', CorrectionsExportFile.Headers) + "\r\n")]);

        // A number of worker that a spreadsheet would run, another with the separator; a commitment in base64url that starts with "-", which a
        // spreadsheet would run too: the apostrophe goes before it, and the reader drops it to compare it with the chain (LEEME.txt).
        var worker = new AuthorityExportGenerator.ExportWorker(Ana, [Worker.Employments[0] with { EmployeeNumber = "=1+1" }]);
        var other = new AuthorityExportGenerator.ExportWorker(Ana, [Worker.Employments[0] with { EmployeeNumber = "7,8" }]);
        var correction = Correction(CorrectionStatusCode.Rejected, target: null, applied: null) with { Kind = "AddPunch", ReasonCommitment = "-cmVhc29u" };
        var (bytes, count) = await WriteAsync(
        [
            .. CorrectionsExportFile.Rows("rechazada", worker, correction, MtyZone, Hash),
            .. CorrectionsExportFile.Rows("rechazada", other, correction, MtyZone, Hash),
        ]);

        count.ShouldBe(2);
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n");
        lines.Length.ShouldBe(4, "the header, two rows and the end of the last line");
        lines[1].ShouldContain($",{Ana.Value:D},'=1+1,2027-03-03,{Mty},AddPunch,Hr,Rejected,ForgotToPunch,{ReasonText},false,'-cmVhc29u,");
        lines[2].ShouldContain($",{Ana.Value:D},\"7,8\",2027-03-03,");
        var rows = Csv.Read(bytes);
        (rows[0]["numero_trabajador"], rows[1]["numero_trabajador"], rows[0]["motivo_compromiso"]).ShouldBe(("'=1+1", "7,8", "'-cmVhc29u"));
    }

    [Theory]
    [Trait("TST", "TST-026")]
    [InlineData("=1+1", "'=1+1", "'=1+1")]
    [InlineData("+52 55 1234 5678", "'+52 55 1234 5678", "'+52 55 1234 5678")]
    [InlineData("-HYPERLINK(\"x\")", "\"'-HYPERLINK(\"\"x\"\")\"", "'-HYPERLINK(\"x\")")]
    [InlineData("@SUMA(A1)", "'@SUMA(A1)", "'@SUMA(A1)")]
    [InlineData("Llegué tarde, sin batería", "\"Llegué tarde, sin batería\"", "Llegué tarde, sin batería")]
    [InlineData("Dijo \"ya marqué\"", "\"Dijo \"\"ya marqué\"\"\"", "Dijo \"ya marqué\"")]
    [InlineData("Primera línea\nsegunda línea", "\"Primera línea\nsegunda línea\"", "Primera línea\nsegunda línea")]
    [InlineData("Primera línea\r\nsegunda línea", "\"Primera línea\r\nsegunda línea\"", "Primera línea\r\nsegunda línea")]
    public async Task A_reason_or_a_justification_is_guarded_against_formulas_and_quoted_as_RFC_4180_asks(string text, string written, string read)
    {
        var correction = Correction(CorrectionStatusCode.EmployerResolved, target: null, applied: At(10, 17)) with
        {
            Kind = "AddPunch",
            Reason = new NoteTextForExport(text),
            Events =
            [
                Event(15, "EmployerResolved", "Rejected", "EmployerResolved", "Hr", Hr, At(10, 17), note: "anVzdGlmaWNh") with
                {
                    Justification = new NoteTextForExport(text),
                },
            ],
        };

        var (bytes, count) = await WriteAsync([.. CorrectionsExportFile.Rows("no_aceptada_resuelta_por_empleador", Worker, correction, MtyZone, Hash)]);

        count.ShouldBe(1);
        var file = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        file.ShouldContain($",ForgotToPunch,{written},false,cmVhc29u,", Case.Sensitive);
        file.ShouldContain($",anVzdGlmaWNh,{written},false,\r\n", Case.Sensitive);
        var row = Csv.Read(bytes).ShouldHaveSingleItem();
        (row["motivo_texto"], row["justificacion_texto"], row["motivo_compromiso"], row["evidencia_compromiso"]).ShouldBe((read, read, "cmVhc29u", ""));
        row.Count.ShouldBe(CorrectionsExportFile.Headers.Count, "a separator, a quote or a line end inside a text does not move a column");
    }

    [Theory]
    [Trait("TST", "TST-026")]
    [InlineData("-ZXZpZGVuY2lh_", "'-ZXZpZGVuY2lh_")]
    [InlineData("ZXZpZGVuY2lh-_", "ZXZpZGVuY2lh-_")]
    [InlineData("_ZXZpZGVuY2lh-", "_ZXZpZGVuY2lh-")]
    public async Task A_value_in_base64url_that_starts_with_a_dash_is_guarded_against_formulas_and_one_that_starts_otherwise_goes_as_it_is(
        string value, string written)
    {
        // The alphabet of base64url has "-", which starts a formula in a spreadsheet: about one commitment or SHA-256 in 64 starts with it.
        var correction = Correction(CorrectionStatusCode.EmployerResolved, target: null, applied: At(10, 17)) with
        {
            Kind = "AddPunch",
            ReasonCommitment = value,
            Events =
            [
                Event(15, "EmployerResolved", "Rejected", "EmployerResolved", "Hr", Hr, At(10, 17), note: value, evidence: value) with
                {
                    ContentSha256 = value,
                    Justification = new NoteTextForExport("Registró su salida en el kiosco de la planta."),
                },
            ],
        };

        var (bytes, count) = await WriteAsync([.. CorrectionsExportFile.Rows("no_aceptada_resuelta_por_empleador", Worker, correction, MtyZone, Hash)]);

        count.ShouldBe(1);
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).ShouldContain($",false,{written},{Hr.Value:D},", Case.Sensitive, "the commitment of the reason");
        var row = Csv.Read(bytes).ShouldHaveSingleItem();
        (row["motivo_compromiso"], row["evento_contenido_sha256"], row["nota_compromiso"], row["evidencia_compromiso"]).ShouldBe((written, written, written, written));

        // The hash in hex of the same row goes as it is: its alphabet cannot start a formula.
        row["evento_entry_hash"].ShouldBe(string.Concat(Enumerable.Repeat("af", 32)));
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public void The_export_holds_a_correction_of_its_employer_at_a_work_site_it_reaches_with_its_workday_or_the_one_it_proposes_in_the_period()
    {
        var mine = Punch(seq: 5, recorded: At(3, 14), recordedType: PunchTypeCode.ClockIn, at: At(3, 14), status: PunchStatusCode.Valid);
        ZoneOf(Correction(CorrectionStatusCode.Accepted, mine, At(9, 15))).ShouldBe(MtyZone);
        ZoneOf(Correction(CorrectionStatusCode.Accepted, mine with { EmployerId = OtherEmployer }, At(9, 15))).ShouldBeNull("another employer");
        ZoneOf(Correction(CorrectionStatusCode.Accepted, mine with { WorkSiteId = Tijuana }, At(9, 15))).ShouldBeNull("a work site the export does not reach");

        // A reassignment from a day outside the period to one inside it, and the other way round, both touch the period; a day outside it does not.
        var outside = Correction(CorrectionStatusCode.Rejected, mine, null) with { WorkdayDate = new LocalDate(2027, 3, 1) };
        ZoneOf(outside).ShouldBeNull("its workday is outside the period");
        ZoneOf(outside with { Kind = "ReassignWorkdayDate", ProposedWorkdayDate = new LocalDate(2027, 3, 2) }).ShouldBe(MtyZone);
        ZoneOf(Correction(CorrectionStatusCode.Rejected, mine, null) with { Kind = "ReassignWorkdayDate", ProposedWorkdayDate = new LocalDate(2027, 3, 5) })
            .ShouldBe(MtyZone);

        // A punch it proposes to add and that does not exist yet: of the employer its proposal was chained with, and the adscription of the worker at the
        // proposed time (07:00 of Monterrey of 3 March) says where.
        var added = Correction(CorrectionStatusCode.Rejected, null, null) with { Kind = "AddPunch" };
        CorrectionsExportFile.PlacedByProposal(added).ShouldBeTrue();
        ZoneOf(added).ShouldBe(MtyZone);
        CorrectionsExportFile.Zone(Plan, Worker, added, OtherEmployer).ShouldBeNull("proposed under another employer");
        CorrectionsExportFile.Zone(Plan, Tij(), added, Employer).ShouldBeNull("adscribed to a work site the export does not reach");
        ZoneOf(added with { WorkdayDate = new LocalDate(2027, 3, 5) }).ShouldBeNull("its workday is outside the period");

        // An end of the relation and of the adscription before the proposed time, recorded after the proposal: the chain still says whose it is, and the
        // adscription it started under says where.
        CorrectionsExportFile.Zone(Plan, Ended(), added, Employer).ShouldBe(MtyZone);

        // Without the employer of its proposal or its proposed time it has no place; a correction with a punch, applied or not, does not need them.
        Should.Throw<ArgumentException>(() => CorrectionsExportFile.Zone(Plan, Worker, added, null));
        Should.Throw<ArgumentException>(() => CorrectionsExportFile.Zone(Plan, Worker, added with { ProposedOccurredAt = null }, Employer));
        CorrectionsExportFile.PlacedByProposal(Correction(CorrectionStatusCode.Rejected, mine, null)).ShouldBeFalse();
        CorrectionsExportFile.PlacedByProposal(added with { Status = CorrectionStatusCode.Accepted, Created = mine }).ShouldBeFalse();
        CorrectionsExportFile.Zone(Plan, Worker, added with { Status = CorrectionStatusCode.Accepted, Created = mine }, null).ShouldBe(MtyZone);

        static AuthorityExportGenerator.ExportWorker Tij() =>
            new(Ana, [Worker.Employments[0] with { Adscriptions = [new AdscriptionPeriod(Tijuana, "America/Tijuana", new LocalDate(2020, 1, 1), null)] }]);

        static AuthorityExportGenerator.ExportWorker Ended() => new(
            Ana,
            [
                Worker.Employments[0] with
                {
                    TerminationDate = new LocalDate(2027, 3, 2),
                    Adscriptions = [new AdscriptionPeriod(Monterrey, Mty, new LocalDate(2020, 1, 1), new LocalDate(2027, 3, 3))],
                },
            ]);
    }

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("RF", "RF-COR-005")]
    public void An_AddPunch_not_applied_is_of_the_employer_it_was_proposed_under_at_the_proposed_time_and_not_of_the_one_of_its_workday()
    {
        // Ana works for the employer until 3 March and for another one from 4 March, at Tijuana. Her shift of 3 March ends at 06:00 of 4 March and she
        // forgot that exit: the correction is of the workday of 3 March, but CorrectionWindow placed it at the proposed time, under the new employer, and
        // chained its proposal with it. Pending, so it has no punch yet.
        var change = new LocalDate(2027, 3, 4);
        var hired = new LocalDate(2020, 1, 1);
        var first = new AuthorityExportGenerator.ExportWorker(
            Ana, [new EmployerEmployment(Ana, Guid.CreateVersion7(), "001", hired, change.PlusDays(-1), [new AdscriptionPeriod(Monterrey, Mty, hired, change)])]);
        var second = new AuthorityExportGenerator.ExportWorker(
            Ana, [new EmployerEmployment(Ana, Guid.CreateVersion7(), "B-77", change, null, [new AdscriptionPeriod(Tijuana, TijuanaZone.Id, change, null)])]);
        var other = Plan with { EmployerId = OtherEmployer, WorkSites = new HashSet<Guid> { Tijuana } };
        var night = Correction(CorrectionStatusCode.PendingEmployee, null, null) with
        {
            Kind = "AddPunch",
            WorkdayDate = change.PlusDays(-1),
            ProposedType = PunchTypeCode.ClockOut,
            ProposedOccurredAt = (change + new LocalTime(6, 0)).InZoneStrictly(TijuanaZone).ToInstant(),
        };

        // In the package of the employer it was proposed under, in the zone of the adscription at the proposed time; not in the package of the employer
        // of its workday, although its relation and its adscription cover that day (they said where before this fix).
        CorrectionsExportFile.Zone(other, second, night, OtherEmployer).ShouldBe(TijuanaZone);
        CorrectionsExportFile.Zone(Plan, first, night, OtherEmployer).ShouldBeNull("the employer of its workday did not register it");

        var row = CorrectionsExportFile.Rows("pendiente", second, night, TijuanaZone, Hash).ShouldHaveSingleItem();
        var cells = CorrectionsExportFile.Headers.Zip(row).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal);
        (cells["numero_trabajador"], cells["fecha_jornada"], cells["zona_referencia"], cells["propuesto_tipo"], cells["propuesto_hora"])
            .ShouldBe(("B-77", "2027-03-03", "America/Tijuana", "ClockOut", "2027-03-04T06:00:00-08:00"));

        // Its day is its workday, as for a punch: a period of the new employer that starts on 4 March does not hold it.
        CorrectionsExportFile.Zone(other with { Dates = new DateInterval(change, change.PlusDays(27)) }, second, night, OtherEmployer)
            .ShouldBeNull("its workday, 3 March, is before the period");
    }

    // The employer of the proposal of an AddPunch not applied is the one of the export, as the writer reads it from the chain.
    private static DateTimeZone? ZoneOf(CorrectionForExport correction) =>
        CorrectionsExportFile.Zone(Plan, Worker, correction, CorrectionsExportFile.PlacedByProposal(correction) ? Employer : null);

    private static List<Dictionary<string, string>> Rows(string section, CorrectionForExport correction, Func<long, byte[]>? entryHash = null) =>
    [
        .. CorrectionsExportFile.Rows(section, Worker, correction, MtyZone, entryHash ?? Hash).Select(static cells =>
        {
            cells.Count.ShouldBe(CorrectionsExportFile.Headers.Count);
            return CorrectionsExportFile.Headers.Zip(cells).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal);
        }),
    ];

    private static async Task<(byte[] Bytes, long Count)> WriteAsync(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        using var output = new MemoryStream();
        var count = await CsvExportWriter.WriteAsync(
            output, CorrectionsExportFile.Separator, CorrectionsExportFile.Headers, CorrectionsExportFile.Guarded, rows.ToAsyncEnumerable(),
            TestContext.Current.CancellationToken);
        return (output.ToArray(), count);
    }

    // A ChangeTime of HR of the workday of 3 March that proposes 07:00 of Monterrey, proposed on 8 March (seq 11).
    private static CorrectionForExport Correction(CorrectionStatusCode status, CorrectionPunchForExport? target, Instant? applied) => new(
        Guid.Parse("0199f000-0000-7000-8000-0000000c0001"),
        Ana,
        new LocalDate(2027, 3, 3),
        "ChangeTime",
        "Hr",
        status,
        null,
        "ForgotToPunch",
        "cmVhc29u",
        new NoteTextForExport(ReasonText),
        Hr,
        At(8, 17),
        null,
        applied,
        null,
        At(3, 13),
        null,
        target,
        null,
        null,
        [Event(11, "Proposed", null, "PendingEmployee", "Proposer", Hr, At(8, 17))]);

    private static CorrectionPunchForExport Punch(long seq, Instant recorded, PunchTypeCode recordedType, Instant at, PunchStatusCode status) => new(
        Guid.Parse($"0199f000-0000-7000-8000-0000000d{seq:0000}"),
        $"F-{seq:0000}",
        Employer,
        Monterrey,
        Mty,
        seq,
        recordedType,
        recorded,
        recordedType,
        at,
        status,
        new LocalDate(2027, 3, 3));

    private static CorrectionEventForExport Event(
        long seq, string type, string? from, string to, string role, UserId actor, Instant at, string? note = null, string? evidence = null) => new(
        Guid.Parse($"0199f000-0000-7000-8000-0000000ee{seq:000}"), type, from, to, role, actor, null, at, seq, Sha(seq), note, null, evidence);

    private static string Sha(long seq) => $"c2hhLXtzZXF9-{seq}";

    // An entryHash for the tests: 32 bytes of 0xA0 + seq, so 5 is "a5a5…" in lowercase hex.
    private static byte[] Hash(long seq) => [.. Enumerable.Repeat((byte)(0xA0 + seq), 32)];

    private static Instant At(int day, int hour) => Instant.FromUtc(2027, 3, day, hour, 0);
}
