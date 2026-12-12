using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Exports;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Jornada.Verifier.Tests;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The golden packages of <c>vectors/verify-v1/packages</c> (BLK-F1-031 part 31b-2): what the real writer (<see cref="EvidencePackageWriter"/>) writes over
/// SQL Server and Azurite with fixed ids, a fixed clock and the deterministic signature of the test key v1 (<c>DeterministicEcdsa</c>, linked from
/// <c>Jornada.Verifier.Tests</c>). <c>JORNADA_WRITE_VECTORS=1</c> writes them; any other run writes them again in memory and compares their entries (paths
/// and bytes, read with <see cref="PackageSource.FromZip"/>) with the committed ZIPs, not the bytes of the ZIPs, which depend on zlib. The cases of
/// <c>packages.json</c> (<c>PackageCaseVectors</c> of <c>Jornada.Verifier.Tests</c>, and <c>check-vectors</c> in Python) read only the committed ZIPs.
/// </summary>
/// <remarks>
/// The golden world (tenant A; D<i>n</i> is 2027-03-01 plus <i>n</i> days; hours in UTC; anchored at D6 00:10, D0 to D5; the cut at D8 18:00):
/// <list type="bullet">
/// <item>Comercial del Norte (Monterrey): Ana, D0 [1, 2], D1 [3, 4], D3 [5, 6], D4 [7, 8], D6 [9, 10], D7 [11, 12], D8 [13]; Beto, D4 [1, 2], D5 [3, 4],
/// D6 [5];</item>
/// <item>Servicios del Centro (Mexico City): Dora, D3 [1, 2], D4 [3, 4]; Elsa, D4 [1] still under Comercial del Norte and [2] under Servicios del
/// Centro, which hires her that day.</item>
/// </list>
/// The packages: <c>tramos</c> (Comercial del Norte, D3 to D4, with a correction of Ana that references her seq 1: two segments, one from the genesis and
/// one from the leaf of D1); <c>sin-prueba</c> (Comercial del Norte, D5 to D6: D6 and D7 without an anchor, Ana's segment ending before the cut after its
/// last proof and Beto's ending at the cut); <c>segunda-razon-social</c> (Servicios del Centro, D3 to D4: the anchors carry both employers and the proof
/// of Elsa's D4 is under the second one).
/// </remarks>
public sealed partial class EvidencePackageTests
{
    /// <summary>The folder of the golden packages, under <c>tests/Jornada.Verifier.Tests/vectors/verify-v1</c>.</summary>
    internal const string GoldenFolder = "packages";

    private const string WriteVariable = "JORNADA_WRITE_VECTORS";

    private const string CdmxZone = "America/Mexico_City";

    private static readonly Guid SecondEmployer = Guid.Parse("0199e000-0000-7000-8000-0000000000e2");

    private static readonly Guid Centro = Guid.Parse("0199e000-0000-7000-8000-0000000005a2");

    private static readonly EmployeeId Dora = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a004"));

    private static readonly EmployeeId Elsa = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a005"));

    private static readonly BigInteger GoldenKey = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v1");

