using System.Text;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The file <c>datos/convenios.csv</c> of the package for the authority (<see cref="AgreementsExportFile"/>, 04 REP-028, RN-168, TST-040 in its part of
/// the export; BLK-F1-030 part 30f): its columns, which acts of a worker it holds (the last one before the period, the last acceptance before it when a
/// decline came after, every act of the period, none after it), the row of a worker without an act, the reference zone and the number of the worker of
/// each act, the acceptance HR registers (paper, collective contract, internal regulation) as the chain records it, and what is guarded against formulas.
/// </summary>
public sealed class AgreementsExportFileTests
{
    private const string Mty = "America/Monterrey";

    private static readonly Guid Employer = Guid.Parse("0199f000-0000-7000-8000-0000000000e1");

    private static readonly Guid Monterrey = Guid.Parse("0199f000-0000-7000-8000-0000000005a1");

    private static readonly Guid Tijuana = Guid.Parse("0199f000-0000-7000-8000-0000000005a2");

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199f000-0000-7000-8000-00000000a001"));

    private static readonly EmployeeId Beto = EmployeeId.From(Guid.Parse("0199f000-0000-7000-8000-00000000a002"));

    private static readonly DateInterval Period = new(new LocalDate(2027, 3, 2), new LocalDate(2027, 3, 4));

    private static readonly AuthorityExportPlan Plan = new(
        Employer, new HashSet<Guid> { Monterrey }, new HashSet<EmployeeId>(), Period, false, new ExportTemplateDefinition([ExportSources.File("trabajadores", ExportVocabulary.Employees)]));

    private static readonly AuthorityExportGenerator.ExportWorker Worker = new(
        Ana, [new EmployerEmployment(Ana, Guid.CreateVersion7(), "001", new LocalDate(2020, 1, 1), null, [new AdscriptionPeriod(Monterrey, Mty, new LocalDate(2020, 1, 1), null)])]);

    [Fact]
    [Trait("TST", "TST-040")]
    public void The_header_has_the_columns_of_REP_028_in_spanish_once_each_without_the_device_or_the_address_and_only_the_number_is_guarded()
    {
        AgreementsExportFile.FileName.ShouldBe("convenios.csv");
        AgreementsExportFile.Headers.ShouldBe(
        [
            "seccion", "trabajador_id", "numero_trabajador", "zona_referencia", "acto_id", "version_convenio_id", "accion", "canal", "contenido_sha256",
            "registrado_en", "seq", "entry_hash",
        ]);
        AgreementsExportFile.Headers.Distinct(StringComparer.Ordinal).Count().ShouldBe(AgreementsExportFile.Headers.Count);
        AgreementsExportFile.Headers.ShouldAllBe(header => header.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '_'));
        AgreementsExportFile.Headers.ShouldNotContain(header => header.Contains("disposit", StringComparison.Ordinal) || header.Contains("ip", StringComparison.Ordinal));
        AgreementsExportFile.Guarded.Count.ShouldBe(AgreementsExportFile.Headers.Count);
        AgreementsExportFile.Headers.Where((_, index) => AgreementsExportFile.Guarded[index]).ShouldBe(["numero_trabajador"]);
        new[] { AgreementsExportFile.BeforePeriod, AgreementsExportFile.InPeriod, AgreementsExportFile.WithoutAgreement }
            .ShouldBe(["anterior_al_periodo", "en_el_periodo", "sin_convenio"]);
    }

    [Fact]
    [Trait("TST", "TST-040")]
    public void The_file_holds_the_last_act_before_the_period_and_every_act_of_the_period_by_seq_and_none_older_or_after_it()
    {
        // v1 accepted in January and v2 in February; in the period, v3 declined on the app and accepted on paper before HR; v4 accepted after it.
        var rows = Rows(
        [
            Act(Ana, 20, At(3, 10, 18), "Accepted", "App", version: 4),
            Act(Ana, 3, Instant.FromUtc(2027, 1, 10, 16, 0), "Accepted", "App", version: 1),
            Act(Ana, 15, At(3, 4, 17), "Accepted", "Paper", version: 3),
            Act(Ana, 7, Instant.FromUtc(2027, 2, 20, 16, 0), "Accepted", "Web", version: 2),
            Act(Ana, 12, At(3, 3, 15), "Declined", "App", version: 3),
        ]);

        rows.Select(static row => (row["seccion"], row["seq"], row["accion"], row["canal"], row["version_convenio_id"])).ShouldBe(
        [
            ("anterior_al_periodo", "7", "Accepted", "Web", Version(2).ToString("D")),
            ("en_el_periodo", "12", "Declined", "App", Version(3).ToString("D")),
            ("en_el_periodo", "15", "Accepted", "Paper", Version(3).ToString("D")),
        ]);
    }

    [Fact]
    [Trait("TST", "TST-040")]
    public void When_the_last_act_before_the_period_is_a_decline_the_last_acceptance_before_it_goes_too_because_the_records_stay_tied_to_it()
    {
        // v1 accepted, v2 declined twice: the period starts under v1 (RN-168), and the file says so with both acts.
        var rows = Rows(
        [
            Act(Ana, 2, Instant.FromUtc(2027, 1, 5, 16, 0), "Accepted", "App", version: 1),
            Act(Ana, 4, Instant.FromUtc(2027, 1, 20, 16, 0), "Accepted", "App", version: 1),
            Act(Ana, 6, Instant.FromUtc(2027, 2, 10, 16, 0), "Declined", "App", version: 2),
            Act(Ana, 9, Instant.FromUtc(2027, 2, 25, 16, 0), "Declined", "Web", version: 2),
        ]);

        rows.Select(static row => (row["seccion"], row["seq"], row["accion"])).ShouldBe(
            [("anterior_al_periodo", "4", "Accepted"), ("anterior_al_periodo", "9", "Declined")]);

        // A worker who only declined: the declines, and no acceptance is made up.
        var declined = Rows([Act(Ana, 6, Instant.FromUtc(2027, 2, 10, 16, 0), "Declined", "App", version: 2)]);
        declined.Select(static row => (row["seccion"], row["seq"], row["accion"])).ShouldBe([("anterior_al_periodo", "6", "Declined")]);
    }

    [Fact]
    [Trait("TST", "TST-040")]
    public void A_worker_without_an_act_up_to_the_end_of_the_period_has_one_row_without_agreement_with_only_the_worker()
    {
        foreach (var acts in new IReadOnlyCollection<ChainedAgreementAct>[] { [], [Act(Ana, 20, At(3, 10, 18), "Accepted", "App", version: 4)] })
        {
            var rows = Rows(acts);
            rows.Count.ShouldBe(1);
            var row = rows[0];
            (row["seccion"], row["trabajador_id"], row["numero_trabajador"]).ShouldBe(("sin_convenio", Ana.Value.ToString("D"), "001"));
            AgreementsExportFile.Headers.Skip(3).ShouldAllBe(header => row[header].Length == 0);
        }
    }

    [Theory]
    [Trait("TST", "TST-040")]
    [InlineData("Paper")]
    [InlineData("Cct")]
    [InlineData("InternalRegulation")]
    [InlineData("App")]
    [InlineData("Web")]
    public void An_act_is_written_as_the_chain_records_it_the_hashes_in_lowercase_hex_and_the_instant_with_the_offset_of_its_zone(string channel)
    {
        var act = Act(Ana, 11, At(3, 3, 17, 30), "Accepted", channel, version: 3);

        var row = Rows([act]).ShouldHaveSingleItem();

        row["seccion"].ShouldBe("en_el_periodo");
        row["trabajador_id"].ShouldBe(Ana.Value.ToString("D"));
        row["numero_trabajador"].ShouldBe("001");
        row["zona_referencia"].ShouldBe(Mty);
        row["acto_id"].ShouldBe(act.ActId.ToString("D"));
        row["version_convenio_id"].ShouldBe(Version(3).ToString("D"));
        (row["accion"], row["canal"]).ShouldBe(("Accepted", channel));
        row["contenido_sha256"].ShouldBe(string.Concat(Enumerable.Repeat("c3", 32)));
        row["registrado_en"].ShouldBe("2027-03-03T11:30:00-06:00", "17:30 UTC is 11:30 in Monterrey");
        row["seq"].ShouldBe("11");
        row["entry_hash"].ShouldBe(string.Concat(Enumerable.Repeat("ab", 32)));
    }

    [Fact]
    [Trait("TST", "TST-040")]
    public void An_act_is_before_in_or_after_the_period_by_its_date_in_the_reference_zone_of_the_worker()
    {
        // 05:30 UTC of 2 March is 23:30 of 1 March in Monterrey; 05:30 UTC of 5 March, 23:30 of 4 March; 06:30 UTC of 5 March, 00:30 of 5 March.
        var rows = Rows(
        [
            Act(Ana, 1, At(3, 2, 5, 30), "Accepted", "App", version: 1),
            Act(Ana, 2, At(3, 5, 5, 30), "Accepted", "App", version: 2),
            Act(Ana, 3, At(3, 5, 6, 30), "Accepted", "App", version: 3),
        ]);

        rows.Select(static row => (row["seccion"], row["seq"], row["registrado_en"])).ShouldBe(
        [
            ("anterior_al_periodo", "1", "2027-03-01T23:30:00-06:00"),
            ("en_el_periodo", "2", "2027-03-04T23:30:00-06:00"),
        ]);
    }

    [Fact]
    [Trait("TST", "TST-040")]
    public void The_zone_and_the_number_of_an_act_are_those_of_the_worker_when_it_was_recorded()
    {
        // Ana was number 001 in Monterrey until 2 March and is number 002 in Tijuana since 3 March; Beto has no adscription the export sees.
        var moved = new AuthorityExportGenerator.ExportWorker(
            Ana,
            [
                new EmployerEmployment(
                    Ana, Guid.CreateVersion7(), "001", new LocalDate(2026, 6, 1), new LocalDate(2027, 3, 2),
                    [new AdscriptionPeriod(Monterrey, Mty, new LocalDate(2026, 6, 1), new LocalDate(2027, 3, 2))]),
                new EmployerEmployment(
                    Ana, Guid.CreateVersion7(), "002", new LocalDate(2027, 3, 3), null, [new AdscriptionPeriod(Tijuana, "America/Tijuana", new LocalDate(2027, 3, 3), null)]),
            ]);

        AgreementsExportFile.Zone(moved, Instant.FromUtc(2026, 1, 10, 12, 0)).Id.ShouldBe(Mty, "before every adscription: the earliest one");
        AgreementsExportFile.Zone(moved, At(3, 2, 12, 0)).Id.ShouldBe(Mty);
        AgreementsExportFile.Zone(moved, At(3, 3, 12, 0)).Id.ShouldBe("America/Tijuana");
        var unplaced = new AuthorityExportGenerator.ExportWorker(Beto, [new EmployerEmployment(Beto, Guid.CreateVersion7(), "B-1", new LocalDate(2020, 1, 1), null, [])]);
        AgreementsExportFile.Zone(unplaced, At(3, 3, 12, 0)).ShouldBe(AgreementsExportFile.CountryZone);
        AgreementsExportFile.CountryZone.Id.ShouldBe("America/Mexico_City");

        var rows = Rows([Act(Ana, 5, At(3, 2, 15, 0), "Accepted", "App", version: 1), Act(Ana, 8, At(3, 3, 20, 0), "Declined", "App", version: 2)], moved);

        rows.Select(static row => (row["numero_trabajador"], row["zona_referencia"], row["registrado_en"])).ShouldBe(
        [
            ("001", Mty, "2027-03-02T09:00:00-06:00"),
            ("002", "America/Tijuana", "2027-03-03T12:00:00-08:00"),
        ]);
    }

    [Fact]
    public void An_act_of_another_worker_is_refused()
    {
        Should.Throw<ArgumentException>(() => AgreementsExportFile.Select(Plan, Worker, [Act(Beto, 1, At(3, 3, 12, 0), "Accepted", "App", version: 1)]));
    }

    [Fact]
    [Trait("TST", "TST-040")]
    public async Task The_file_is_a_csv_of_the_export_and_a_number_of_worker_a_spreadsheet_would_run_is_guarded_but_never_a_hash()
    {
        var worker = new AuthorityExportGenerator.ExportWorker(Ana, [Worker.Employments[0] with { EmployeeNumber = "=1+1" }]);
        var other = new AuthorityExportGenerator.ExportWorker(Beto, [Worker.Employments[0] with { Employee = Beto, EmployeeNumber = "7,8" }]);
        var act = Act(Ana, 11, At(3, 3, 17, 30), "Accepted", "App", version: 3);
        IReadOnlyList<IReadOnlyList<string>> cells =
        [
            .. AgreementsExportFile.Rows(Plan, worker, AgreementsExportFile.Select(Plan, worker, [act])),
            .. AgreementsExportFile.Rows(Plan, other, AgreementsExportFile.Select(Plan, other, [])),
        ];
        using var output = new MemoryStream();

        var count = await CsvExportWriter.WriteAsync(
            output, AgreementsExportFile.Separator, AgreementsExportFile.Headers, AgreementsExportFile.Guarded, cells.ToAsyncEnumerable(), TestContext.Current.CancellationToken);

        count.ShouldBe(2);
        var bytes = output.ToArray();
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n");
        lines.Length.ShouldBe(4, "the header, two rows and the end of the last line");
        lines[0].ShouldBe(string.Join(',', AgreementsExportFile.Headers));
        lines[1].ShouldBe(
            $"en_el_periodo,{Ana.Value:D},'=1+1,{Mty},{act.ActId:D},{Version(3):D},Accepted,App,{string.Concat(Enumerable.Repeat("c3", 32))}," +
            $"2027-03-03T11:30:00-06:00,11,{string.Concat(Enumerable.Repeat("ab", 32))}");
        lines[2].ShouldBe($"sin_convenio,{Beto.Value:D},\"7,8\",,,,,,,,,");
        var read = Csv.Read(bytes);
        (read[0]["numero_trabajador"], read[1]["numero_trabajador"]).ShouldBe(("'=1+1", "7,8"));
    }

    private static List<Dictionary<string, string>> Rows(IReadOnlyCollection<ChainedAgreementAct> acts, AuthorityExportGenerator.ExportWorker? worker = null)
    {
        worker ??= Worker;
        return
        [
            .. AgreementsExportFile.Rows(Plan, worker, AgreementsExportFile.Select(Plan, worker, acts)).Select(static cells =>
            {
                cells.Count.ShouldBe(AgreementsExportFile.Headers.Count);
                return AgreementsExportFile.Headers.Zip(cells).ToDictionary(static pair => pair.First, static pair => pair.Second, StringComparer.Ordinal);
            }),
        ];
    }

    // An act as the chain records it: the SHA-256 of the text of the version is 32 bytes of 0xC3, the entryHash 32 bytes of 0xAB.
    private static ChainedAgreementAct Act(EmployeeId employee, long seq, Instant at, string action, string channel, int version) => new(
        employee,
        seq,
        at,
        Enumerable.Repeat((byte)0xAB, 32).ToArray(),
        Guid.Parse($"0199f000-0000-7000-8000-0000000ac{seq:000}"),
        Version(version),
        action,
        channel,
        Enumerable.Repeat((byte)0xC3, 32).ToArray());

    private static Guid Version(int number) => Guid.Parse($"0199f000-0000-7000-8000-0000000fe{number:000}");

    private static Instant At(int month, int day, int hour, int minute = 0) => Instant.FromUtc(2027, month, day, hour, minute);
}
