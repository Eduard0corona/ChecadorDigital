using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>datos/correcciones.csv</c> in the package for the authority (BLK-F1-030 part 30e; 04 REP-028, RN-164, RF-COR-005 CA2, TST-026) with the real
/// corrections of TimeTracking (<see cref="CorrectionExportQueriesTests.CorrectionWorldAsync"/>: one of each status, made through the API) and the real
/// chain of Integrity, anchored: every entry a row references is in a segment of <c>ledger/</c> that the verifier alone recomputes to the cut, even those
/// far after the period (a resolution today of a workday of last week, a punch reassigned from the day after the margin), and its hash in the row is the one
/// the lines of <c>ledger/</c> recompute; the texts are the reason and the justification, and no other. An <c>AddPunch</c> not applied is in the package of
/// the employer its proposal was chained with, not of the one of its workday.
/// </summary>
public sealed partial class EvidencePackageTests
{
    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("RF", "RF-COR-005")]
    [Trait("RF", "RF-AUT-003")]
    [Trait("SEC", "SEC-054")]
    public async Task RF_COR_005_CA2_the_package_has_every_correction_of_the_period_by_section_and_each_entry_its_rows_reference_in_a_segment_that_verifies()
    {
        var anchors = await azurite.NewContainerAsync();
        await using var world = await CorrectionExportQueriesTests.CorrectionWorldAsync(sql, services =>
            services.AddScoped<IAnchorBlobStore>(provider => new BlobAnchorStore(anchors, provider.GetRequiredService<ITenantContext>())));
        var c = world.Ids;
        var employee = EmployeeId.From(world.Employee);

        // Every UTC day before today anchored, as the job of 00:10 UTC does; today's entries (the resolution) are not anchored yet.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Worker.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var job = new AnchorDailyRootsJob(
                services.GetRequiredService<IntegrityDbContext>(),
                services.GetRequiredService<IAnchorBlobStore>(),
                services.GetRequiredService<IUnitOfWork>(),
                services.GetRequiredService<IOutbox>(),
                services.GetRequiredService<IClock>(),
                services.GetRequiredService<ILogger<AnchorDailyRootsJob>>());
            (await job.RunAsync(TestDatabase.TenantA, Token)).ShouldBeGreaterThan(0);
        }

        // The export of D−7 to D−4 at the work site of the worker, with the facts of datos/ of the doubles (the employer, the site and the worker of the
        // world) and the corrections and the chain of the database, in the scope of the tenant, as the job of the queue exports writes it.
        var sources = new ExportSources(new EmployerProfile(world.Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", []));
        sources.Organization.Labels[world.Site] = new WorkSiteLabel(world.Site, "CDMX", "Planta Centro");
        sources.Add(
            new EmployerEmployment(
                employee, Guid.CreateVersion7(), "001", world.Day(-400), null, [new AdscriptionPeriod(world.Site, "America/Mexico_City", world.Day(-400), null)]),
            "Ana Torres");
        var plan = new AuthorityExportPlan(
            world.Employer, new HashSet<Guid> { world.Site }, new HashSet<EmployeeId>(), new DateInterval(world.Day(-7), world.Day(-4)), false, Template.Definition);
        var request = new EvidencePackageRequest(Guid.CreateVersion7(), Code, "Inspection", "Orden 12/2027", Requester, Template, plan);
        using var keys = new LocalManifestKeys(Options(Kid));
        WrittenEvidencePackage written;
        byte[] zip;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Api.Factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var writer = new EvidencePackageWriter(
                new AuthorityExportGenerator(sources.Organization, sources.Attendance, sources.TimeTracking, services.GetRequiredService<IIntegrityLedger>()),
                services.GetRequiredService<ICorrectionExportQueries>(),
                services.GetRequiredService<IIntegrityLedger>(),
                services.GetRequiredService<IAgreementEvidence>(),
                services.GetRequiredService<IIntegrityEvidence>(),
                services.GetRequiredService<ISnapshotReader>(),
                keys,
                services.GetRequiredService<ITenantContext>(),
                services.GetRequiredService<IClock>());
            using var output = new MemoryStream();
            written = await writer.WriteAsync(request, output, Token);
            zip = output.ToArray();
        }

        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(keys));
        var manifest = package.Manifest;
        package.Paths.Take(5).ShouldBe(["LEEME.txt", $"plantilla/{TemplateId:D}.json", "datos/jornadas.csv", "datos/marcajes.csv", "datos/trabajadores.csv"]);

        // The proofs, then the ledger whose hashes the rows write, then the corrections and the acts on the agreement, then the anchors.
        var ledger = package.Paths.IndexOf(PackageV1.LedgerPath(world.Employee));
        package.Paths.FindLastIndex(static path => path.StartsWith("pruebas/", StringComparison.Ordinal)).ShouldBeLessThan(ledger);
        package.Paths[ledger + 1].ShouldBe("datos/correcciones.csv");
        package.Paths[ledger + 2].ShouldBe("datos/convenios.csv");
        package.Paths[ledger + 3].ShouldStartWith("anclajes/");

        // Every correction of the period, in the sections of REP-028, one row per event: the accepted ones, the one resolved by the employer with its rejection
        // (RF-COR-005 CA2), the rejected, the one without an answer, the pending (the reassignment from D−3 to D−4 too), the withdrawn.
        var rows = Csv.Read(package.Content["datos/correcciones.csv"]);
        rows.Select(static row => (row["seccion"], Guid.Parse(row["correccion_id"]))).Distinct().ShouldBe(
        [
            ("aceptada", c.Accepted), ("aceptada", c.Added), ("no_aceptada_resuelta_por_empleador", c.Resolved), ("rechazada", c.Rejected),
            ("sin_respuesta", c.NoResponse), ("pendiente", c.Requested), ("pendiente", c.Pending), ("pendiente", c.Reassigned), ("retirada", c.Withdrawn),
        ]);
        rows.Count.ShouldBe(16);
        rows.Where(row => Guid.Parse(row["correccion_id"]) == c.Resolved).Select(static row => (row["evento"], row["estado"], row["nota_compromiso"].Length > 0))
            .ShouldBe([("Proposed", "EmployerResolved", false), ("Rejected", "EmployerResolved", true), ("EmployerResolved", "EmployerResolved", true)]);
        rows.ShouldAllBe(row => row["trabajador_id"] == world.Employee.ToString("D") && row["numero_trabajador"] == "001" && row["zona_referencia"] == "America/Mexico_City");

        // The texts REP-028 names: the reason on every row, the justification on the row of the resolution; the answer of the worker and the evidence only
        // as their commitment.
        rows.ShouldAllBe(static row => row["motivo_texto"] == CorrectionExportQueriesTests.ReasonText && row["motivo_suprimido"] == "false");
        rows.Select(static row => (row["evento"], row["justificacion_texto"], row["justificacion_suprimida"])).Where(static cells => cells.Item2.Length > 0 || cells.Item3.Length > 0)
            .ShouldBe([("EmployerResolved", CorrectionExportQueriesTests.Justification, "false")]);
        var text = Encoding.UTF8.GetString(package.Content["datos/correcciones.csv"]);
        text.ShouldNotContain(CorrectionExportQueriesTests.RejectionText);
        text.ShouldNotContain(CorrectionExportQueriesTests.EvidenceText);

        manifest.Files.Single(static file => file.Path == "datos/correcciones.csv").Rows.ShouldBe(rows.Count);
        Csv.Read(package.Content["datos/convenios.csv"]).ShouldHaveSingleItem()["seccion"].ShouldBe("sin_convenio", "the worker never answered the agreement");
        written.RowCount.ShouldBe(rows.Count + 2, "the corrections, the one worker of trabajadores.csv and their row without agreement");

        // Each entry a row references is in a segment, recomputed by the verifier: the line of an event has the event as its source, the one of the punch
        // corrected the punch; the one that applied an added punch, the punch it created.
        var segments = manifest.Ledger.ShouldHaveSingleItem().Segments;
        var lines = PackageV1.ParseLedgerLines(package.Content[PackageV1.LedgerPath(world.Employee)]).Select(static line => LedgerEntryV1.Parse(line))
            .ToDictionary(static entry => entry.Seq);
        LedgerEntryV1 At(string seq)
        {
            var value = long.Parse(seq, CultureInfo.InvariantCulture);
            segments.ShouldContain(segment => segment.FromSeq <= value && value <= segment.ToSeq, $"seq {value}");
            return lines[value];
        }

        // Each hash of a row is the one the lines of ledger/ recompute for its seq (here from the genesis: the chain of the world starts on D−7; from the
        // leaf of the proof of a base day in the next test).
        var hashes = EntryHashes(package, TestDatabase.TenantA.Value, world.Employee);
        foreach (var row in rows)
        {
            foreach (var seq in new[] { "evento", "original", "aplicacion" })
            {
                row[$"{seq}_entry_hash"].ShouldBe(row[$"{seq}_seq"] is { Length: > 0 } value ? hashes[long.Parse(value, CultureInfo.InvariantCulture)] : "", $"{seq} {row["evento"]}");
            }

            At(row["evento_seq"]).Source.ShouldBe(Guid.Parse(row["evento_id"]));
            if (row["original_seq"] is { Length: > 0 } original)
            {
                (At(original).Source, At(original).Type).ShouldBe((Guid.Parse(row["marcaje_id"]), "PunchRecorded"));
            }

            if (row["aplicacion_seq"] is { Length: > 0 } application)
            {
                (At(application).Source, At(application).Type).ShouldBe((Guid.Parse(row["marcaje_id"]), "PunchRecorded"), "the punch the AddPunch created");
            }
        }

        // Outside the period and its margin of one UTC day (D−8 to D−3): the exit of D−3 that the reassignment touches (18:00 of Mexico City is 00:00 UTC of
        // D−2) and the resolution of today, each in its segment, past the anchored days.
        var margin = world.Day(-2).AtMidnight().InUtc().ToInstant();
        var reassigned = rows.Single(row => Guid.Parse(row["correccion_id"]) == c.Reassigned);
        Recorded(At(reassigned["original_seq"])).ShouldBeGreaterThanOrEqualTo(margin);
        var resolution = rows.Single(row => row["evento"] == "EmployerResolved");
        Recorded(At(resolution["evento_seq"])).ShouldBeGreaterThan(margin);
        segments[^1].ToSeq.ShouldBe(manifest.Cutoff.Chains.ShouldHaveSingleItem().Seq, "the chain is in the package up to the cut");

        // A byte changed in correcciones.csv: the verification of the files names it.
        var tampered = Entries(Rezip(Entries(zip), "datos/correcciones.csv", static bytes => Flip(bytes, bytes.Length / 2)));
        var verdict = Files(manifest, tampered);
        (verdict.Path, verdict.Break).ShouldBe(("datos/correcciones.csv", FileBreak.Sha256Mismatch));

        static Instant Recorded(LedgerEntryV1 entry) => Instant.FromDateTimeOffset(DateTimeOffset.Parse(entry.RecordedAt, CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public async Task An_entry_a_correction_references_before_the_margin_takes_its_day_into_the_ledger_and_one_after_the_cut_stops_the_package()
    {
        // The world of the remarks: the evidence of D2..D4 covers D1..D5, so Ana's ledger starts at seq 3 (the leaf of D0 is its base). A rejected change of
        // her entry of D3 (seq 5) whose proposal is her seq 1, of D0: the chain of the package starts at the genesis, and the verifier recomputes it.
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);
        var rejected = Correction(Ana, L(3), events: [1, 6]);
        world.Sources.Corrections.Corrections.Add(rejected);

        var (written, zip) = await WriteAsync(world, TestDatabase.TenantA, job, world.Keys);

        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        package.Manifest.Ledger.ShouldHaveSingleItem().Segments.ShouldBe([new ManifestSegmentV1(1, 8, null)]);
        var rows = Csv.Read(package.Content["datos/correcciones.csv"]);
        rows.Select(static row => (row["seccion"], row["evento_seq"], row["original_seq"], row["original_hora"]))
            .ShouldBe([("rechazada", "1", "5", "2027-03-04T08:00:00-06:00"), ("rechazada", "6", "5", "2027-03-04T08:00:00-06:00")]);
        var hashes = EntryHashes(package, TestDatabase.TenantA.Value, Ana.Value);
        rows.Select(static row => (row["evento_entry_hash"], row["original_entry_hash"])).ShouldBe([(hashes[1], hashes[5]), (hashes[6], hashes[5])], "from the genesis");
        written.RowCount.ShouldBe(9 + 2 + 3, "two workdays, four punches, three workers, the two events of the correction and a row without agreement per worker");
        world.Sources.Corrections.Asked.Select(static asked => asked.Statuses.Count).ShouldBe([1, 1, 1, 1, 2, 1], "one read per section, for the page of three");

        // A correction of the same workday under another employer is not in the package (04 REP-028: only its days under that employer), nor are its entries.
        world.Sources.Corrections.Corrections.Add(Correction(Ana, L(4), events: [7]) with { Target = rejected.Target! with { EmployerId = Guid.CreateVersion7() } });
        var (_, again) = await WriteAsync(world, TestDatabase.TenantA, job, world.Keys);
        Csv.Read(Entries(again).Content["datos/correcciones.csv"]).Count.ShouldBe(2);

        // An entry after the cut can only come from another moment than the snapshot: the package stops and what was written is not a ZIP.
        world.Sources.Corrections.Corrections.Add(Correction(Beto, L(3), events: [2]));
        var output = new MemoryStream();
        await Should.ThrowAsync<InvalidOperationException>(() => WriteAsync(world, TestDatabase.TenantA, job, world.Keys, output));
        NotAZip(output.ToArray());
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public async Task The_hash_of_each_entry_a_row_references_is_recomputed_from_the_leaf_of_the_proof_of_the_base_day_of_its_segment()
    {
        // The world of the remarks: Ana's ledger in the package starts at seq 3, and the leaf of D0 (her seq 2) is its base, whose proof is in the package.
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);
        world.Sources.Corrections.Corrections.Add(Correction(Ana, L(3), events: [6, 7]));

        var (_, zip) = await WriteAsync(world, TestDatabase.TenantA, job, world.Keys);

        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        var segment = package.Manifest.Ledger.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem();
        (segment.FromSeq, segment.ToSeq).ShouldBe((3L, 8L));
        package.Proven[(segment.BaseDate.ShouldNotBeNull(), Ana.Value)].Leaf.Seq.ShouldBe(2);
        var hashes = EntryHashes(package, TestDatabase.TenantA.Value, Ana.Value);
        Csv.Read(package.Content["datos/correcciones.csv"]).Select(static row => (row["evento_seq"], row["evento_entry_hash"], row["original_seq"], row["original_entry_hash"]))
            .ShouldBe([("6", hashes[6], "5", hashes[5]), ("7", hashes[7], "5", hashes[5])]);
        hashes.Values.ShouldAllBe(static hash => hash.Length == 64 && hash.All(static character => char.IsAsciiDigit(character) || char.IsAsciiLetterLower(character)));
    }

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("RF", "RF-COR-005")]
    public async Task An_AddPunch_not_applied_is_in_the_package_of_the_employer_its_proposal_was_chained_with_and_not_of_the_one_of_its_workday()
    {
        // Ana works for the employer of the world until D3 and for another one from D4, at Mexico City. Her shift of D3 ends at 06:00 of D4 and she forgot
        // that exit: HR proposed it for the workday of D3, but CorrectionWindow placed it at the proposed time, under the new employer, and chained its
        // proposal with it (today, seq 9 of her chain). Pending, so it has no punch yet.
        await using var world = await WorldAsync();
        var other = Guid.Parse("0199e000-0000-7000-8000-0000000000e2");
        var centro = Guid.Parse("0199e000-0000-7000-8000-0000000005a2");
        var employments = world.Sources.Organization.Employments;
        var index = employments.FindIndex(static employment => employment.Employee == Ana);
        employments[index] = employments[index] with
        {
            TerminationDate = L(3),
            Adscriptions = [new AdscriptionPeriod(Monterrey, Mty, new LocalDate(2020, 1, 1), L(4))],
        };
        var next = new ExportSources(new EmployerProfile(other, "Servicios del Centro, S.A. de C.V.", "SCE020202CD3", []));
        next.Organization.Labels[centro] = new WorkSiteLabel(centro, "CDMX", "Planta Centro");
        next.Add(new EmployerEmployment(Ana, Guid.CreateVersion7(), "B-77", L(4), null, [new AdscriptionPeriod(centro, "America/Mexico_City", L(4), null)]), "Ana Torres");
        var proposal = Guid.CreateVersion7();
        var chained = await ProposalAsync(world, Ana, other, proposal);
        chained.Seq.ShouldBe(9);
        var night = AddPunch(Ana, L(3), At(D(4), 12), proposal, chained.Seq);
        world.Sources.Corrections.Corrections.Add(night);
        next.Corrections.Corrections.Add(night);

        // The package of the employer of the world (D2 to D4 at Monterrey): its relation and its adscription cover the workday of D3, but the chain says
        // the correction is not of it, so neither it nor its entry is in the package.
        var (_, first) = await WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), world.Keys);
        var mine = VerifyWithTheVerifierAlone(first, await PublishedAsync(world.Keys));
        Csv.Read(mine.Content["datos/correcciones.csv"]).ShouldBeEmpty();
        mine.Manifest.Ledger.ShouldHaveSingleItem().Segments.ShouldAllBe(segment => segment.ToSeq < chained.Seq);

        // The package of the new employer (D2 to D4 at Mexico City) holds it: in the zone of the adscription at the proposed time, with the number of Ana
        // there, and its proposal in a segment of ledger/ whose hash the verifier alone recomputes.
        var plan = new AuthorityExportPlan(other, new HashSet<Guid> { centro }, new HashSet<EmployeeId>(), new DateInterval(L(2), L(4)), false, Template.Definition);
        var request = new EvidencePackageRequest(Guid.CreateVersion7(), Code, "Inspection", "Orden 12/2027", Requester, Template, plan);
        byte[] second;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
            using var output = new MemoryStream();
            await Writer(next, scope.ServiceProvider, world.Keys).WriteAsync(request, output, Token);
            second = output.ToArray();
        }

        var theirs = VerifyWithTheVerifierAlone(second, await PublishedAsync(world.Keys));
        var row = Csv.Read(theirs.Content["datos/correcciones.csv"]).ShouldHaveSingleItem();
        (row["seccion"], row["correccion_id"], row["numero_trabajador"], row["fecha_jornada"], row["zona_referencia"], row["propuesto_hora"])
            .ShouldBe(("pendiente", night.CorrectionId.ToString("D"), "B-77", "2027-03-04", "America/Mexico_City", "2027-03-05T06:00:00-06:00"));
        (row["evento_id"], row["evento_seq"]).ShouldBe((proposal.ToString("D"), "9"));
        row["evento_entry_hash"].ShouldBe(EntryHashes(theirs, TestDatabase.TenantA.Value, Ana.Value)[chained.Seq]);
    }

    [Theory]
    [InlineData("correcciones")]
    [InlineData("convenios")]
    public async Task A_template_with_a_file_named_as_the_corrections_or_the_agreements_is_refused_before_anything_is_read_or_written(string name)
    {
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);
        var reserved = new AuthorityExportTemplate(
            TemplateId, "STPS-JORNADAS", 1, new ExportTemplateDefinition([ExportSources.File(name, ExportVocabulary.Employees)]));
        var request = EvidencePackageRequest.For(job, reserved, AuthorityExportPlan.For(job, reserved.Definition).ShouldNotBeNull(), Code);
        var output = new MemoryStream();
        var asked = world.Sources.Organization.Pages.Count;

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
            var refused = await Should.ThrowAsync<ExportGenerationException>(() => Writer(world, scope.ServiceProvider, world.Keys).WriteAsync(request, output, Token));
            refused.Code.ShouldBe(ExportGenerationErrors.TemplateFileReserved);
        }

        output.Length.ShouldBe(0);
        world.Sources.Organization.Pages.Count.ShouldBe(asked);
    }

    // The entryHash of each entry of ledger/{employee}.jsonl in lowercase hex, recomputed as jornada-verify does: from the genesis, or from the leaf of the
    // proof of the base day of its segment; the last one is the hash of the cut.
    private static Dictionary<long, string> EntryHashes(VerifiedPackage package, Guid tenant, Guid employee)
    {
        var lines = PackageV1.ParseLedgerLines(package.Content[PackageV1.LedgerPath(employee)]);
        var segments = package.Manifest.Ledger.Single(ledger => ledger.Employee == employee).Segments;
        Dictionary<long, string> hashes = [];
        var line = 0;
        byte[] previous = [];
        foreach (var segment in segments)
        {
            previous = segment.FromSeq == 1 ? LedgerV1.Genesis(tenant, employee) : package.Proven[(segment.BaseDate!.Value, employee)].Leaf.EntryHash.ToArray();
            for (var seq = segment.FromSeq; seq <= segment.ToSeq; seq++)
            {
                previous = LedgerV1.EntryHash(previous, lines[line++].Span);
                hashes[seq] = Convert.ToHexStringLower(previous);
            }
        }

        line.ShouldBe(lines.Count);
        var cut = package.Manifest.Cutoff.Chains.Single(chain => chain.Employee == employee);
        if (segments[^1].ToSeq == cut.Seq)
        {
            hashes[cut.Seq].ShouldBe(Convert.ToHexStringLower(cut.EntryHash.Span));
        }

        return hashes;
    }

    // Chains in tenant A, at the clock of the world, the proposal of a correction of a worker under an employer, as ProposeCorrection does: the package
    // reads its type, its source and its employer.
    private static async Task<LedgerReceipt> ProposalAsync(World world, EmployeeId employee, Guid employer, Guid source)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
        var ledger = scope.ServiceProvider.GetRequiredService<IIntegrityLedger>();
        LedgerReceipt? receipt = null;
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<int>(
            async cancellationToken =>
            {
                receipt = await ledger.AppendAsync(
                    new LedgerFact(
                        employee, employer, Jornada.Modules.Integrity.Contracts.Ledger.LedgerEntryTypes.CorrectionProposed, source, new JsonObject { ["kind"] = "AddPunch" }),
                    cancellationToken);
                return 1;
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
        return receipt.ShouldNotBeNull();
    }

    // A pending AddPunch of HR of the exit of a worker at the time given, whose proposal is the event at the seq given.
    private static CorrectionForExport AddPunch(EmployeeId employee, LocalDate workday, Instant at, Guid proposal, long seq)
    {
        var hr = UserId.From(Guid.CreateVersion7());
        return new CorrectionForExport(
            Guid.CreateVersion7(), employee, workday, "AddPunch", "Hr", CorrectionStatusCode.PendingEmployee, null, "ForgotToPunch", "cmVhc29u",
            new NoteTextForExport("Olvidé registrar mi salida"), hr, Now, Now + Duration.FromDays(3), null,
            PunchTypeCode.ClockOut, at, null, null, null, null,
            [new CorrectionEventForExport(proposal, "Proposed", null, "PendingEmployee", "Proposer", hr, null, Now, seq, "c2hh", null, null, null)]);
    }

    // A rejected change of time of HR of the entry of a worker at Monterrey (seq 5, at 14:00 UTC of the day), with an event at each seq given.
    private static CorrectionForExport Correction(EmployeeId employee, LocalDate workday, long[] events)
    {
        var at = Instant.FromUtc(workday.Year, workday.Month, workday.Day, 14, 0);
        var hr = UserId.From(Guid.CreateVersion7());
        return new CorrectionForExport(
            Guid.CreateVersion7(), employee, workday, "ChangeTime", "Hr", CorrectionStatusCode.Rejected, null, "ForgotToPunch", "cmVhc29u",
            new NoteTextForExport("Olvidé registrar mi entrada"), hr, at, null, null,
            null, at - Duration.FromMinutes(15), null,
            new CorrectionPunchForExport(
                Guid.CreateVersion7(), "F-1", Employer, Monterrey, Mty, 5, PunchTypeCode.ClockIn, at, PunchTypeCode.ClockIn, at, PunchStatusCode.Valid, workday),
            null, null,
            [.. events.Select(seq => new CorrectionEventForExport(
                Guid.CreateVersion7(), seq == events[0] ? "Proposed" : "Rejected", null, seq == events[0] ? "PendingEmployee" : "Rejected", "Proposer", hr, null, at,
                seq, "c2hh", null, null, null))]);
    }
}
