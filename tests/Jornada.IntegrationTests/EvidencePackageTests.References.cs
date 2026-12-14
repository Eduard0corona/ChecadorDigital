using System.IO.Compression;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The references of the rows of <c>datos/</c> to the chain (<c>punch.entryHash</c>, <c>workday.entryHashes</c>; 04 REP-028, BLK-F1-031 part 31c-1), with
/// a template that asks for them: each one is the hash the entry stores, read in the snapshot of the package, and the package carries the whole UTC day of
/// each one, the days outside the period included, so the verifier alone recomputes it from <c>ledger/</c>.
/// </summary>
/// <remarks>
/// The world of these tests (D<i>n</i> is 2027-03-01 plus <i>n</i> days, tenant A, Monterrey, the export of D2 to D4 whose evidence covers D1 to D5):
/// <list type="bullet">
/// <item>Ana: D0 [1, 2], D1 [3, 4], D3 [5, 6], D4 [7, 8], a punch of D6 [9], and the start of a break of her workday of D4 captured offline at 18:00 UTC
/// and synchronized on D8 [10];</item>
/// <item>Beto: D0 [1], the start of his workday of D4 [2] and its end, captured offline at 23:30 UTC and synchronized on D6 [3];</item>
/// <item>anchored at D9 00:10, from D0 to D8 in one run.</item>
/// </list>
/// </remarks>
public sealed partial class EvidencePackageTests
{
    private static readonly AuthorityExportTemplate ReferencesTemplate = new(TemplateId, "STPS-JORNADAS", 1, ExportSources.EveryFieldWithReferences);

