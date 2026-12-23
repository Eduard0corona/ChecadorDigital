using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Jornada.Verifier.Tests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;
using static Jornada.IntegrationTests.Support.VerifierProcesses;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-045 and TST-041 of integration (BLK-F1-031 part 31b-2): the package the job of the queue <c>exports</c> stored, verified by <c>jornada-verify</c> and
/// by <c>python3 -I jornada_ledger_ref.py verify --json</c> run as processes (<see cref="VerifierProcesses"/>), which give the same report but for
/// <c>tool</c>; and thirty anchored days in which the DBA changes the hour of a punch and of its entry: the honest export refuses, a package assembled by a
/// compromised generator breaks at the worker and the <c>seq</c>, and the package written before the change still verifies.
/// </summary>
public sealed partial class EvidencePackageTests
{
    /// <summary>
    /// The exit code of an intact package today: 3 (Incomplete) while step 6 is not evaluated; part 31c-2 changes this line to
    /// <see cref="VerifyReportV1.IntactExitCode"/>.
    /// </summary>
    private const int IntactToday = VerifyReportV1.IncompleteExitCode;

    // The entry the DBA changes in TST-041: Ana's punch in of D15 (two entries a day from D0), and its hour before and after.
    private const long ChangedSeq = 31;

    [Fact]
    [Trait("TST", "TST-045")]
    [Trait("SEC", "SEC-009")]
    [Trait("RF", "RF-AUT-003")]
    public async Task SEC_009_TST_045_the_CLI_and_the_reference_verifier_run_as_processes_give_the_same_report_of_the_package_the_job_stored()
    {
        await using var world = await WorldAsync(withJob: true);
        var job = await QueueAsync(world);
        await RunJobAsync(world, job);
        var (_, _, zip) = await StoredAsync(world, job);
        var folder = Directory.CreateTempSubdirectory("jornada-verify-");
        try
        {
            // The keys as /.well-known/jwks.json publishes them, in a file: the CLI and Python read nothing else of the platform.
            var jwks = Path.Combine(folder.FullName, "jwks.json");
            await File.WriteAllBytesAsync(jwks, (await world.Keys.GetAsync(Token)).Canonicalize(), Token);

            // The intact package: steps 1 to 5 pass and step 6 is not evaluated yet (exit code 3; 0 from part 31c-2).
            var intact = Path.Combine(folder.FullName, "paquete.zip");
            await File.WriteAllBytesAsync(intact, zip, Token);
            var intactRun = await CliAsync(intact, "--json", "--jwks", jwks);
            var report = SameReport(intactRun, await PythonVerifyAsync(intact, "--jwks", jwks, "--json"));
            intactRun.Code.ShouldBe(IntactToday);
            report["firstBreak"].ShouldBeNull();
            report["chainBreak"].ShouldBeNull();
            report["package"]!["folio"]!.GetValue<string>().ShouldBe(job.ToString("D"));

            // A byte changed in datos/marcajes.csv and the package zipped again: exit code 1, and the first break names the file.
            var tampered = Path.Combine(folder.FullName, "alterado.zip");
            await File.WriteAllBytesAsync(tampered, Rezip(Entries(zip), "datos/marcajes.csv", static bytes => Flip(bytes, bytes.Length / 2)), Token);
            var cli = await CliAsync(tampered, "--json", "--jwks", jwks);
            report = SameReport(cli, await PythonVerifyAsync("--json", "--jwks", jwks, "--", tampered));
            cli.Code.ShouldBe(VerifyReportV1.MismatchExitCode);
            var first = report["firstBreak"].ShouldNotBeNull();
            (first["step"]!.GetValue<int>(), first["code"]!.GetValue<string>(), first["path"]!.GetValue<string>()).ShouldBe((1, "Sha256Mismatch", "datos/marcajes.csv"));
            report["verdict"]!.GetValue<string>().ShouldBe("Mismatch");

            // In es-MX without --json, the CLI says the same: the file and the exit code.
            var text = await CliAsync(tampered, "--jwks", jwks);
            (text.Code, text.Error).ShouldBe((VerifyReportV1.MismatchExitCode, string.Empty));
            text.Output.ShouldContain("datos/marcajes.csv");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    [Trait("TST", "TST-041")]
    [Trait("SEC", "SEC-009")]
    public async Task TST_041_the_DBA_changes_the_hour_of_a_punch_and_its_entry_after_30_anchored_days_the_honest_export_refuses_a_forged_package_breaks_at_the_worker_and_seq_and_the_earlier_one_still_verifies()
    {
        await using var world = await ThirtyDaysWorldAsync();
        var folder = Directory.CreateTempSubdirectory("jornada-verify-");
        try
        {
            // Before the change: the job stores the package of D1..D28 (its evidence is D0..D29, the thirty anchored days).
            var before = await QueueAsync(world, ThirtyDaysJob());
            await RunJobAsync(world, before);
            var (_, _, earlier) = await StoredAsync(world, before);
            var earlierPath = Path.Combine(folder.FullName, "anterior.zip");
            await File.WriteAllBytesAsync(earlierPath, earlier, Token);
            var platform = Path.Combine(folder.FullName, "jwks.json");
            await File.WriteAllBytesAsync(platform, (await world.Keys.GetAsync(Token)).Canonicalize(), Token);

            // The DBA, with a privileged connection that steps over the append-only trigger, moves Ana's punch in of D15 one hour earlier, in the entry of
            // the ledger and in the punch (the facts of datos/ are the doubles of TimeTracking: SUPUESTO 53 of the plan). The stored hash is not touched.
            var punches = world.Sources.TimeTracking.Punches[Ana];
            var index = punches.FindIndex(static punch => punch.LedgerSeq == ChangedSeq);
            var moved = punches[index].Punch.At - Duration.FromHours(1);
            await using (var connection = await world.Anchors.Database.OpenAsync(TestDatabase.TenantA))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                    UPDATE integ.LedgerEntry
                    SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2,
                        '"occurredAt":"{InstantText(punches[index].Punch.At)}"', '"occurredAt":"{InstantText(moved)}"') AS varbinary(4000))
                    WHERE TenantId = @tenant AND EmployeeId = '{Ana.Value}' AND Seq = {ChangedSeq};
                    ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                    """)).ShouldBe(1);
            }

            punches[index] = punches[index] with { Punch = punches[index].Punch with { At = moved } };

            // The honest export refuses: the evidence does not verify, so the job fails with ExportEvidenceIntegrity and stores nothing (30d-2).
            var logged = world.Anchors.Logs.Snapshot().Count;
            var refused = await QueueAsync(world, ThirtyDaysJob());
            await GenerateAsync(world, refused, lastAttempt: false);
            await FailedWithoutFilesAsync(world, refused);
            world.Anchors.Logs.Snapshot().Skip(logged).Where(static log => log.Level == LogLevel.Critical).Select(static log => log.Message).ShouldBe(
                [$"The evidence of an export does not verify (UTC day (null), seq {ChangedSeq}); the export failed with ExportEvidenceIntegrity (alert P1, RNF-026)."]);

            // A compromised generator: the same writer, but the ledger read as the database holds it now, without checks, and a test key that a JWK Set of
            // the attacker publishes. Files and signature pass; the chain recomputed from the genesis misses the leaf of D15 that the anchor proves.
            var forger = DeterministicEcdsa.PrivateKey("jornada-test-forger");
            var forgedPath = Path.Combine(folder.FullName, "falsificado.zip");
            await File.WriteAllBytesAsync(forgedPath, await ForgedPackageAsync(world, new ForgerSigner(forger)), Token);
            var forgerKeys = Path.Combine(folder.FullName, "jwks-falsificador.json");
            var (x, y) = DeterministicEcdsa.PublicKey(forger);
            await File.WriteAllBytesAsync(forgerKeys, JwksV1.Create([new JwkV1(ForgerSigner.Kid, x, y)]).Canonicalize(), Token);

            var cli = await CliAsync(forgedPath, "--json", "--jwks", forgerKeys);
            var report = SameReport(cli, await PythonVerifyAsync(forgedPath, "--json", "--jwks", forgerKeys));
            cli.Code.ShouldBe(VerifyReportV1.MismatchExitCode);
            var chainBreak = report["chainBreak"].ShouldNotBeNull();
            (chainBreak["employee"]!.GetValue<string>(), chainBreak["code"]!.GetValue<string>(), chainBreak["fromSeq"]!.GetValue<long>(), chainBreak["seq"]!.GetValue<long>())
                .ShouldBe((Ana.Value.ToString("D"), "LeafMismatch", ChangedSeq, ChangedSeq + 1), "the break lies between the last leaf that verifies (seq 30) and the leaf of D15");
            JsonNode.DeepEquals(report["firstBreak"], chainBreak).ShouldBeTrue("steps 1 and 2 pass: the first break is the one of the chains");

            // With the keys of the platform, the forged package does not even pass its signature: they do not list the kid of the attacker, so the first
            // break is the one of step 2, and step 3, which does not depend on the keys, still breaks where it did.
            var platformRun = await CliAsync(forgedPath, "--json", "--jwks", platform);
            report = SameReport(platformRun, await PythonVerifyAsync(forgedPath, "--json", "--jwks", platform));
            platformRun.Code.ShouldBe(VerifyReportV1.MismatchExitCode);
            report["package"]!["kid"]!.GetValue<string>().ShouldBe(ForgerSigner.Kid);
            JsonNode.DeepEquals(report["firstBreak"], JsonNode.Parse("""{"code":"UnknownKid","path":"manifest.jws","step":2}""")).ShouldBeTrue(
                "the keys of the platform do not list export-signing-v9: step 2 is the first that fails");
            JsonNode.DeepEquals(report["chainBreak"], chainBreak).ShouldBeTrue("the chain breaks at the same worker and seq whatever the keys");

            // The package written before the change does not depend on the database: it still verifies, with no break.
            var earlierRun = await CliAsync(earlierPath, "--json", "--jwks", platform);
            report = SameReport(earlierRun, await PythonVerifyAsync(earlierPath, "--json", "--jwks", platform));
            earlierRun.Code.ShouldBe(IntactToday);
            (report["firstBreak"], report["chainBreak"]).ShouldBe((null, null));
            ManifestV1.Parse(Entries(earlier).Content[PackageV1.ManifestPath]).Anchors.ShouldBe(new ManifestAnchorsV1(D(0), D(29)), "thirty anchored days");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // Ana alone at Monterrey, punching in at 14:00 and out at 23:00 UTC every day from D0 to D29 (seq 2n + 1 and 2n + 2 on Dn), anchored at D30 00:10;
    // with the job of the queue exports, its signer and its container. Thirty days is what TST-041 asks: one run of AnchorDailyRootsJob anchors them all.
    private async Task<World> ThirtyDaysWorldAsync()
    {
        var sources = new ExportSources(new EmployerProfile(
            Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", [new(Guid.CreateVersion7(), "Y9876543210", Monterrey, true)]));
        sources.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        sources.Add(new EmployerEmployment(Ana, Guid.CreateVersion7(), "001", new LocalDate(2020, 1, 1), null, [new(Monterrey, Mty, new LocalDate(2020, 1, 1), null)]), "Ana Torres");
        var keys = new LocalManifestKeys(Options(Kid));
        var exports = await azurite.NewContainerAsync();
        var anchors = await AnchorWorld.CreateAsync(sql, azurite, At(D(0), 0), withReporting: true, configure: services => AddJob(services, sources, keys, exports));
        var chains = new Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>> { [(TestDatabase.TenantA, Ana)] = [] };
        for (var day = 0; day < 30; day++)
        {
            List<Guid> ids = [];
            foreach (var (hour, type) in new[] { (14, PunchTypeCode.ClockIn), (23, PunchTypeCode.ClockOut) })
            {
                var at = At(D(day), hour);
                var id = Guid.CreateVersion7();
                anchors.Clock.Now = at + Duration.FromSeconds(2);
                var receipt = await AppendAsync(anchors, TestDatabase.TenantA, Ana, Employer, id, PunchBody(type, at, Mty));
                chains[(TestDatabase.TenantA, Ana)].Add(receipt);
                var punch = ExportFacts.Punch(Employer, Monterrey, at, Mty, Mty, type, seq: receipt.Seq);
                sources.TimeTracking.Add(Ana, punch with { Punch = punch.Punch with { PunchId = id } });
                ids.Add(id);
            }

            sources.Attendance.Add(Ana, ExportFacts.Workday(L(day), Employer, Monterrey, Mty, At(D(day), 14), At(D(day), 23), ids));
        }

        chains[(TestDatabase.TenantA, Ana)][(int)ChangedSeq - 1].Seq.ShouldBe(ChangedSeq);
        anchors.Clock.Now = At(D(30), 0) + Duration.FromMinutes(10);
        (await AnchorAsync(anchors, TestDatabase.TenantA)).ShouldBe(30, "D0..D29 in one run");
        anchors.Clock.Now = At(D(30), 12);
        return new World(anchors, chains, sources, keys, exports);
    }

    // The export of D1..D28 at Monterrey; QueueAsync gives it an id of its own.
    private static Modules.Reporting.Persistence.ExportJob ThirtyDaysJob() => GoldenJob(41, Employer, Monterrey, 1, 28);

    // The package of D1..D28 as a compromised generator writes it: the writer of the platform over the doubles of datos/, with the ledger read straight from
    // the database (UncheckedEvidence) and signed by the signer it holds.
    private static async Task<byte[]> ForgedPackageAsync(World world, IManifestSigner signer)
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
            signer,
            services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<IClock>());
        var job = ThirtyDaysJob();
        job.Id = Guid.CreateVersion7();
        using var output = new MemoryStream();
        await writer.WriteAsync(Request(job), output, Token);
        return output.ToArray();
    }

    /// <summary>The evidence of Integrity, but the lines of the ledger are read as the database holds them, without recomputing a hash (a compromised generator).</summary>
    private sealed class UncheckedEvidence(IIntegrityEvidence inner, TestDatabase database) : IIntegrityEvidence
    {
        public Task<IReadOnlyList<ChainEvidence>> GetChainsAsync(EvidenceDays days, IReadOnlyCollection<ChainEvidenceRequest> chains, CancellationToken cancellationToken) =>
            inner.GetChainsAsync(days, chains, cancellationToken);

        public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadLedgerAsync(ChainEvidence chain, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await using var connection = await database.OpenAsync(TestDatabase.TenantA);
            foreach (var segment in chain.Segments)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT CanonicalBytes FROM integ.LedgerEntry
                    WHERE TenantId = @tenant AND EmployeeId = @employee AND Seq BETWEEN @from AND @to
                    ORDER BY Seq;
                    """;
                command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
                command.Parameters.AddWithValue("@employee", chain.Employee.Value);
                command.Parameters.AddWithValue("@from", segment.FromSeq);
                command.Parameters.AddWithValue("@to", segment.ToSeq);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    yield return (byte[])reader[0];
                }
            }
        }

        public IAsyncEnumerable<EvidenceProof> ReadProofsAsync(IReadOnlyCollection<ChainEvidence> chains, CancellationToken cancellationToken) =>
            inner.ReadProofsAsync(chains, cancellationToken);

        public Task<EvidenceAnchors?> GetAnchorsAsync(EvidenceDays days, IReadOnlyCollection<ChainEvidence> chains, CancellationToken cancellationToken) =>
            inner.GetAnchorsAsync(days, chains, cancellationToken);
    }

    /// <summary>The key a compromised generator signs with: a test key (RFC 6979), never one of the platform.</summary>
    private sealed class ForgerSigner(BigInteger key) : IManifestSigner
    {
        public const string Kid = "export-signing-v9";

        public Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken) =>
            Task.FromResult(new ManifestSignatureV1(Kid, DeterministicEcdsa.Sign(key, ManifestSignatureV1.SigningInput(Kid, manifest.Span))));
    }
}
