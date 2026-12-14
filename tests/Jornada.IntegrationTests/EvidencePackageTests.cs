using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Azure.Storage.Blobs;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The evidence package of an authority export (<see cref="EvidencePackageWriter"/>, BLK-F1-030 part 30d-1) on real SQL Server 2022 and a real Blob
/// service (Azurite): the chains of the workers are real (Integrity, anchored by <c>AnchorDailyRootsJob</c>), the facts of the files of <c>datos/</c> are
/// the doubles of the contracts (part 29f), and the manifest is signed by <see cref="LocalManifestKeys"/>. Every package is checked with
/// <c>Jornada.Verifier</c> alone, from the bytes of the ZIP, as a third party checks it: the manifest is canonical, each file has the SHA-256 it declares,
/// the signature verifies with the published keys, the anchors chain day after day, each proof verifies against its anchor, and each segment of the ledger,
/// recomputed line by line from the leaf of its base proof (or the genesis), gives the leaf of each proven day and the hash of the cut.
/// </summary>
/// <remarks>
/// The world of every test (D<i>n</i> is 2027-03-01 plus <i>n</i> days; the entries at 08:00 and 17:00 of Monterrey, 14:00 and 23:00 UTC):
/// <list type="bullet">
/// <item>tenant A: Ana, D0 [1, 2], D1 [3, 4], D3 [5, 6], D4 [7, 8], with her workdays and punches of D3 and D4 in the doubles; Beto, D0 [1]; Carla, hired
/// but without a chain;</item>
/// <item>tenant B: a worker with the id of Ana, D3 [1];</item>
/// <item>anchored at D6 00:10: A from D0 to D5, B from D3 to D5.</item>
/// </list>
/// The export is of D2 to D4 at the work site of Monterrey, so its evidence covers D1 to D5. The job of the queue <c>exports</c> that writes the package
/// to the container (part 30d-2) is tested in <c>EvidencePackageTests.Job.cs</c>.
/// </remarks>
public sealed partial class EvidencePackageTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private const string Mty = "America/Monterrey";

    private const string Kid = "export-signing-v1";

    private const string Code = "7KD2-M9QX-4HTV";

    private static readonly Guid Employer = Guid.Parse("0199e000-0000-7000-8000-0000000000e1");

    private static readonly Guid Monterrey = Guid.Parse("0199e000-0000-7000-8000-0000000005a1");

    private static readonly Guid TemplateId = Guid.Parse("0199e000-0000-7000-8000-0000000007e1");

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a001"));

    private static readonly EmployeeId Beto = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a002"));

    private static readonly EmployeeId Carla = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a003"));

    private static readonly UserId Requester = UserId.From(Guid.Parse("0199e000-0000-7000-8000-00000000b001"));

    private static readonly DateOnly First = new(2027, 3, 1);

    /// <summary>When the package is written, with ticks below the millisecond that the manifest does not keep.</summary>
    private static readonly Instant Now = Instant.FromUtc(2027, 3, 9, 18, 0, 6) + Duration.FromTicks(1_234_567);

    private static readonly AuthorityExportTemplate Template = new(TemplateId, "STPS-JORNADAS", 1, ExportSources.EveryField);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("SEC", "SEC-009")]
    [Trait("SEC", "SEC-054")]
    [Trait("RF", "RF-AUT-003")]
    public async Task The_package_of_a_period_verifies_with_the_verifier_alone_and_declares_the_export_its_cut_its_chains_and_each_file()
    {
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);

        var (written, zip) = await WriteAsync(world, TestDatabase.TenantA, job, world.Keys);

        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        var manifest = package.Manifest;
        var chains = world.Chains;

        // The entries in their order: the notes, the template, the files of the template, the proofs by day, the chain, the corrections (none: only its
        // header), the acts on the agreement (none: a row without agreement per worker), the anchors, the manifest, its signature. Beto has no entry in D1..D5 and Carla no chain: neither has a file of the ledger.
        package.Paths.ShouldBe(
        [
            "LEEME.txt", $"plantilla/{TemplateId:D}.json", "datos/jornadas.csv", "datos/marcajes.csv", "datos/trabajadores.csv",
            $"pruebas/2027-03-01/{Ana.Value:D}.json", $"pruebas/2027-03-02/{Ana.Value:D}.json", $"pruebas/2027-03-04/{Ana.Value:D}.json",
            $"pruebas/2027-03-05/{Ana.Value:D}.json",
            $"ledger/{Ana.Value:D}.jsonl",
            "datos/correcciones.csv",
            "datos/convenios.csv",
            "anclajes/2027-03-01.json", "anclajes/2027-03-02.json", "anclajes/2027-03-03.json", "anclajes/2027-03-04.json", "anclajes/2027-03-05.json",
            "anclajes/2027-03-06.json",
            "manifest.json", "manifest.jws",
        ]);

        // What the export is: its folio, code, tenant, employer, scope, reason, template, rule sets and who asked for it, at the instant of the cut.
        var takenAt = LedgerV1.FormatInstant(Now.ToDateTimeOffset());
        (manifest.Folio, manifest.VerificationCode, manifest.Tenant, manifest.GeneratedAt, manifest.GeneratedBy, manifest.Generator)
            .ShouldBe((job.Id, Code, TestDatabase.TenantA.Value, "2027-03-09T18:00:06.123Z", Requester.Value, EvidencePackageWriter.Generator));
        takenAt.ShouldBe(manifest.GeneratedAt);
        (manifest.Employer.Id, manifest.Employer.LegalName, manifest.Employer.Rfc).ShouldBe((Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1"));
        manifest.Employer.Registrations.ShouldBe(["Y9876543210"]);
        (manifest.Scope.From, manifest.Scope.To, manifest.Scope.Employees).ShouldBe((D(2), D(4), (IReadOnlyList<Guid>?)null));
        manifest.Scope.WorkSites.ShouldBe([Monterrey]);
        manifest.Reason.ShouldBe(new ManifestReasonV1("Inspection", "Orden 12/2027"));
        manifest.Sensitive.ShouldBe(new ManifestSensitiveV1(false, false));
        manifest.Template.ShouldBe(new ManifestTemplateV1("STPS-JORNADAS", 1, $"plantilla/{TemplateId:D}.json"));
        manifest.RuleSetVersions.ShouldBe(["LFT-2026-05"]);

        // The cut: the head of each worker with a chain (Carla has none), by id; the ledger: only the chains with entries in D1..D5, Ana's from the leaf of
        // D0 to the cut; the anchors: from that base day to the last anchored day of the evidence.
        manifest.Cutoff.TakenAt.ShouldBe(takenAt);
        manifest.Cutoff.Chains.Select(static chain => (chain.Employee, chain.Seq, Convert.ToHexString(chain.EntryHash.Span))).ShouldBe(
        [
            (Ana.Value, 8L, Convert.ToHexString(chains[(TestDatabase.TenantA, Ana)][7].EntryHash.Span)),
            (Beto.Value, 1L, Convert.ToHexString(chains[(TestDatabase.TenantA, Beto)][0].EntryHash.Span)),
        ]);
        manifest.Ledger.ShouldHaveSingleItem().Employee.ShouldBe(Ana.Value);
        manifest.Ledger[0].Segments.ShouldBe([new ManifestSegmentV1(3, 8, D(0))]);
        manifest.Anchors.ShouldBe(new ManifestAnchorsV1(D(0), D(5)));
        package.Proven.Keys.ShouldBe([(D(0), Ana.Value), (D(1), Ana.Value), (D(3), Ana.Value), (D(4), Ana.Value)], ignoreOrder: true);

        // Each file with its rows: the workdays, the punches and the workers of the CSV (every worker hired, Carla too), and the lines of the ledger.
        manifest.Files.Select(static file => (file.Path, file.Rows)).ShouldBe(
        [
            ("LEEME.txt", null), ("anclajes/2027-03-01.json", null), ("anclajes/2027-03-02.json", null), ("anclajes/2027-03-03.json", null),
            ("anclajes/2027-03-04.json", null), ("anclajes/2027-03-05.json", null), ("anclajes/2027-03-06.json", null),
            ("datos/convenios.csv", 3L), ("datos/correcciones.csv", 0L), ("datos/jornadas.csv", 2L), ("datos/marcajes.csv", 4L), ("datos/trabajadores.csv", 3L),
            ($"ledger/{Ana.Value:D}.jsonl", 6L),
            ($"plantilla/{TemplateId:D}.json", null),
            ($"pruebas/2027-03-01/{Ana.Value:D}.json", null), ($"pruebas/2027-03-02/{Ana.Value:D}.json", null),
            ($"pruebas/2027-03-04/{Ana.Value:D}.json", null), ($"pruebas/2027-03-05/{Ana.Value:D}.json", null),
        ]);
        Csv.Read(package.Content["datos/trabajadores.csv"]).Select(static row => row["employee.number"]).ShouldBe(["001", "002", "003"]);
        Csv.Read(package.Content["datos/convenios.csv"]).Select(static row => (row["seccion"], row["numero_trabajador"], row["seq"])).ShouldBe(
            [("sin_convenio", "001", ""), ("sin_convenio", "002", ""), ("sin_convenio", "003", "")], "no chain of this world has an act on the agreement");
        Csv.Read(package.Content["datos/marcajes.csv"]).Count.ShouldBe(4);
        package.Content["datos/correcciones.csv"].ShouldBe([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(string.Join(',', CorrectionsExportFile.Headers) + "\r\n")]);
        package.Content["LEEME.txt"].ShouldBe(EvidencePackageContent.Readme(job.Id, Code, new DateInterval(L(2), L(4)), "Inspection", "Orden 12/2027"));
        package.Content[$"plantilla/{TemplateId:D}.json"].ShouldBe(EvidencePackageContent.Template(Template.Definition));

        // What the export keeps of it: the cut, the rows, the manifest and its key, and the ZIP as its single file.
        (written.TakenAt, written.RowCount, written.ManifestKid, written.VerificationCode, written.SizeBytes, written.Entries)
            .ShouldBe((Now, 12, Kid, Code, (long)zip.Length, 20));
        Convert.ToHexString(written.ManifestSha256).ShouldBe(Convert.ToHexString(SHA256.HashData(package.Content[PackageV1.ManifestPath])));
        Convert.ToHexString(written.Sha256).ShouldBe(Convert.ToHexString(SHA256.HashData(zip)));
        written.Cut.Keys.ShouldBe([Ana, Beto], ignoreOrder: true);

        // What the public registry of verification may show of its employer (BLK-F1-031 part 31d): a persona moral, by its legal name.
        written.EmployerLegalName.ShouldBe("Comercial del Norte, S.A. de C.V.");
    }

    [Fact]
    [Trait("TST", "TST-080")]
    public async Task With_the_same_cut_and_instant_the_package_has_the_same_bytes_even_written_forward_only_and_later_only_its_generation_changes()
    {
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);
        var once = new SignedOnce(world.Keys);

        // Twice at the same instant, the second time to a stream that cannot seek nor say its length (the upload to Blob): the same bytes, with the same
        // signature (ECDSA signs with a random nonce, so the test signs each manifest once).
        var (first, zip) = await WriteAsync(world, TestDatabase.TenantA, job, once);
        var forward = new ForwardOnlyStream();
        var (second, _) = await WriteAsync(world, TestDatabase.TenantA, job, once, forward);
        Convert.ToHexString(forward.Bytes).ShouldBe(Convert.ToHexString(zip));
        Convert.ToHexString(second.Sha256).ShouldBe(Convert.ToHexString(first.Sha256));
        (second.SizeBytes, second.Entries, Convert.ToHexString(second.ManifestSha256)).ShouldBe(
            (first.SizeBytes, first.Entries, Convert.ToHexString(first.ManifestSha256)));
        var jwks = await PublishedAsync(world.Keys);
        VerifyWithTheVerifierAlone(forward.Bytes, jwks);

        // Signed again by the keys themselves: every entry but the signature is the same, and both signatures verify.
        var (_, resigned) = await WriteAsync(world, TestDatabase.TenantA, job, world.Keys);
        var before = Entries(zip);
        var again = VerifyWithTheVerifierAlone(resigned, jwks);
        again.Paths.ShouldBe(before.Paths);
        foreach (var path in before.Paths.Where(static path => path != PackageV1.SignaturePath))
        {
            Convert.ToHexString(again.Content[path]).ShouldBe(Convert.ToHexString(before.Content[path]), path);
        }

        // An hour later, with no new entry: the same files, chains, proofs and anchors; only the instant of the manifest (and of the entries) changes.
        world.Anchors.Clock.Now = Now + Duration.FromHours(1);
        var (later, laterZip) = await WriteAsync(world, TestDatabase.TenantA, job, world.Keys);
        later.TakenAt.ShouldBe(Now + Duration.FromHours(1));
        var moved = VerifyWithTheVerifierAlone(laterZip, jwks);
        moved.Paths.ShouldBe(before.Paths);
        foreach (var path in before.Paths.Where(static path => path is not (PackageV1.ManifestPath or PackageV1.SignaturePath)))
        {
            Convert.ToHexString(moved.Content[path]).ShouldBe(Convert.ToHexString(before.Content[path]), path);
        }

        var original = ManifestV1.Parse(before.Content[PackageV1.ManifestPath]);
        moved.Manifest.GeneratedAt.ShouldBe("2027-03-09T19:00:06.123Z");
        var rewound = moved.Manifest with { GeneratedAt = original.GeneratedAt, Cutoff = moved.Manifest.Cutoff with { TakenAt = original.Cutoff.TakenAt } };
        Convert.ToHexString(rewound.Canonicalize()).ShouldBe(Convert.ToHexString(before.Content[PackageV1.ManifestPath]));
    }

    [Fact]
    [Trait("RF", "RF-AUT-003")]
    [Trait("SEC", "SEC-054")]
    [Trait("TST", "TST-045")]
    public async Task RF_AUT_003_CA1_a_byte_changed_in_a_csv_of_the_package_fails_the_verification_of_its_files_naming_the_file()
    {
        await using var world = await WorldAsync();
        var (_, zip) = await WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), world.Keys);
        var package = Entries(zip);
        var manifest = ManifestV1.Parse(package.Content[PackageV1.ManifestPath]);
        Files(manifest, Entries(zip)).ShouldBe(new FileVerification(manifest.Files.Count, null, null));

        // One byte of marcajes.csv changed and the package zipped again, by anyone: the manifest and its signature are intact, the file is not.
        var tampered = Entries(Rezip(package, "datos/marcajes.csv", static bytes => Flip(bytes, bytes.Length / 2)));
        var verdict = Files(manifest, tampered);
        (verdict.Path, verdict.Break).ShouldBe(("datos/marcajes.csv", FileBreak.Sha256Mismatch));
        ManifestSignatureV1.Verify(tampered.Content[PackageV1.SignaturePath], tampered.Content[PackageV1.ManifestPath], await PublishedAsync(world.Keys))
            .IsValid.ShouldBeTrue("the manifest was not touched");

        // A file taken out or one added is named too.
        var proof = $"pruebas/2027-03-04/{Ana.Value:D}.json";
        var without = Entries(Rezip(package, proof, null));
        (Files(manifest, without).Path, Files(manifest, without).Break).ShouldBe((proof, FileBreak.MissingFile));
        var extra = Entries(Zip([.. package.Paths.Select(path => (path, package.Content[path])), ("datos/otro.csv", [0xEF, 0xBB, 0xBF])]));
        (Files(manifest, extra).Path, Files(manifest, extra).Break).ShouldBe(("datos/otro.csv", FileBreak.ExtraFile));
    }

    [Fact]
    [Trait("RF", "RF-AUT-003")]
    [Trait("SEC", "SEC-054")]
    [Trait("TST", "TST-045")]
    public async Task RF_AUT_003_CA2_the_signature_of_the_manifest_verifies_with_the_published_keys_and_no_longer_once_the_manifest_changes()
    {
        await using var world = await WorldAsync();
        var (_, zip) = await WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), world.Keys);
        var package = Entries(zip);
        var manifestBytes = package.Content[PackageV1.ManifestPath];
        var jws = package.Content[PackageV1.SignaturePath];

        // The keys as the platform publishes them (/.well-known/jwks.json), read by the verifier from their bytes.
        var published = await PublishedAsync(world.Keys);
        ManifestSignatureV1.Verify(jws, manifestBytes, published).ShouldBe(new SignatureVerification(null, Kid));

        // Whoever changes a CSV and its hash in the manifest keeps the manifest canonical and its files consistent, but not its signature.
        var manifest = ManifestV1.Parse(manifestBytes);
        var tampered = Flip(package.Content["datos/marcajes.csv"], 10);
        var forged = (manifest with
        {
            Files = [.. manifest.Files.Select(file => file.Path == "datos/marcajes.csv" ? ManifestFileV1.Create(file.Path, tampered, file.Rows) : file)],
        }).Canonicalize();
        var reading = ManifestV1.Read(forged);
        reading.Error.ShouldBeNull();
        var content = new Dictionary<string, byte[]>(package.Content, StringComparer.Ordinal) { ["datos/marcajes.csv"] = tampered };
        Files(reading.Manifest!, new PackageEntries(package.Paths, content)).Break.ShouldBeNull("the forged manifest matches the forged file");
        ManifestSignatureV1.Verify(jws, forged, published).Break.ShouldBe(SignatureBreak.BadSignature);

        // A change of the reason alone, too; and the signature verifies with no other key of the same kid.
        var reason = (manifest with { Reason = new ManifestReasonV1("Inspection", "Orden 13/2027") }).Canonicalize();
        ManifestSignatureV1.Verify(jws, reason, published).Break.ShouldBe(SignatureBreak.BadSignature);
        using var other = new LocalManifestKeys(Options(Kid));
        ManifestSignatureV1.Verify(jws, manifestBytes, await other.GetAsync(Token)).Break.ShouldBe(SignatureBreak.BadSignature);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    [Trait("SEC", "SEC-007")]
    public async Task Evidence_that_does_not_verify_stops_the_package_and_what_was_written_is_not_a_zip_that_opens()
    {
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);
        var container = world.Anchors.Container;
        var d3 = Name(TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(3)));
        var original = await ContentAsync(container, TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(3)));

        // The anchor.json of D3 replaced in the container (Azurite has no immutability) by that of D4: its SHA-256 is not the one SQL indexes.
        var d4 = await ContentAsync(container, TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(4)));
        await container.GetBlobClient(d3).UploadAsync(BinaryData.FromBytes(d4), overwrite: true, Token);
        var output = new MemoryStream();
        var anchor = await Should.ThrowAsync<EvidenceIntegrityException>(() => WriteAsync(world, TestDatabase.TenantA, job, world.Keys, output));
        anchor.Day.ShouldBe(L(3));
        NotAZip(output.ToArray());

        // With the anchor back, the package is written and verifies.
        await container.GetBlobClient(d3).UploadAsync(BinaryData.FromBytes(original), overwrite: true, Token);
        var (_, zip) = await WriteAsync(world, TestDatabase.TenantA, job, world.Keys);
        VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));

        // Entry 6 of Ana rewritten by the owner of the database (the append-only trigger disabled for the statement): her chain stops at it.
        await using (var connection = await world.Anchors.Database.OpenAsync(TestDatabase.TenantA))
        {
            var changed = await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockOut"', '"ClockOff"') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = '{Ana.Value}' AND Seq = 6;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """);
            changed.ShouldBe(1);
        }

        var forward = new ForwardOnlyStream();
        var chain = await Should.ThrowAsync<EvidenceIntegrityException>(() => WriteAsync(world, TestDatabase.TenantA, job, world.Keys, forward));
        (chain.Employee, chain.Seq, chain.Day).ShouldBe((Ana, 6L, (LocalDate?)null));
        chain.Message.ShouldNotContain(Ana.Value.ToString());
        NotAZip(forward.Bytes);
    }

    [Fact]
    public async Task A_signer_that_refuses_stops_the_package_with_its_own_exception_and_what_was_written_is_not_a_zip_that_opens()
    {
        // The signer runs after the read of the snapshot, outside its handling of failures: only the disposal of the ZIP keeps the package unfinished.
        await using var world = await WorldAsync();
        var refusal = new CryptographicException("The key of the signature is disabled.");
        var forward = new ForwardOnlyStream();

        var thrown = await Should.ThrowAsync<CryptographicException>(
            () => WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), new RefusingSigner(refusal), forward));

        thrown.ShouldBeSameAs(refusal, "it propagates as the signer threw it");
        NotAZip(forward.Bytes);
        Written(forward.Bytes, "datos/trabajadores.csv").ShouldBeTrue("every file was written before the signature");
        Written(forward.Bytes, PackageV1.ManifestPath).ShouldBeFalse("the manifest goes in only once it is signed");
        Written(forward.Bytes, PackageV1.SignaturePath).ShouldBeFalse();
    }

    [Fact]
    public async Task A_cancellation_while_the_files_are_written_or_while_the_manifest_is_signed_leaves_what_was_written_not_a_zip_that_opens()
    {
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);

        // Cancelled once the first file of datos/ started, inside the read of the snapshot.
        using (var cancellation = new CancellationTokenSource())
        {
            var forward = new ForwardOnlyStream();
            var output = new CancelledAfterAnEntry(forward, cancellation, "datos/jornadas.csv");
            var cancelled = await Should.ThrowAsync<OperationCanceledException>(
                () => WriteAsync(world, TestDatabase.TenantA, job, world.Keys, output, cancellation.Token));
            cancelled.CancellationToken.ShouldBe(cancellation.Token);
            NotAZip(forward.Bytes);
            Written(forward.Bytes, "datos/jornadas.csv").ShouldBeTrue();
            Written(forward.Bytes, "datos/marcajes.csv").ShouldBeFalse("nothing is written after the cancellation");
            Written(forward.Bytes, PackageV1.ManifestPath).ShouldBeFalse();
        }

        // Cancelled while the manifest is signed, after the read.
        using (var cancellation = new CancellationTokenSource())
        {
            var forward = new ForwardOnlyStream();
            var cancelled = await Should.ThrowAsync<OperationCanceledException>(
                () => WriteAsync(world, TestDatabase.TenantA, job, new CancellingSigner(cancellation), forward, cancellation.Token));
            cancelled.CancellationToken.ShouldBe(cancellation.Token);
            NotAZip(forward.Bytes);
            Written(forward.Bytes, "anclajes/2027-03-06.json").ShouldBeTrue("the whole read was written");
            Written(forward.Bytes, PackageV1.ManifestPath).ShouldBeFalse();
        }
    }

    [Fact]
    [Trait("SEC", "SEC-002")]
    public async Task Each_tenant_writes_only_its_own_chains_proofs_and_anchors_and_outside_a_tenant_nothing_is_read()
    {
        await using var world = await WorldAsync();
        var jwks = await PublishedAsync(world.Keys);
        var (_, ofA) = await WriteAsync(world, TestDatabase.TenantA, Job(TestDatabase.TenantA), world.Keys);
        var a = VerifyWithTheVerifierAlone(ofA, jwks);

        // B has a worker with the id of Ana, recorded on D3, and its own anchors from D3: only row-level security and the filter of EF keep A out. The same
        // doubles give B the same workers, but only the chain of B is cut, read and proven, and its segment starts at the genesis of B.
        var (_, ofB) = await WriteAsync(world, TestDatabase.TenantB, Job(TestDatabase.TenantB), world.Keys);
        var b = VerifyWithTheVerifierAlone(ofB, jwks);
        b.Manifest.Tenant.ShouldBe(TestDatabase.TenantB.Value);
        b.Manifest.Cutoff.Chains.Select(static chain => (chain.Employee, chain.Seq, Convert.ToHexString(chain.EntryHash.Span)))
            .ShouldBe([(Ana.Value, 1L, Convert.ToHexString(world.Chains[(TestDatabase.TenantB, Ana)][0].EntryHash.Span))]);
        b.Manifest.Ledger.ShouldHaveSingleItem().Segments.ShouldBe([new ManifestSegmentV1(1, 1, null)]);
        b.Manifest.Anchors.ShouldBe(new ManifestAnchorsV1(D(3), D(5)));
        b.Proven.Keys.ShouldBe([(D(3), Ana.Value)]);

        // Nothing of A in it: another ledger, other anchors of the same days, and a proof of B never verifies against an anchor of A.
        var ledger = PackageV1.LedgerPath(Ana.Value);
        Convert.ToHexString(b.Content[ledger]).ShouldNotBe(Convert.ToHexString(a.Content[ledger]));
        foreach (var path in b.Paths.Where(static path => path.StartsWith("anclajes/", StringComparison.Ordinal)))
        {
            Convert.ToHexString(b.Content[path]).ShouldNotBe(Convert.ToHexString(a.Content[path]), path);
        }

        var proof = $"pruebas/2027-03-04/{Ana.Value:D}.json";
        ProofV1.Verify(b.Content[proof], a.Content["anclajes/2027-03-04.json"]).IsValid.ShouldBeFalse();

        // Outside a tenant scope the writer refuses before it reads or writes anything.
        var asked = world.Sources.Organization.Pages.Count;
        var output = new MemoryStream();
        var request = Request(Job(TestDatabase.TenantA));
        await using (var scope = world.Anchors.Database.Services.CreateAsyncScope())
        {
            var writer = Writer(world, scope.ServiceProvider, world.Keys);
            await Should.ThrowAsync<InvalidOperationException>(() => writer.WriteAsync(request, output, Token));
        }

        output.Length.ShouldBe(0);
        world.Sources.Organization.Pages.Count.ShouldBe(asked);
    }

    // The world of the remarks, with the receipts of each chain (index i is seq i + 1) and the keys of the signature; with the job, the module Reporting,
    // its worker and a container of exports of its own too (EvidencePackageTests.Job.cs); with the registry, the schema plat, the module Platform and its
    // worker, whose consumer registers the code of a completed export (BLK-F1-031 part 31d).
    private async Task<World> WorldAsync(bool withJob = false, bool withRegistry = false)
    {
        // The facts of the files of datos/: the employer, its three workers, and the workdays and punches of Ana of D3 and D4, each punch with its entry.
        var sources = new ExportSources(new EmployerProfile(
            Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", [new(Guid.CreateVersion7(), "Y9876543210", Monterrey, true)]));
        sources.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        foreach (var (employee, number, name) in new[] { (Ana, "001", "Ana Torres"), (Beto, "002", "Beto Ruiz"), (Carla, "003", "Carla Díaz") })
        {
            sources.Add(
                new EmployerEmployment(employee, Guid.CreateVersion7(), number, new LocalDate(2020, 1, 1), null, [new(Monterrey, Mty, new LocalDate(2020, 1, 1), null)]),
                name);
        }

        foreach (var (day, seq) in new[] { (3, 5L), (4, 7L) })
        {
            var clockIn = ExportFacts.Punch(Employer, Monterrey, At(D(day), 14), Mty, Mty, seq: seq);
            var clockOut = ExportFacts.Punch(Employer, Monterrey, At(D(day), 23), Mty, Mty, PunchTypeCode.ClockOut, seq: seq + 1);
            sources.TimeTracking.Add(Ana, clockIn);
            sources.TimeTracking.Add(Ana, clockOut);
            sources.Attendance.Add(Ana, ExportFacts.Workday(L(day), Employer, Monterrey, Mty, At(D(day), 14), At(D(day), 23), [clockIn.Punch.PunchId, clockOut.Punch.PunchId]));
        }

        var keys = new LocalManifestKeys(Options(Kid));
        var exports = withJob ? await azurite.NewContainerAsync() : null;
        var anchors = await AnchorWorld.CreateAsync(
            sql,
            azurite,
            At(D(0), 0),
            withReporting: withJob,
            configure: exports is null ? null : services =>
            {
                AddJob(services, sources, keys, exports);
                if (withRegistry)
                {
                    services.AddPlatformModule();
                    services.AddPlatformWorker();
                }
            },
            withPlatform: withRegistry);
        var chains = new Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>>();
        async Task AppendAtAsync(TenantId tenant, EmployeeId employee, int day, int hour)
        {
            anchors.Clock.Now = At(D(day), hour);
            var receipt = await AppendAsync(anchors, tenant, employee, Employer, hour < 18 ? "ClockIn" : "ClockOut");
            if (!chains.TryGetValue((tenant, employee), out var list))
            {
                chains[(tenant, employee)] = list = [];
            }

            receipt.Seq.ShouldBe(list.Count + 1);
            list.Add(receipt);
        }

        var a = TestDatabase.TenantA;
        await AppendAtAsync(a, Ana, 0, 14);
        await AppendAtAsync(a, Beto, 0, 15);
        await AppendAtAsync(a, Ana, 0, 23);
        await AppendAtAsync(a, Ana, 1, 14);
        await AppendAtAsync(a, Ana, 1, 23);
        await AppendAtAsync(a, Ana, 3, 14);
        await AppendAtAsync(TestDatabase.TenantB, Ana, 3, 15);
        await AppendAtAsync(a, Ana, 3, 23);
        await AppendAtAsync(a, Ana, 4, 14);
        await AppendAtAsync(a, Ana, 4, 23);

        anchors.Clock.Now = At(D(6), 0) + Duration.FromMinutes(10);
        (await AnchorAsync(anchors, a)).ShouldBe(6, "D0..D5");
        (await AnchorAsync(anchors, TestDatabase.TenantB)).ShouldBe(3, "D3..D5");
        anchors.Clock.Now = Now;

        return new World(anchors, chains, sources, keys, exports);
    }

    // An export of D2..D4 at Monterrey as RequestAuthorityExportHandler writes it (part 29e-1), without coordinates; the same id in every tenant.
    private static ExportJob Job(TenantId tenant)
    {
        var request = new AuthorityExportRequest(
            Employer, [Monterrey], [], L(2), L(4), ExportReasonCode.Inspection, "Orden 12/2027", false, false, null);
        var requestedAt = new DateTime(2027, 3, 9, 17, 59, 0, DateTimeKind.Utc);
        return new ExportJob
        {
            Id = tenant == TestDatabase.TenantA ? Guid.Parse("0199e000-0000-7000-8000-0000000e0a01") : Guid.Parse("0199e000-0000-7000-8000-0000000e0b01"),
            Kind = nameof(ExportKind.Authority),
            Status = nameof(ExportJobStatus.Running),
            FiltersJson = RequestAuthorityExportHandler.Filters(request).ToJsonString(),
            TemplateId = TemplateId,
            ReasonCode = nameof(ExportReasonCode.Inspection),
            Reference = "Orden 12/2027",
            IncludeSensitive = false,
            RequestedByUserId = Requester,
            RequestedAtUtc = requestedAt,
            ExpiresAtUtc = requestedAt.AddDays(7),
            CreatedAtUtc = requestedAt,
            CreatedByUserId = Requester,
        };
    }

    // The request of the export with the template of the class, or with another one (the references of 31c-1, EvidencePackageTests.References.cs).
    private static EvidencePackageRequest Request(ExportJob job, AuthorityExportTemplate? template = null)
    {
        var chosen = template ?? Template;
        return EvidencePackageRequest.For(job, chosen, AuthorityExportPlan.For(job, chosen.Definition).ShouldNotBeNull(), Code);
    }

    // Writes the package of the export as the job of the queue exports does (part 30d-2), inside the tenant, to a stream of memory unless told otherwise.
    private static async Task<(WrittenEvidencePackage Written, byte[] Zip)> WriteAsync(
        World world,
        TenantId tenant,
        ExportJob job,
        IManifestSigner signer,
        Stream? output = null,
        CancellationToken? cancellationToken = null,
        AuthorityExportTemplate? template = null)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
        var target = output ?? new MemoryStream();
        var written = await Writer(world, scope.ServiceProvider, signer).WriteAsync(Request(job, template), target, cancellationToken ?? Token);
        return (written, target is MemoryStream memory ? memory.ToArray() : ((ForwardOnlyStream)target).Bytes);
    }

    private static EvidencePackageWriter Writer(World world, IServiceProvider services, IManifestSigner signer) => Writer(world.Sources, services, signer);

    // The writer over the doubles of an employer and the database of the scope (the chains, the evidence and the snapshot).
    private static EvidencePackageWriter Writer(ExportSources sources, IServiceProvider services, IManifestSigner signer) => new(
        new AuthorityExportGenerator(sources.Organization, sources.Attendance, sources.TimeTracking, services.GetRequiredService<IIntegrityLedger>()),
        sources.Corrections,
        services.GetRequiredService<IIntegrityLedger>(),
        services.GetRequiredService<IAgreementEvidence>(),
        services.GetRequiredService<IIntegrityEvidence>(),
        services.GetRequiredService<ISnapshotReader>(),
        signer,
        services.GetRequiredService<ITenantContext>(),
        services.GetRequiredService<IClock>());

    // The keys as /.well-known/jwks.json publishes them, read back from their bytes.
    private static async Task<JwksV1> PublishedAsync(LocalManifestKeys keys)
    {
        var reading = JwksV1.Read((await keys.GetAsync(Token)).Canonicalize());
        reading.Error.ShouldBeNull();
        return reading.Jwks.ShouldNotBeNull();
    }

    /// <summary>
    /// What a third party checks with nothing but the verifier and the ZIP: <c>jornada-verify</c> (<see cref="PackageVerifierV1"/>) finds nothing in steps 1
    /// to 5; and, checked apart, the manifest is its own canonical form and is valid; every file of the package
    /// is in it with its SHA-256 and its size, and nothing else is; the signature verifies with the published keys; the anchors of the manifest are in the
    /// package and chain day after day; each proof proves its leaf in the anchor of its day; and each segment of the ledger, recomputed line by line from the
    /// leaf of its base proof (or the genesis), is of the tenant and the worker, has the rows the manifest says, gives the leaf of each proven day it holds
    /// and, when it ends at the cut, the hash of the cut.
    /// </summary>
    private static VerifiedPackage VerifyWithTheVerifierAlone(byte[] zip, JwksV1 jwks)
    {
        var package = Entries(zip);
        var reading = ManifestV1.Read(package.Content[PackageV1.ManifestPath]);
        reading.Error.ShouldBeNull();
        var manifest = reading.Manifest.ShouldNotBeNull();
        Files(manifest, package).ShouldBe(new FileVerification(manifest.Files.Count, null, null));
        ManifestSignatureV1.Verify(package.Content[PackageV1.SignaturePath], package.Content[PackageV1.ManifestPath], jwks).ShouldBe(new SignatureVerification(null, Kid));

        // jornada-verify over the ZIP (05 §5.7; BLK-F1-031 31a-2): steps 1 to 5 find nothing, and step 6 (31c-2) is not evaluated yet, so the package is
        // Incomplete and not Intact. The checks below are a second witness, written apart from PackageVerifierV1.
        using (var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read))
        {
            var entries = archive.Entries.Where(static entry => !entry.FullName.EndsWith('/')).ToList();
            var report = PackageVerifierV1.Verify(new PackageSource([.. entries.Select(static entry => entry.FullName)], index => entries[index].Open()), jwks);
            var written = Encoding.UTF8.GetString(report.Canonicalize());
            report.Steps.Take(5).ShouldAllBe(static step => step.Status == VerifyStatus.Passed, written);
            report.Steps[5].Reason.ShouldBe(VerifyReason.NotImplemented);
            report.Verdict.ShouldBe(VerifyVerdict.Incomplete);
            report.FirstBreak.ShouldBeNull();
            report.ChainBreak.ShouldBeNull();
            (report.Package.Folio, report.Package.Kid).ShouldBe((manifest.Folio, Kid));
            report.AnchorStart?.Date.ShouldBe(manifest.Anchors!.From);
            (report.AnchorStart is null).ShouldBe(manifest.Anchors is null);
        }

        var anchors = new Dictionary<DateOnly, byte[]>();
        if (manifest.Anchors is { } range)
        {
            byte[]? previous = null;
            for (var date = range.From; date <= range.To; date = date.AddDays(1))
            {
                var bytes = package.Content[PackageV1.AnchorPath(date)];
                var document = AnchorDocumentV1.Parse(bytes);
                (document.Tenant, document.Date).ShouldBe((manifest.Tenant, date));
                if (previous is not null)
                {
                    document.PrevAnchorSha256.ToArray().ShouldBe(AnchorDocumentV1.Sha256(previous), "each anchor.json is chained to the one before");
                }

                previous = bytes;
                anchors[date] = bytes;
            }
        }

        package.Paths.Count(static path => path.StartsWith("anclajes/", StringComparison.Ordinal)).ShouldBe(anchors.Count);
        var proofs = new Dictionary<(DateOnly Date, Guid Employee), ProofV1>();
        foreach (var path in package.Paths.Where(static path => path.StartsWith("pruebas/", StringComparison.Ordinal)))
        {
            var proof = ProofV1.Parse(package.Content[path]);
            path.ShouldBe(PackageV1.ProofPath(proof.Date, proof.Leaf.Employee));
            proof.Tenant.ShouldBe(manifest.Tenant);
            anchors.ShouldContainKey(proof.Date, "the anchor of every proof is in the package");
            ProofV1.Verify(package.Content[path], anchors[proof.Date]).Break.ShouldBeNull(path);
            proofs.Add((proof.Date, proof.Leaf.Employee), proof);
        }

        var cut = manifest.Cutoff.Chains.ToDictionary(static chain => chain.Employee);
        package.Paths.Count(static path => path.StartsWith("ledger/", StringComparison.Ordinal)).ShouldBe(manifest.Ledger.Count);
        foreach (var chain in manifest.Ledger)
        {
            var path = PackageV1.LedgerPath(chain.Employee);
            var lines = PackageV1.ParseLedgerLines(package.Content[path]);
            manifest.Files.Single(file => file.Path == path).Rows.ShouldBe(lines.Count);
            var hashes = new Dictionary<long, byte[]>();
            var next = 0;
            foreach (var segment in chain.Segments)
            {
                byte[] previous;
                if (segment.BaseDate is { } baseDate)
                {
                    var leaf = proofs[(baseDate, chain.Employee)].Leaf;
                    leaf.Seq.ShouldBe(segment.FromSeq - 1, "the base is the leaf of its day");
                    previous = leaf.EntryHash.ToArray();
                }
                else
                {
                    segment.FromSeq.ShouldBe(1);
                    previous = LedgerV1.Genesis(manifest.Tenant, chain.Employee);
                }

                for (var seq = segment.FromSeq; seq <= segment.ToSeq; seq++)
                {
                    var line = lines[next++];
                    var entry = LedgerEntryV1.Parse(line);
                    (entry.Tenant, entry.Employee, entry.Seq).ShouldBe((manifest.Tenant, chain.Employee, seq));
                    previous = LedgerV1.EntryHash(previous, line.Span);
                    hashes[seq] = previous;
                }

                if (segment.ToSeq == cut[chain.Employee].Seq)
                {
                    previous.ShouldBe(cut[chain.Employee].EntryHash.ToArray(), "the segment that ends at the cut ends at the hash of the cut");
                }
            }

            next.ShouldBe(lines.Count, "every line is of a segment");
            foreach (var proof in proofs.Where(pair => pair.Key.Employee == chain.Employee).Select(static pair => pair.Value))
            {
                if (hashes.TryGetValue(proof.Leaf.Seq, out var hash))
                {
                    proof.Leaf.EntryHash.ToArray().ShouldBe(hash, "the leaf of a proven day is the entry the chain recomputes");
                }
            }
        }

        return new VerifiedPackage(manifest, package.Paths, package.Content, proofs);
    }

    private static FileVerification Files(ManifestV1 manifest, PackageEntries package) =>
        ManifestV1.VerifyFiles(manifest, package.Paths, path => package.Content.TryGetValue(path, out var bytes) ? new MemoryStream(bytes, writable: false) : null);

    // Every entry of the ZIP in its order, with its bytes, as System.IO.Compression reads them.
    private static PackageEntries Entries(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
        List<string> paths = [];
        var content = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            paths.Add(entry.FullName);
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            content[entry.FullName] = copy.ToArray();
        }

        return new PackageEntries(paths, content);
    }

    // The package zipped again by anyone (System.IO.Compression), with one entry changed or, without a change, left out.
    private static byte[] Rezip(PackageEntries package, string path, Func<byte[], byte[]>? change) => Zip(
        [.. package.Paths.Where(entry => entry != path || change is not null).Select(entry => (entry, entry == path ? change!(package.Content[entry]) : package.Content[entry]))]);

    private static byte[] Zip(IReadOnlyList<(string Path, byte[] Content)> entries)
    {
        using var target = new MemoryStream();
        using (var archive = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                using var stream = archive.CreateEntry(path).Open();
                stream.Write(content);
            }
        }

        return target.ToArray();
    }

    private static byte[] Flip(byte[] bytes, int index)
    {
        var changed = bytes.ToArray();
        changed[index] ^= 0x01;
        return changed;
    }

    // What a failed package left: bytes that no reader of ZIP opens, because the end record is never written.
    private static void NotAZip(byte[] bytes)
    {
        bytes.Length.ShouldBeGreaterThan(0, "the entries before the failure were written");
        Should.Throw<InvalidDataException>(() => new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read).Dispose());
    }

    // Whether an entry of that path was started: its local header carries the path as it is.
    private static bool Written(byte[] bytes, string path) => bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(path)) >= 0;

    private static ManifestSigningOptions Options(string active)
    {
        var options = new ManifestSigningOptions { ActiveKey = active };
        options.PublishedKeys.Add(active);
        return options;
    }

    private static DateOnly D(int day) => First.AddDays(day);

    private static LocalDate L(int day) => LocalDate.FromDateOnly(D(day));

    private static Instant At(DateOnly day, int hour) => Instant.FromUtc(day.Year, day.Month, day.Day, hour, 0);

    private static string Name(string path) => AnchorBlobPaths.BlobName(path);

    private sealed record World(
        AnchorWorld Anchors,
        Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>> Chains,
        ExportSources Sources,
        LocalManifestKeys Keys,
        BlobContainerClient? Exports = null) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Keys.Dispose();
            await Anchors.Database.DisposeAsync();
        }
    }

    private sealed record PackageEntries(List<string> Paths, Dictionary<string, byte[]> Content);

    private sealed record VerifiedPackage(
        ManifestV1 Manifest, List<string> Paths, Dictionary<string, byte[]> Content, Dictionary<(DateOnly Date, Guid Employee), ProofV1> Proven);

    /// <summary>A signer that signs each manifest once and gives the same signature again: ECDSA signs with a random nonce (TST-080 compares bytes).</summary>
    private sealed class SignedOnce(IManifestSigner inner) : IManifestSigner
    {
        private readonly Dictionary<string, ManifestSignatureV1> _signed = new(StringComparer.Ordinal);

        public async Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken)
        {
            var key = Convert.ToHexString(SHA256.HashData(manifest.Span));
            if (!_signed.TryGetValue(key, out var signature))
            {
                _signed[key] = signature = await inner.SignAsync(manifest, cancellationToken);
            }

            return signature;
        }
    }

    /// <summary>A signer whose key refuses to sign (Key Vault: a key disabled, a permission taken away).</summary>
    private sealed class RefusingSigner(CryptographicException refusal) : IManifestSigner
    {
        public Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken) =>
            Task.FromException<ManifestSignatureV1>(refusal);
    }

    /// <summary>A signer during whose signature the worker stops.</summary>
    private sealed class CancellingSigner(CancellationTokenSource cancellation) : IManifestSigner
    {
        public async Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken)
        {
            await cancellation.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The signature was not cancelled.");
        }
    }

    /// <summary>
    /// The upload of the package, forward only, during which the worker stops: once the local header of an entry goes through it, the writing is cancelled,
    /// and every later write with the cancelled token is refused, as the upload to Blob refuses it.
    /// </summary>
    private sealed class CancelledAfterAnEntry(ForwardOnlyStream inner, CancellationTokenSource cancellation, string path) : Stream
    {
        private readonly byte[] name = Encoding.ASCII.GetBytes(path);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException("A forward-only stream has no length.");

        public override long Position
        {
            get => throw new NotSupportedException("A forward-only stream has no position.");
            set => throw new NotSupportedException("A forward-only stream has no position.");
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            cancellation.Token.ThrowIfCancellationRequested();
            inner.Write(buffer);
            if (buffer.IndexOf(name) >= 0)
            {
                cancellation.Cancel();
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inner.Write(buffer.Span);
            if (buffer.Span.IndexOf(name) >= 0)
            {
                await cancellation.CancelAsync();
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("A forward-only stream is not read.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("A forward-only stream does not seek.");

        public override void SetLength(long value) => throw new NotSupportedException("A forward-only stream has no length.");
    }
}