    [Fact]
    [Trait("SEC", "SEC-009")]
    [Trait("RF", "RF-AUT-002")]
    public async Task With_the_references_each_row_names_the_stored_entryHash_and_the_package_carries_each_entry_even_outside_the_period()
    {
        await using var world = await ReferencesWorldAsync();
        var (_, zip) = await WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), world.Keys, template: ReferencesTemplate);

        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        var manifest = package.Manifest;

        // Ana's seq 10 is of a workday of the period but recorded on D8: the whole UTC day of D8 is a segment of its own, from the leaf of D6. Beto's seq 3,
        // recorded on D6, joins his D4: one segment from the leaf of D0. Their cuts are those entries.
        manifest.Ledger.Select(static chain => (chain.Employee, chain.Segments.Count)).ShouldBe([(Ana.Value, 2), (Beto.Value, 1)]);
        manifest.Ledger[0].Segments.ShouldBe([new ManifestSegmentV1(3, 8, D(0)), new ManifestSegmentV1(10, 10, D(6))]);
        manifest.Ledger[1].Segments.ShouldBe([new ManifestSegmentV1(2, 3, D(0))]);
        manifest.Cutoff.Chains.Select(static chain => (chain.Employee, chain.Seq)).ShouldBe([(Ana.Value, 10L), (Beto.Value, 3L)]);
        package.Proven.Keys.ShouldContain((D(6), Ana.Value), "the proof of the base day of the segment of D8");
        package.Proven.Keys.ShouldContain((D(8), Ana.Value), "the proof of the day of the entry outside the period");
        package.Proven.Keys.ShouldContain((D(6), Beto.Value), "the proof of the day of the end of his workday");
        manifest.Anchors.ShouldBe(new ManifestAnchorsV1(D(0), D(8)));

        // Each hash of datos/ is the one the entry stores (the receipt of its append) and the one the verifier recomputes from ledger/.
        var recomputed = Recomputed(package);
        string Stored(EmployeeId employee, long seq)
        {
            var hash = world.Chains[(TestDatabase.TenantA, employee)][(int)seq - 1].EntryHash.ToArray();
            recomputed[(employee.Value, seq)].ShouldBe(hash, $"seq {seq}");
            return Convert.ToHexStringLower(hash);
        }

        Csv.Read(package.Content["datos/marcajes.csv"]).Select(static row => (row["employee.number"], row["punch.folio"], row["punch.entryHash"])).ShouldBe(
        [
            ("001", "J-00005-00000", Stored(Ana, 5)),
            ("001", "J-00006-00000", Stored(Ana, 6)),
            ("001", "J-00007-00000", Stored(Ana, 7)),
            ("001", "J-00010-00000", Stored(Ana, 10)),
            ("001", "J-00008-00000", Stored(Ana, 8)),
            ("002", "J-00002-00000", Stored(Beto, 2)),
            ("002", "J-00003-00000", Stored(Beto, 3)),
        ]);

        // A workday names every punch the calculation put in it, in ascending seq (Ana's D4 lists the break between the in and the out), joined with |.
        Csv.Read(package.Content["datos/jornadas.csv"]).Select(static row => (row["employee.number"], row["workday.date"], row["workday.entryHashes"])).ShouldBe(
        [
            ("001", "2027-03-04", $"{Stored(Ana, 5)}|{Stored(Ana, 6)}"),
            ("001", "2027-03-05", $"{Stored(Ana, 7)}|{Stored(Ana, 8)}|{Stored(Ana, 10)}"),
            ("002", "2027-03-05", $"{Stored(Beto, 2)}|{Stored(Beto, 3)}"),
        ]);
    }

    [Fact]
    [Trait("RF", "RF-AUT-006")]
    public async Task Without_the_references_the_package_of_the_same_world_carries_no_entry_outside_the_period()
    {
        await using var world = await ReferencesWorldAsync();
        var (_, zip) = await WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), world.Keys);

        // SUPUESTO 12 and 58 of the BLK-F1-031 note: a template that does not name them writes the columns it had, and the package carries the days of the
        // period with their margin only: Beto's D6 and Ana's D8 are not in it.
        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        Csv.Read(package.Content["datos/marcajes.csv"])[0].ContainsKey(ExportVocabulary.PunchEntryHash).ShouldBeFalse();
        Csv.Read(package.Content["datos/jornadas.csv"])[0].ContainsKey(ExportVocabulary.WorkdayEntryHashes).ShouldBeFalse();
        package.Manifest.Ledger.Select(static chain => chain.Employee).ShouldBe([Ana.Value, Beto.Value]);
        package.Manifest.Ledger[0].Segments.Select(static segment => (segment.FromSeq, segment.ToSeq)).ShouldBe([(3L, 8L)]);
        package.Manifest.Ledger[1].Segments.Select(static segment => (segment.FromSeq, segment.ToSeq)).ShouldBe([(2L, 2L)]);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task When_the_DBA_changes_the_bytes_of_a_referenced_entry_the_honest_package_is_refused_and_one_written_without_checks_breaks_at_it()
    {
        await using var world = await ReferencesWorldAsync();
        var job = Job(TestDatabase.TenantA);
        var late = world.Chains[(TestDatabase.TenantA, Ana)][9];

        // The DBA moves the start of Ana's break one hour in the bytes of her entry 10, after it was anchored, without touching its stored hash.
        await using (var connection = await world.Anchors.Database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, 'T18:00:00Z"', 'T17:00:00Z"') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = '{Ana.Value}' AND Seq = 10;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """)).ShouldBe(1);
        }

        // The honest package: the generator wrote the stored hash in datos/, and the read of the ledger, which compares it with the bytes, refuses.
        using (var output = new MemoryStream())
        {
            var refused = await Should.ThrowAsync<EvidenceIntegrityException>(() => WriteAsync(
                world, TestDatabase.TenantA, job, world.Keys, output, template: ReferencesTemplate));
            (refused.Employee, refused.Seq).ShouldBe((Ana, 10L));
            NotAZip(output.ToArray());
        }

        // Written anyway by a writer without the checks (the ledger read as the database holds it now, UncheckedEvidence): datos/ names the stored hash
        // (SUPUESTO 61), which the line of ledger/ no longer gives, and step 3 of jornada-verify breaks at that entry, the leaf of D8 the anchor proves.
        var forged = await ForgedReferencesPackageAsync(world, job);
        var package = Entries(forged);
        var row = Csv.Read(package.Content["datos/marcajes.csv"]).Single(static row => row["punch.folio"] == "J-00010-00000");
        row["punch.entryHash"].ShouldBe(Convert.ToHexStringLower(late.EntryHash.Span));
        using var archive = new ZipArchive(new MemoryStream(forged, writable: false), ZipArchiveMode.Read);
        var entries = archive.Entries.Where(static entry => !entry.FullName.EndsWith('/')).ToList();
        var report = PackageVerifierV1.Verify(
            new PackageSource([.. entries.Select(static entry => entry.FullName)], index => entries[index].Open()), await PublishedAsync(world.Keys));
        report.Verdict.ShouldBe(VerifyVerdict.Mismatch);
        var chainBreak = report.ChainBreak.ShouldNotBeNull();
        (chainBreak.Step, chainBreak.Finding.Employee, chainBreak.Finding.Code, chainBreak.Finding.FromSeq, chainBreak.Finding.Seq)
            .ShouldBe((VerifyStep.Chains, (Guid?)Ana.Value, VerifyFindingCode.LeafMismatch, (long?)10, (long?)10));
        report.FirstBreak.ShouldBe(chainBreak, "steps 1 and 2 pass: the files and the signature are those the writer made");
    }

    // The world of the remarks of this file, with the job of the class and the template of the references.
    private async Task<World> ReferencesWorldAsync()
    {
        var sources = new ExportSources(new EmployerProfile(
            Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", [new(Guid.CreateVersion7(), "Y9876543210", Monterrey, true)]));
        sources.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        foreach (var (employee, number, name) in new[] { (Ana, "001", "Ana Torres"), (Beto, "002", "Beto Ruiz") })
        {
            sources.Add(
                new EmployerEmployment(employee, Guid.CreateVersion7(), number, new LocalDate(2020, 1, 1), null, [new(Monterrey, Mty, new LocalDate(2020, 1, 1), null)]),
                name);
        }

        var keys = new LocalManifestKeys(Options(Kid));
        var anchors = await AnchorWorld.CreateAsync(sql, azurite, At(D(0), 0));
        var chains = new Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>> { [(TestDatabase.TenantA, Ana)] = [], [(TestDatabase.TenantA, Beto)] = [] };
        Dictionary<(EmployeeId, long), PunchForExport> punches = [];

        // Each entry when the server received it, with the instant it occurred: only the offline ones occurred before.
        foreach (var (employee, day, hour, occurred, type) in new (EmployeeId, int, int, Instant?, PunchTypeCode)[]
        {
            (Ana, 0, 14, null, PunchTypeCode.ClockIn), (Beto, 0, 15, null, PunchTypeCode.ClockIn), (Ana, 0, 23, null, PunchTypeCode.ClockOut),
            (Ana, 1, 14, null, PunchTypeCode.ClockIn), (Ana, 1, 23, null, PunchTypeCode.ClockOut),
            (Ana, 3, 14, null, PunchTypeCode.ClockIn), (Ana, 3, 23, null, PunchTypeCode.ClockOut),
            (Ana, 4, 14, null, PunchTypeCode.ClockIn), (Beto, 4, 15, null, PunchTypeCode.ClockIn), (Ana, 4, 23, null, PunchTypeCode.ClockOut),
            (Ana, 6, 14, null, PunchTypeCode.ClockIn),
            (Beto, 6, 15, At(D(4), 23) + Duration.FromMinutes(30), PunchTypeCode.ClockOut),
            (Ana, 8, 14, At(D(4), 18), PunchTypeCode.BreakStart),
        })
        {
            var received = At(D(day), hour);
            var at = occurred ?? received;
            anchors.Clock.Now = received;
            var receipt = await AppendAsync(anchors, TestDatabase.TenantA, employee, Employer, Guid.CreateVersion7(), new JsonObject
            {
                ["punchType"] = type.ToString(),
                ["occurredAt"] = NodaTime.Text.InstantPattern.General.Format(at),
                ["offline"] = occurred is not null,
            });
            var list = chains[(TestDatabase.TenantA, employee)];
            receipt.Seq.ShouldBe(list.Count + 1);
            list.Add(receipt);
            var punch = ExportFacts.Punch(Employer, Monterrey, at, Mty, Mty, type, seq: receipt.Seq);
            punches[(employee, receipt.Seq)] = punch with { CapturedOffline = occurred is not null };
        }

        // The doubles of datos/: the punches and workdays of the period. Ana's D4 lists her punches in the order of time (the break between the two).
        foreach (var (employee, day, seqs) in new (EmployeeId, int, long[])[] { (Ana, 3, [5, 6]), (Ana, 4, [7, 10, 8]), (Beto, 4, [2, 3]) })
        {
            List<PunchForExport> workday = [.. seqs.Select(seq => punches[(employee, seq)])];
            workday.ForEach(punch => sources.TimeTracking.Add(employee, punch));
            sources.Attendance.Add(employee, ExportFacts.Workday(
                L(day), Employer, Monterrey, Mty, workday[0].Punch.At, workday[^1].Punch.At, [.. workday.Select(static punch => punch.Punch.PunchId)]));
        }

        anchors.Clock.Now = At(D(9), 0) + Duration.FromMinutes(10);
        (await AnchorAsync(anchors, TestDatabase.TenantA)).ShouldBe(9, "D0..D8 in one run");
        anchors.Clock.Now = At(D(9), 6) + Duration.FromTicks(1_234_567);
        return new World(anchors, chains, sources, keys);
    }

    // The package of the references written by a compromised generator: the writer of the platform with the ledger read as the database holds it now.
    private static async Task<byte[]> ForgedReferencesPackageAsync(World world, Modules.Reporting.Persistence.ExportJob job)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var ledger = services.GetRequiredService<IIntegrityLedger>();
        var writer = new EvidencePackageWriter(
            new AuthorityExportGenerator(world.Sources.Organization, world.Sources.Attendance, world.Sources.TimeTracking, ledger),
            world.Sources.Corrections,
            ledger,
            services.GetRequiredService<IAgreementEvidence>(),
            new UncheckedEvidence(services.GetRequiredService<IIntegrityEvidence>(), world.Anchors.Database),
            services.GetRequiredService<ISnapshotReader>(),
            world.Keys,
            services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<IClock>());
        using var output = new MemoryStream();
        await writer.WriteAsync(Request(job, ReferencesTemplate), output, Token);
        return output.ToArray();
    }

    // The entryHash of each line of ledger/, recomputed from the leaf of the base proof of its segment (or the genesis), by worker and seq.
    private static Dictionary<(Guid Employee, long Seq), byte[]> Recomputed(VerifiedPackage package)
    {
        Dictionary<(Guid Employee, long Seq), byte[]> hashes = [];
        foreach (var chain in package.Manifest.Ledger)
        {
            var lines = PackageV1.ParseLedgerLines(package.Content[PackageV1.LedgerPath(chain.Employee)]);
            var next = 0;
            foreach (var segment in chain.Segments)
            {
                var previous = segment.BaseDate is { } baseDate
                    ? package.Proven[(baseDate, chain.Employee)].Leaf.EntryHash.ToArray()
                    : LedgerV1.Genesis(package.Manifest.Tenant, chain.Employee);
                for (var seq = segment.FromSeq; seq <= segment.ToSeq; seq++)
                {
                    previous = LedgerV1.EntryHash(previous, lines[next++].Span);
                    hashes[(chain.Employee, seq)] = previous;
                }
            }
        }

        return hashes;
    }
}
