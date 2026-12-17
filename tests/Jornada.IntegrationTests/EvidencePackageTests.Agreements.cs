using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>datos/convenios.csv</c> in the package for the authority (BLK-F1-030 part 30f; 04 REP-028, RN-168, TST-040 in its part of the export) with the real
/// chain of Integrity, anchored, and the acts chained with the body Compliance writes (<see cref="AnswerAgreementHandler.Body"/>): each worker of the export
/// with the last act before the period (and the last acceptance before it when that act is a decline), every act of the period and none after it or on
/// the agreement of another employer, or one row without agreement; every entry a row references is in a segment of <c>ledger/</c> that the verifier
/// alone recomputes to the cut, even one days before the margin, and the row says what that line says, with the hash the line recomputes.
/// </summary>
/// <remarks>
/// The world of these tests (D<i>n</i> is 2027-03-01 plus <i>n</i> days; Monterrey is UTC−6), tenant A, the export of D2 to D4 at Monterrey (its
/// evidence covers D1 to D5):
/// <list type="bullet">
/// <item>Ana: D0 [1 v1 accepted on the app, 2 punch, 3 v2 declined on the web, 4 punch], D1 [5, 6 punches], D3 [7 punch, 8 an act on the agreement of
/// another employer, 9 v2 accepted on paper before HR, 10 punch], D4 [11 punch, 12 v3 declined on the app, 13 punch]; after the anchors, D7 [14 v3
/// accepted on the app];</item>
/// <item>Beto: D0 [1 punch, 2 v1 accepted on the app], D1 [3 v2 accepted on the web];</item>
/// <item>Carla, hired but without a chain.</item>
/// </list>
/// Anchored at D6 00:10 from D0 to D5; the package is written at D8 18:00.
/// </remarks>
public sealed partial class EvidencePackageTests
{
    private const string AgreementAccepted = Modules.Integrity.Contracts.Ledger.LedgerEntryTypes.AgreementAccepted;

    private static readonly Guid OtherEmployer = Guid.Parse("0199e000-0000-7000-8000-0000000000e2");