    [Fact]
    [Trait("TST", "TST-045")]
    public async Task TST_045_the_golden_packages_of_verify_v1_are_what_the_real_writer_writes_and_the_reader_of_ZIP_reads_them()
    {
        var written = await GoldenPackagesAsync();
        var folder = Path.Combine(RepoRoot(), "tests", "Jornada.Verifier.Tests", "vectors", "verify-v1", GoldenFolder);
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(WriteVariable)))
        {
            Directory.CreateDirectory(folder);
            foreach (var (name, zip) in written)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, name + ".zip"), zip, Token);
            }
        }

        Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .ShouldBe(written.Select(static package => package.Name + ".zip").Order(StringComparer.Ordinal), "the folder holds the golden packages and nothing else");
        foreach (var (name, zip) in written)
        {
            // The ZIP of the writer is one the reader of ADR-IMP-012 point 14 reads, and its entries are the committed ones, byte for byte.
            var fresh = ReadZip(zip);
            var committed = ReadZip(await File.ReadAllBytesAsync(Path.Combine(folder, name + ".zip"), Token));
            var regenerate = $"{name}.zip is not what the writer writes today: regenerate it with {WriteVariable}=1 (this test), then packages.json (Jornada.Verifier.Tests).";
            fresh.Select(static entry => entry.Path).ShouldBe(committed.Select(static entry => entry.Path), regenerate);
            foreach (var ((path, content), (_, stored)) in fresh.Zip(committed))
            {
                Convert.ToHexString(content).ShouldBe(Convert.ToHexString(stored), $"{path}: {regenerate}");
            }

            // jornada-verify finds nothing in steps 1 to 5 (exit code 3 until step 6, part 31c-2), and the second witness agrees.
            var report = PackageVerifierV1.Verify(PackageSource.FromZip(new MemoryStream(zip, writable: false)), GoldenJwks());
            (report.Verdict, report.FirstBreak, report.ChainBreak).ShouldBe((VerifyVerdict.Incomplete, null, null), name);
            report.Steps.Take(5).ShouldAllBe(static step => step.Status == VerifyStatus.Passed, name);
            VerifyWithTheVerifierAlone(zip, GoldenJwks());
        }

        // What each package is for.
        Segments(Manifest(written, "tramos")).ShouldBe(
        [
            (Ana.Value, new ManifestSegmentV1(1, 2, null)), (Ana.Value, new ManifestSegmentV1(5, 8, D(1))), (Beto.Value, new ManifestSegmentV1(1, 4, null)),
        ]);
        var withoutProof = Manifest(written, "sin-prueba");
        Segments(withoutProof).ShouldBe([(Ana.Value, new ManifestSegmentV1(7, 12, D(3))), (Beto.Value, new ManifestSegmentV1(1, 5, null))]);
        withoutProof.Cutoff.Chains.Select(static chain => (chain.Employee, chain.Seq)).ShouldBe([(Ana.Value, 13L), (Beto.Value, 5L)]);
        withoutProof.Anchors.ShouldBe(new ManifestAnchorsV1(D(3), D(5)), "D6 and D7 have no anchor yet");
        var second = Manifest(written, "segunda-razon-social");
        second.Employer.Rfc.ShouldBe("SCE020202CD3");
        Segments(second).ShouldBe([(Dora.Value, new ManifestSegmentV1(1, 4, null)), (Elsa.Value, new ManifestSegmentV1(1, 2, null))]);
        second.Anchors.ShouldBe(new ManifestAnchorsV1(D(2), D(5)));
        var proof = ProofV1.Parse(Entry(written, "segunda-razon-social", $"pruebas/2027-03-05/{Elsa.Value:D}.json"));
        (proof.Leaf.Seq, proof.Employer).ShouldBe((2L, SecondEmployer), "the leaf of the day is the entry of the greater seq, under its employer");
    }

    /// <summary>The golden packages, by name, written by the real writer over the golden world.</summary>
    private async Task<List<(string Name, byte[] Zip)>> GoldenPackagesAsync()
    {
        var (world, second) = await GoldenWorldAsync();
        await using (world)
        {
            var signer = new GoldenSigner();
            var tenant = TestDatabase.TenantA;
            return
            [
                ("tramos", (await WriteAsync(world, tenant, GoldenJob(1, Employer, Monterrey, 3, 4), signer)).Zip),
                ("sin-prueba", (await WriteAsync(world, tenant, GoldenJob(2, Employer, Monterrey, 5, 6), signer)).Zip),
                ("segunda-razon-social", (await WriteAsync(world with { Sources = second }, tenant, GoldenJob(3, SecondEmployer, Centro, 3, 4), signer)).Zip),
            ];
        }
    }

    // The golden world of the remarks: the facts of datos/ in the doubles of each employer, every id fixed, and the chains in a database of their own.
    private async Task<(World World, ExportSources Second)> GoldenWorldAsync()
    {
        var first = new ExportSources(new EmployerProfile(
            Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", [new(Fixed(0x6a1), "Y9876543210", Monterrey, true)]));
        first.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        var second = new ExportSources(new EmployerProfile(
            SecondEmployer, "Servicios del Centro, S.A. de C.V.", "SCE020202CD3", [new(Fixed(0x6a2), "Y1234567890", Centro, true)]));
        second.Organization.Labels[Centro] = new WorkSiteLabel(Centro, "CDMX", "Oficina Centro");
        foreach (var (sources, employee, number, name, site, zone, since) in new[]
        {
            (first, Ana, "001", "Ana Torres", Monterrey, Mty, new LocalDate(2020, 1, 1)),
            (first, Beto, "002", "Beto Ruiz", Monterrey, Mty, new LocalDate(2020, 1, 1)),
            (second, Dora, "101", "Dora Vega", Centro, CdmxZone, new LocalDate(2020, 1, 1)),
            (second, Elsa, "102", "Elsa Mora", Centro, CdmxZone, L(4)),
        })
        {
            sources.Add(new EmployerEmployment(employee, Fixed(0x700 + int.Parse(number, System.Globalization.CultureInfo.InvariantCulture)), number, since, null, [new(site, zone, since, null)]), name);
        }

        var anchors = await AnchorWorld.CreateAsync(sql, azurite, At(D(0), 0));
        var chains = new Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>>();
        var tenant = TestDatabase.TenantA;
        var recorded = new List<(int Day, EmployeeId Employee, bool Second, PunchForExport Punch)>();
        var index = 0;
        foreach (var (day, hour, employee, underSecond, type) in GoldenEntries())
        {
            if (day == 6 && anchors.Clock.Now < At(D(6), 0))
            {
                anchors.Clock.Now = At(D(6), 0) + Duration.FromMinutes(10);
                (await AnchorAsync(anchors, tenant)).ShouldBe(6, "D0..D5");
            }

            var employer = underSecond ? SecondEmployer : Employer;
            var (site, zone) = underSecond ? (Centro, CdmxZone) : (Monterrey, Mty);
            var at = At(D(day), hour);
            var source = Fixed(0xf00000 + ++index);
            anchors.Clock.Now = at + Duration.FromSeconds(2);
            var receipt = await AppendAsync(anchors, tenant, employee, employer, source, PunchBody(type, at, zone));
            if (!chains.TryGetValue((tenant, employee), out var list))
            {
                chains[(tenant, employee)] = list = [];
            }

            receipt.Seq.ShouldBe(list.Count + 1);
            list.Add(receipt);
            var punch = ExportFacts.Punch(employer, site, at, zone, zone, type, seq: receipt.Seq);
            recorded.Add((day, employee, underSecond, punch with { Punch = punch.Punch with { PunchId = source }, Folio = $"J-{index:00000}-00000" }));
        }

        // The punches and the workdays of each worker in the doubles of the employer each punch was recorded under (Elsa's first one is of the first).
        foreach (var group in recorded.GroupBy(static punch => (punch.Day, punch.Employee, punch.Second)))
        {
            var sources = group.Key.Second ? second : first;
            var punches = group.Select(static punch => punch.Punch).ToList();
            if (!sources.Organization.Employments.Any(employment => employment.Employee == group.Key.Employee))
            {
                continue;
            }

            punches.ForEach(punch => sources.TimeTracking.Add(group.Key.Employee, punch));
            sources.Attendance.Add(group.Key.Employee, ExportFacts.Workday(
                L(group.Key.Day),
                punches[0].EmployerId,
                punches[0].WorkSiteId,
                punches[0].ReferenceTimeZone,
                punches[0].Punch.At,
                punches.Count > 1 ? punches[^1].Punch.At : null,
                [.. punches.Select(static punch => punch.Punch.PunchId)]));
        }

        first.Corrections.Corrections.Add(GoldenCorrection(recorded.Single(static punch => punch.Employee == Ana && punch.Punch.LedgerSeq == 5).Punch));
        anchors.Clock.Now = Now;
        return (new World(anchors, chains, first, new LocalManifestKeys(Options(Kid))), second);
    }

    // The entries of the golden world in the order they are recorded: day, UTC hour, worker, whether under Servicios del Centro, and type.
    private static IEnumerable<(int Day, int Hour, EmployeeId Employee, bool Second, PunchTypeCode Type)> GoldenEntries()
    {
        const PunchTypeCode In = PunchTypeCode.ClockIn;
        const PunchTypeCode Out = PunchTypeCode.ClockOut;
        return
        [
            (0, 14, Ana, false, In), (0, 23, Ana, false, Out),
            (1, 14, Ana, false, In), (1, 23, Ana, false, Out),
            (3, 14, Ana, false, In), (3, 15, Dora, true, In), (3, 22, Dora, true, Out), (3, 23, Ana, false, Out),
            (4, 13, Beto, false, In), (4, 14, Ana, false, In), (4, 15, Dora, true, In), (4, 16, Elsa, false, In), (4, 20, Elsa, true, Out),
            (4, 21, Beto, false, Out), (4, 22, Dora, true, Out), (4, 23, Ana, false, Out),
            (5, 14, Beto, false, In), (5, 22, Beto, false, Out),
            (6, 14, Ana, false, In), (6, 15, Beto, false, In), (6, 23, Ana, false, Out),
            (7, 14, Ana, false, In), (7, 23, Ana, false, Out),
            (8, 14, Ana, false, In),
        ];
    }

    // The body of a PunchRecorded with the fields of PunchLedger.PunchRecordedBody that the tests read: its type, when it occurred and was received, and
    // its zones (SUPUESTO 52 of the plan: the real body has more fields; no step of the verifier reads the body yet).
    private static JsonObject PunchBody(PunchTypeCode type, Instant at, string zone) => new()
    {
        ["punchType"] = type.ToString(),
        ["channel"] = "Web",
        ["occurredAt"] = InstantText(at),
        ["receivedAt"] = InstantText(at + Duration.FromSeconds(2)),
        ["offline"] = false,
        ["referenceTz"] = zone,
        ["captureTz"] = zone,
    };

    private static string InstantText(Instant instant) => NodaTime.Text.InstantPattern.ExtendedIso.Format(instant);

    // A correction of Ana's D3 rejected, as the tests of part 30e build it, with every id fixed: its events reference her seq 1 (D0) and 6, so the
    // package carries the whole UTC day of D0 as a segment of its own.
    private static CorrectionForExport GoldenCorrection(PunchForExport target)
    {
        var at = target.Punch.At;
        var hr = UserId.From(Fixed(0xb002));
        return new CorrectionForExport(
            Fixed(0xc001), Ana, L(3), "ChangeTime", "Hr", CorrectionStatusCode.Rejected, null, "ForgotToPunch", "cmVhc29u",
            new NoteTextForExport("Olvidé registrar mi entrada"), hr, at, null, null,
            null, at - Duration.FromMinutes(15), null,
            new CorrectionPunchForExport(
                target.Punch.PunchId, target.Folio, Employer, Monterrey, Mty, target.LedgerSeq, PunchTypeCode.ClockIn, at, PunchTypeCode.ClockIn, at,
                PunchStatusCode.Valid, L(3)),
            null, null,
            [
                new CorrectionEventForExport(Fixed(0xc101), "Proposed", null, "PendingEmployee", "Proposer", hr, null, at, 1, "c2hh", null, null, null),
                new CorrectionEventForExport(Fixed(0xc102), "Rejected", null, "Rejected", "Proposer", hr, null, at, 6, "c2hh", null, null, null),
            ]);
    }

    // An export of the golden world, as RequestAuthorityExportHandler writes it (part 29e-1), with an id of its own.
    private static ExportJob GoldenJob(int number, Guid employer, Guid site, int from, int to)
    {
        var request = new AuthorityExportRequest(employer, [site], [], L(from), L(to), ExportReasonCode.Inspection, $"Orden {number}/2027", false, false, null);
        var requestedAt = new DateTime(2027, 3, 9, 17, 59, 0, DateTimeKind.Utc);
        return new ExportJob
        {
            Id = Fixed(0xe0d00 + number),
            Kind = nameof(ExportKind.Authority),
            Status = nameof(ExportJobStatus.Running),
            FiltersJson = RequestAuthorityExportHandler.Filters(request).ToJsonString(),
            TemplateId = TemplateId,
            ReasonCode = nameof(ExportReasonCode.Inspection),
            Reference = $"Orden {number}/2027",
            IncludeSensitive = false,
            RequestedByUserId = Requester,
            RequestedAtUtc = requestedAt,
            ExpiresAtUtc = requestedAt.AddDays(7),
            CreatedAtUtc = requestedAt,
            CreatedByUserId = Requester,
        };
    }

    /// <summary>The published keys of <c>verify-v1</c> (<c>jwks.published</c>): the test keys v1 and v2.</summary>
    private static JwksV1 GoldenJwks() => JwksV1.Create(
    [
        new JwkV1(Kid, DeterministicEcdsa.PublicKey(GoldenKey).X, DeterministicEcdsa.PublicKey(GoldenKey).Y),
        new JwkV1(
            "export-signing-v2",
            DeterministicEcdsa.PublicKey(DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v2")).X,
            DeterministicEcdsa.PublicKey(DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v2")).Y),
    ]);

    private static Guid Fixed(int number) => Guid.Parse($"0199e000-0000-7000-8000-{number:x12}");

    private static List<(string Path, byte[] Content)> ReadZip(byte[] zip)
    {
        var source = PackageSource.FromZip(new MemoryStream(zip, writable: false));
        var entries = new List<(string Path, byte[] Content)>();
        for (var index = 0; index < source.Paths.Count; index++)
        {
            using var stream = source.Open(index).ShouldNotBeNull();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            entries.Add((source.Paths[index], copy.ToArray()));
        }

        return entries;
    }

    private static byte[] Entry(List<(string Name, byte[] Zip)> packages, string name, string path) =>
        ReadZip(packages.Single(package => package.Name == name).Zip).Single(entry => entry.Path == path).Content;

    private static List<(Guid Employee, ManifestSegmentV1 Segment)> Segments(ManifestV1 manifest) =>
        [.. manifest.Ledger.SelectMany(static chain => chain.Segments.Select(segment => (chain.Employee, segment)))];

    private static ManifestV1 Manifest(List<(string Name, byte[] Zip)> packages, string name) => ManifestV1.Parse(Entry(packages, name, PackageV1.ManifestPath));

    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
    }

    /// <summary>The signer of the golden packages: ECDSA P-256 with the nonce of RFC 6979 and the test key v1, so the same manifest gives the same bytes.</summary>
    private sealed class GoldenSigner : IManifestSigner
    {
        public Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken) =>
            Task.FromResult(new ManifestSignatureV1(Kid, DeterministicEcdsa.Sign(GoldenKey, ManifestSignatureV1.SigningInput(Kid, manifest.Span))));
    }
}