    [Fact]
    [Trait("TST", "TST-040")]
    [Trait("SEC", "SEC-054")]
    public async Task The_package_has_the_acts_on_the_agreement_of_each_worker_and_each_entry_they_reference_in_a_segment_that_verifies()
    {
        var (world, acts) = await AgreementWorldAsync();
        await using var disposing = world;

        var (written, zip) = await WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), world.Keys);

        // The package verifies with the verifier alone; the file goes after the corrections, before the anchors, and the manifest declares it with its rows.
        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        var manifest = package.Manifest;
        var corrections = package.Paths.IndexOf("datos/correcciones.csv");
        package.Paths[corrections + 1].ShouldBe("datos/convenios.csv");
        package.Paths[corrections + 2].ShouldStartWith("anclajes/");
        package.Paths.FindLastIndex(static path => path.StartsWith("ledger/", StringComparison.Ordinal)).ShouldBeLessThan(corrections);

        // Ana: v1 accepted and v2 declined before the period (the records of the period stay tied to v1), v2 accepted on paper and v3 declined in it; not
        // the act on the agreement of the other employer, nor v3 accepted after the period. Beto: only v2, his last act before the period. Carla: none.
        var rows = Csv.Read(package.Content["datos/convenios.csv"]);
        rows.Select(static row => (row["seccion"], row["trabajador_id"], row["seq"], row["accion"], row["canal"])).ShouldBe(
        [
            ("anterior_al_periodo", Ana.Value.ToString("D"), "1", "Accepted", "App"),
            ("anterior_al_periodo", Ana.Value.ToString("D"), "3", "Declined", "Web"),
            ("en_el_periodo", Ana.Value.ToString("D"), "9", "Accepted", "Paper"),
            ("en_el_periodo", Ana.Value.ToString("D"), "12", "Declined", "App"),
            ("anterior_al_periodo", Beto.Value.ToString("D"), "3", "Accepted", "Web"),
            ("sin_convenio", Carla.Value.ToString("D"), string.Empty, string.Empty, string.Empty),
        ]);
        rows.Select(static row => (row["numero_trabajador"], row["zona_referencia"])).Distinct().ShouldBe([("001", Mty), ("002", Mty), ("003", string.Empty)]);
        rows[0]["registrado_en"].ShouldBe("2027-03-01T07:00:00-06:00", "13:00 UTC of D0 in Monterrey");
        manifest.Files.Single(static file => file.Path == "datos/convenios.csv").Rows.ShouldBe(rows.Count);
        written.RowCount.ShouldBe(3 + rows.Count, "the three workers of trabajadores.csv and the rows of convenios.csv; no workday, punch or correction");

        // The acts of D0 are before the margin (D1): they bring D0 into Ana's ledger, from the genesis; Beto's chain from the leaf of D0, his act of D1.
        // Neither the act after the period (14) nor Beto's older acceptance (2) are referenced, so neither is in ledger/.
        manifest.Ledger.Select(static ledger => (ledger.Employee, ledger.Segments.Count)).ShouldBe([(Ana.Value, 1), (Beto.Value, 1)]);
        manifest.Ledger[0].Segments[0].ShouldBe(new ManifestSegmentV1(1, 13, null));
        manifest.Ledger[1].Segments[0].ShouldBe(new ManifestSegmentV1(3, 3, D(0)));

        // What LEEME.txt asks of each row (its step 5): its seq is in a segment of ledger/, its entry_hash is the one the verifier recomputes for that line,
        // and that line is an AgreementAccepted whose source is the act and whose body says the version, the action, the channel and the hash of the text.
        foreach (var row in rows.Where(static row => row["seccion"] != "sin_convenio"))
        {
            var employee = Guid.Parse(row["trabajador_id"]);
            var seq = long.Parse(row["seq"], System.Globalization.CultureInfo.InvariantCulture);
            row["entry_hash"].ShouldBe(EntryHashes(package, TestDatabase.TenantA.Value, employee)[seq]);
            var segment = manifest.Ledger.Single(ledger => ledger.Employee == employee).Segments.Single(segment => segment.FromSeq <= seq && seq <= segment.ToSeq);
            var line = PackageV1.ParseLedgerLines(package.Content[PackageV1.LedgerPath(employee)])[(int)(seq - segment.FromSeq)];
            var entry = LedgerEntryV1.Parse(line);
            (entry.Seq, entry.Type, entry.Source, entry.Employer).ShouldBe((seq, "AgreementAccepted", Guid.Parse(row["acto_id"]), Employer));
            var body = JsonNode.Parse(line.Span)!["body"]!;
            ((string?)body["agreementVersionId"], (string?)body["action"], (string?)body["channel"]).ShouldBe((row["version_convenio_id"], row["accion"], row["canal"]));
            Convert.ToHexStringLower(Base64Url.DecodeFromChars((string)body["contentSha256"]!)).ShouldBe(row["contenido_sha256"]);
            var act = acts[(EmployeeId.From(employee), seq)];
            (act.Id, act.AgreementVersionId).ShouldBe((Guid.Parse(row["acto_id"]), Guid.Parse(row["version_convenio_id"])));
        }

        // The device and the commitment of the address stay in the lines of ledger/, never in the CSV.
        var text = Encoding.UTF8.GetString(package.Content["datos/convenios.csv"]);
        foreach (var act in acts.Values)
        {
            if (act.DeviceId is { } device)
            {
                text.ShouldNotContain(device.ToString("D"), Case.Insensitive);
            }

            if (act.IpCommitment is { } commitment)
            {
                text.ShouldNotContain(Base64Url.EncodeToString(commitment), Case.Sensitive);
                text.ShouldNotContain(Convert.ToHexStringLower(commitment), Case.Insensitive);
            }
        }

        // A byte of the file changed: the verification of the files names it.
        var tampered = Entries(Rezip(Entries(zip), "datos/convenios.csv", static bytes => Flip(bytes, bytes.Length / 2)));
        var verdict = Files(manifest, tampered);
        (verdict.Path, verdict.Break).ShouldBe(("datos/convenios.csv", FileBreak.Sha256Mismatch));
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task An_act_whose_hash_is_not_the_one_the_ledger_of_the_package_recomputes_stops_the_package()
    {
        var (world, _) = await AgreementWorldAsync();
        await using var disposing = world;

        // A generator whose read of the acts gives a hash its ledger does not: the rows would say something ledger/ does not, so nothing is written.
        var output = new MemoryStream();
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var ledger = services.GetRequiredService<IIntegrityLedger>();
            var writer = new EvidencePackageWriter(
                new AuthorityExportGenerator(world.Sources.Organization, world.Sources.Attendance, world.Sources.TimeTracking, ledger),
                world.Sources.Corrections,
                ledger,
                new ForgedAgreements(services.GetRequiredService<IAgreementEvidence>()),
                services.GetRequiredService<IIntegrityEvidence>(),
                services.GetRequiredService<ISnapshotReader>(),
                world.Keys,
                services.GetRequiredService<ITenantContext>(),
                services.GetRequiredService<IClock>());
            var refused = await Should.ThrowAsync<InvalidOperationException>(() => writer.WriteAsync(Request(Job(TestDatabase.TenantA)), output, Token));
            refused.Message.ShouldNotContain(Ana.Value.ToString());
        }

        NotAZip(output.ToArray());
    }

    // Builds the world of the remarks; the acts by worker and seq.
    private async Task<(World World, Dictionary<(EmployeeId, long), AgreementAcceptance> Acts)> AgreementWorldAsync()
    {
        var sources = new ExportSources(new EmployerProfile(
            Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", [new(Guid.CreateVersion7(), "Y9876543210", Monterrey, true)]));
        sources.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        foreach (var (employee, number, name) in new[] { (Ana, "001", "Ana Torres"), (Beto, "002", "Beto Ruiz"), (Carla, "003", "Carla Díaz") })
        {
            sources.Add(
                new EmployerEmployment(employee, Guid.CreateVersion7(), number, new LocalDate(2020, 1, 1), null, [new(Monterrey, Mty, new LocalDate(2020, 1, 1), null)]),
                name);
        }

        var keys = new LocalManifestKeys(Options(Kid));
        var anchors = await AnchorWorld.CreateAsync(sql, azurite, At(D(0), 0));
        var chains = new Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>>();
        var acts = new Dictionary<(EmployeeId, long), AgreementAcceptance>();
        List<LedgerReceipt> Of(EmployeeId employee) =>
            chains.TryGetValue((TestDatabase.TenantA, employee), out var list) ? list : chains[(TestDatabase.TenantA, employee)] = [];

        async Task PunchAsync(EmployeeId employee, int day, int hour)
        {
            anchors.Clock.Now = At(D(day), hour);
            var receipt = await AppendAsync(anchors, TestDatabase.TenantA, employee, Employer, hour < 18 ? "ClockIn" : "ClockOut");
            receipt.Seq.ShouldBe(Of(employee).Count + 1);
            Of(employee).Add(receipt);
        }

        async Task AnswerAsync(EmployeeId employee, int day, int hour, string action, string channel, int version, Guid? employer = null)
        {
            anchors.Clock.Now = At(D(day), hour);
            var act = new AgreementAcceptance
            {
                Id = Guid.CreateVersion7(),
                EmployeeId = employee,
                AgreementVersionId = Guid.Parse($"0199e000-0000-7000-8000-0000000fe{version:000}"),
                Action = action,
                Channel = channel,
                ContentSha256 = [.. Enumerable.Repeat((byte)(0xC0 + version), 32)],
                DeviceId = channel == "App" ? Guid.CreateVersion7() : null,
                IpCommitment = channel == "App" ? null : [.. Enumerable.Repeat((byte)(0x10 + version), 32)],
            };
            var receipt = await AppendAsync(
                anchors, TestDatabase.TenantA, employee, employer ?? Employer, AgreementAccepted, act.Id, AnswerAgreementHandler.Body(act));
            receipt.Seq.ShouldBe(Of(employee).Count + 1);
            Of(employee).Add(receipt);
            acts[(employee, receipt.Seq)] = act;
        }

        await AnswerAsync(Ana, 0, 13, "Accepted", "App", 1);
        await PunchAsync(Ana, 0, 14);
        await AnswerAsync(Ana, 0, 15, "Declined", "Web", 2);
        await PunchAsync(Beto, 0, 15);
        await AnswerAsync(Beto, 0, 16, "Accepted", "App", 1);
        await PunchAsync(Ana, 0, 23);
        await PunchAsync(Ana, 1, 14);
        await AnswerAsync(Beto, 1, 16, "Accepted", "Web", 2);
        await PunchAsync(Ana, 1, 23);
        await PunchAsync(Ana, 3, 14);
        await AnswerAsync(Ana, 3, 15, "Accepted", "App", 7, OtherEmployer);
        await AnswerAsync(Ana, 3, 16, "Accepted", "Paper", 2);
        await PunchAsync(Ana, 3, 23);
        await PunchAsync(Ana, 4, 14);
        await AnswerAsync(Ana, 4, 16, "Declined", "App", 3);
        await PunchAsync(Ana, 4, 23);

        anchors.Clock.Now = At(D(6), 0) + Duration.FromMinutes(10);
        (await AnchorAsync(anchors, TestDatabase.TenantA)).ShouldBe(6, "D0..D5");
        await AnswerAsync(Ana, 7, 15, "Accepted", "App", 3);
        anchors.Clock.Now = Now;
        return (new World(anchors, chains, sources, keys), acts);
    }

    /// <summary>The acts as a compromised generator reads them: the <c>entryHash</c> of the first one changed.</summary>
    private sealed class ForgedAgreements(IAgreementEvidence inner) : IAgreementEvidence
    {
        public async Task<IReadOnlyList<ChainedAgreementAct>> GetAgreementActsAsync(
            Guid employer, IReadOnlyDictionary<EmployeeId, ChainCut> chains, CancellationToken cancellationToken)
        {
            var acts = (await inner.GetAgreementActsAsync(employer, chains, cancellationToken)).ToList();
            if (acts.Count > 0)
            {
                var hash = acts[0].EntryHash.ToArray();
                hash[0] ^= 0x01;
                acts[0] = acts[0] with { EntryHash = hash };
            }

            return acts;
        }
    }
}
