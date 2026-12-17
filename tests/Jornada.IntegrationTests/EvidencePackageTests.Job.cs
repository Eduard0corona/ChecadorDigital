using System.Security.Cryptography;
using Azure.Storage.Blobs;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.Persistence;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Reporting;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The job of the queue <c>exports</c> that writes the evidence package (<see cref="GenerateExportJob"/>, BLK-F1-030 part 30d-2), run as Hangfire runs it
/// over the world of the remarks of this class, with Reporting and its worker, the real evidence of Integrity and the signer of the platform
/// (<see cref="LocalManifestKeys"/>): the export completes with one file, the package, in a container of its own, and keeps the SHA-256 of its manifest,
/// the key that signed it and its code of verification; the package read back from the container verifies with <c>Jornada.Verifier</c> alone
/// (RF-AUT-003 CA1 and CA2); two exports of the same request differ only in what their generation names (TST-080); evidence that does not verify fails
/// the export at once, with no file and no worker named; and the code of a completed export reaches the public registry of verification of the platform
/// with its folio, the SHA-256 of its manifest and its rows, and the name of its employer only when it is a persona moral (BLK-F1-031 part 31d).
/// </summary>
public sealed partial class EvidencePackageTests
{
    /// <summary>When the job runs (<see cref="Now"/>), as the row keeps it: to the millisecond.</summary>
    private static readonly DateTime NowInRow = new(2027, 3, 9, 18, 0, 6, 123, DateTimeKind.Utc);

    [Fact]
    [Trait("RF", "RF-AUT-003")]
    [Trait("SEC", "SEC-054")]
    public async Task The_job_stores_the_package_as_the_single_file_of_the_export_and_completes_it_with_its_manifest_its_key_and_its_code()
    {
        await using var world = await WorldAsync(withJob: true);
        var job = await QueueAsync(world);

        await RunJobAsync(world, job);

        // One file, the package, under the prefix of its tenant and export, with exactly the bytes its row describes.
        var (export, file, zip) = await StoredAsync(world, job);
        (export.Status, export.StartedAtUtc, export.CompletedAtUtc, export.ExpiresAtUtc, export.RowCount, export.ErrorCode)
            .ShouldBe(
                (nameof(ExportJobStatus.Completed), NowInRow, NowInRow, NowInRow.AddDays(7), 12, null),
                "two workdays, four punches, three workers and a row without agreement per worker");
        (file.FileName, file.ContentType).ShouldBe(($"paquete-probatorio-{job:D}.zip", "application/zip"));
        file.BlobPath.ShouldStartWith($"{TestDatabase.TenantA.Value:D}/{job:D}/");
        (Convert.ToHexString(SHA256.HashData(zip)), (long)zip.Length).ShouldBe((Convert.ToHexString(file.Sha256), file.SizeBytes));

        // What a third party reads of it, and what the export keeps of its manifest: the SHA-256 of manifest.json, its key and its code.
        var package = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        var manifest = package.Manifest;
        (manifest.Folio, manifest.Tenant, manifest.VerificationCode, manifest.GeneratedAt, manifest.GeneratedBy)
            .ShouldBe((job, TestDatabase.TenantA.Value, export.VerificationCode, "2027-03-09T18:00:06.123Z", Requester.Value));
        VerificationCodes.IsValid(export.VerificationCode).ShouldBeTrue();
        export.ManifestKid.ShouldBe(Kid);
        Convert.ToHexString(export.ManifestSha256.ShouldNotBeNull()).ShouldBe(Convert.ToHexString(SHA256.HashData(package.Content[PackageV1.ManifestPath])));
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
        package.Content[EvidencePackageContent.ReadmePath]
            .ShouldBe(EvidencePackageContent.Readme(job, export.VerificationCode!, new DateInterval(L(2), L(4)), "Inspection", "Orden 12/2027"));

        // The cut of the export is the one of the manifest: the head of each chain, read in the same snapshot.
        export.CutoffJson.ShouldBe(ExportCutoffs.Json(Now, new Dictionary<EmployeeId, ChainCut>
        {
            [Ana] = Head(world, Ana),
            [Beto] = Head(world, Beto),
        }));
        manifest.Cutoff.Chains.Select(static chain => (chain.Employee, chain.Seq)).ShouldBe([(Ana.Value, 8L), (Beto.Value, 1L)]);

        var ended = (await PunchPipelineTests.EventsAsync(world.Anchors.Database)).Where(static message => message.Type == nameof(ExportCompletedV1)).ToList();
        PunchPipelineTests.Read<ExportCompletedV1>(ended.ShouldHaveSingleItem())
            .ShouldBe(new ExportCompletedV1(job, ExportJobKind.Authority, ExportJobOutcome.Completed));
    }

    [Fact]
    [Trait("RF", "RF-AUT-003")]
    [Trait("SEC", "SEC-054")]
    [Trait("TST", "TST-045")]
    public async Task RF_AUT_003_CA1_a_byte_changed_in_any_csv_of_the_package_the_job_stored_fails_the_verification_of_its_files_naming_that_file()
    {
        await using var world = await WorldAsync(withJob: true);
        var job = await QueueAsync(world);
        await RunJobAsync(world, job);
        var (_, _, zip) = await StoredAsync(world, job);
        var package = Entries(zip);
        var manifest = ManifestV1.Parse(package.Content[PackageV1.ManifestPath]);
        Files(manifest, package).ShouldBe(new FileVerification(manifest.Files.Count, null, null));
        var published = await PublishedAsync(world.Keys);

        // A byte of each CSV changed and the package zipped again: the verification of the files names that CSV, and the manifest still verifies.
        foreach (var path in new[] { "datos/jornadas.csv", "datos/marcajes.csv", "datos/trabajadores.csv", "datos/correcciones.csv", "datos/convenios.csv" })
        {
            var tampered = Entries(Rezip(package, path, static bytes => Flip(bytes, bytes.Length / 2)));
            var verdict = Files(manifest, tampered);
            (verdict.Path, verdict.Break).ShouldBe((path, FileBreak.Sha256Mismatch));
            ManifestSignatureV1.Verify(tampered.Content[PackageV1.SignaturePath], tampered.Content[PackageV1.ManifestPath], published)
                .IsValid.ShouldBeTrue("the manifest was not touched");
        }
    }

    [Fact]
    [Trait("RF", "RF-AUT-003")]
    [Trait("SEC", "SEC-054")]
    [Trait("TST", "TST-045")]
    public async Task RF_AUT_003_CA2_the_manifest_the_job_stored_verifies_with_the_keys_the_platform_publishes_and_no_longer_once_it_changes()
    {
        await using var world = await WorldAsync(withJob: true);
        var job = await QueueAsync(world);
        await RunJobAsync(world, job);
        var (export, _, zip) = await StoredAsync(world, job);
        var package = Entries(zip);
        var manifestBytes = package.Content[PackageV1.ManifestPath];
        var jws = package.Content[PackageV1.SignaturePath];

        // The keys as the platform publishes them (/.well-known/jwks.json, the same keys of the signer of the worker), read by the verifier from their bytes:
        // the signature verifies with the key the export names.
        var published = await PublishedAsync(world.Keys);
        ManifestSignatureV1.Verify(jws, manifestBytes, published).ShouldBe(new SignatureVerification(null, export.ManifestKid));

        // Another code of verification, or a CSV and its hash changed together: the manifest is still canonical, but its signature no longer verifies.
        var manifest = ManifestV1.Parse(manifestBytes);
        var code = (manifest with { VerificationCode = "ZZZZ-ZZZZ-ZZZZ" }).Canonicalize();
        ManifestSignatureV1.Verify(jws, code, published).Break.ShouldBe(SignatureBreak.BadSignature);
        var tampered = Flip(package.Content["datos/trabajadores.csv"], 10);
        var forged = (manifest with
        {
            Files = [.. manifest.Files.Select(file => file.Path == "datos/trabajadores.csv" ? ManifestFileV1.Create(file.Path, tampered, file.Rows) : file)],
        }).Canonicalize();
        ManifestV1.Read(forged).Error.ShouldBeNull();
        ManifestSignatureV1.Verify(jws, forged, published).Break.ShouldBe(SignatureBreak.BadSignature);
    }

    [Fact]
    [Trait("TST", "TST-080")]
    public async Task Two_exports_of_the_same_request_and_cut_have_the_same_files_and_evidence_and_differ_only_in_their_folio_code_and_instant()
    {
        await using var world = await WorldAsync(withJob: true);
        var first = await QueueAsync(world);
        await RunJobAsync(world, first);

        // An hour later, with no new entry: the same cut of seq.
        world.Anchors.Clock.Now = Now + Duration.FromHours(1);
        var second = await QueueAsync(world);
        await RunJobAsync(world, second);

        var (one, _, oneZip) = await StoredAsync(world, first);
        var (two, _, twoZip) = await StoredAsync(world, second);
        var jwks = await PublishedAsync(world.Keys);
        var a = VerifyWithTheVerifierAlone(oneZip, jwks);
        var b = VerifyWithTheVerifierAlone(twoZip, jwks);
        two.VerificationCode.ShouldNotBe(one.VerificationCode, "each export has its own code");
        (two.RowCount, two.ManifestKid).ShouldBe((one.RowCount, one.ManifestKid));

        // The same entries, and the same bytes of each but the notes (which name the folio and the code of their export), the manifest and its signature.
        b.Paths.ShouldBe(a.Paths);
        foreach (var path in a.Paths.Where(static path => path != EvidencePackageContent.ReadmePath && path != PackageV1.ManifestPath && path != PackageV1.SignaturePath))
        {
            Convert.ToHexString(b.Content[path]).ShouldBe(Convert.ToHexString(a.Content[path]), path);
        }

        var dates = new DateInterval(L(2), L(4));
        a.Content[EvidencePackageContent.ReadmePath].ShouldBe(EvidencePackageContent.Readme(first, one.VerificationCode!, dates, "Inspection", "Orden 12/2027"));
        b.Content[EvidencePackageContent.ReadmePath].ShouldBe(EvidencePackageContent.Readme(second, two.VerificationCode!, dates, "Inspection", "Orden 12/2027"));

        // The manifests are the same but for the metadata of their generation: the folio, the code, the instant (generatedAt and cutoff.takenAt) and,
        // with them, the hash of the notes.
        b.Manifest.GeneratedAt.ShouldBe("2027-03-09T19:00:06.123Z");
        var readme = a.Manifest.Files.Single(static file => file.Path == EvidencePackageContent.ReadmePath);
        var rewound = b.Manifest with
        {
            Folio = a.Manifest.Folio,
            VerificationCode = a.Manifest.VerificationCode,
            GeneratedAt = a.Manifest.GeneratedAt,
            Cutoff = b.Manifest.Cutoff with { TakenAt = a.Manifest.Cutoff.TakenAt },
            Files = [.. b.Manifest.Files.Select(file => file.Path == EvidencePackageContent.ReadmePath ? readme : file)],
        };
        Convert.ToHexString(rewound.Canonicalize()).ShouldBe(Convert.ToHexString(a.Content[PackageV1.ManifestPath]));
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    [Trait("SEC", "SEC-007")]
    public async Task Evidence_that_does_not_verify_fails_the_export_at_once_with_its_code_leaves_no_file_and_names_no_worker()
    {
        await using var world = await WorldAsync(withJob: true);
        var logged = world.Anchors.Logs.Snapshot().Count;

        // The anchor.json of D3 replaced in the container (Azurite has no immutability) by that of D4. The attempt is not the last one: an integrity
        // incident does not heal by itself, so it fails the export without asking Hangfire for a retry.
        var container = world.Anchors.Container;
        var d3 = TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(3));
        var original = await ContentAsync(container, d3);
        await container.GetBlobClient(Name(d3)).UploadAsync(
            BinaryData.FromBytes(await ContentAsync(container, TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(4)))), overwrite: true, Token);
        var anchor = await QueueAsync(world);
        await GenerateAsync(world, anchor, lastAttempt: false);
        await FailedWithoutFilesAsync(world, anchor);

        // With the anchor back, entry 6 of Ana rewritten by the owner of the database: the incident is of her chain, and still names no one.
        await container.GetBlobClient(Name(d3)).UploadAsync(BinaryData.FromBytes(original), overwrite: true, Token);
        await using (var connection = await world.Anchors.Database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockOut"', '"ClockOff"') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = '{Ana.Value}' AND Seq = 6;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """)).ShouldBe(1);
        }

        var chain = await QueueAsync(world);
        await GenerateAsync(world, chain, lastAttempt: false);
        await FailedWithoutFilesAsync(world, chain);
        (await BlobsAsync(world.Exports!)).ShouldBeEmpty("a package that did not verify is never committed");

        // The alert of each, with its day or its seq; nothing the job logged names a worker.
        var logs = world.Anchors.Logs.Snapshot().Skip(logged).ToList();
        logs.Where(static log => log.Level == LogLevel.Critical).Select(static log => log.Message).ShouldBe(
        [
            "The evidence of an export does not verify (UTC day 2027-03-04, seq (null)); the export failed with ExportEvidenceIntegrity (alert P1, RNF-026).",
            "The evidence of an export does not verify (UTC day (null), seq 6); the export failed with ExportEvidenceIntegrity (alert P1, RNF-026).",
        ]);
        foreach (var employee in new[] { Ana, Beto, Carla })
        {
            logs.ShouldAllBe(log => !log.Message.Contains(employee.Value.ToString("D"), StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    [Trait("PRV", "PRV-002")]
    public async Task The_code_of_a_completed_export_reaches_the_public_registry_with_its_folio_its_manifest_and_its_rows_and_no_name_of_a_persona_fisica()
    {
        await using var world = await WorldAsync(withJob: true, withRegistry: true);
        var job = await QueueAsync(world);

        await RunJobAsync(world, job);

        // The command of the completion, in the outbox of its tenant, delivered to the consumer of Platform as the worker delivers it.
        var (export, _, zip) = await StoredAsync(world, job);
        var manifest = VerifyWithTheVerifierAlone(zip, await PublishedAsync(world.Keys));
        var record = await RegisteredAsync(world, job);
        (record.Code, record.TenantId, record.ExportJobId, record.Kind, record.EmployerLegalName, record.GeneratedAtUtc, record.ExpiresAtUtc, record.RevokedAtUtc)
            .ShouldBe((export.VerificationCode, TestDatabase.TenantA.Value, job, "AuthorityExport", "Comercial del Norte, S.A. de C.V.", NowInRow, null, null));
        (record.Code, record.ExportJobId).ShouldBe((manifest.Manifest.VerificationCode, manifest.Manifest.Folio), "the code and the folio the package prints");
        Convert.ToHexString(record.ManifestSha256).ShouldBe(Convert.ToHexString(SHA256.HashData(manifest.Content[PackageV1.ManifestPath])));
        Convert.ToHexString(record.ManifestSha256).ShouldBe(Convert.ToHexString(export.ManifestSha256.ShouldNotBeNull()));
        record.RecordCount.ShouldBe(export.RowCount.ShouldNotBeNull());
        record.RecordCount.ShouldBe(
            (int)manifest.Manifest.Files.Where(static file => file.Path.StartsWith("datos/", StringComparison.Ordinal)).Sum(static file => file.Rows ?? 0),
            "the rows of the files of datos/ the manifest declares, correcciones.csv included");

        // The reads of /verify (part 31e), without a tenant, find it by each key the package gives.
        await using (var scope = world.Anchors.Database.Services.CreateAsyncScope())
        {
            var records = scope.ServiceProvider.GetRequiredService<IPublicVerificationRecords>();
            (await records.FindByCodeAsync(record.Code, Token)).ShouldNotBeNull().Folio.ShouldBe(job);
            (await records.FindByFolioAsync(job, Token)).ShouldNotBeNull().Code.ShouldBe(record.Code);
            (await records.FindByManifestAsync(record.ManifestSha256, Token)).ShouldNotBeNull().Code.ShouldBe(record.Code);
        }

        // The same employer as a persona física (an RFC of 13 characters): its next export registers no name, and its name and RFC never travel in the
        // command; the package for the authority still declares them.
        world.Sources.Organization.Profile = world.Sources.Organization.Profile.ShouldNotBeNull() with { LegalName = "Ana Torres López", Rfc = "TOLA800101AB1" };
        var second = await QueueAsync(world);
        await RunJobAsync(world, second);
        var (secondExport, _, secondZip) = await StoredAsync(world, second);
        var secondRecord = await RegisteredAsync(world, second);
        (secondRecord.Code, secondRecord.EmployerLegalName, secondRecord.RecordCount).ShouldBe((secondExport.VerificationCode, null, 12));
        var employer = VerifyWithTheVerifierAlone(secondZip, await PublishedAsync(world.Keys)).Manifest.Employer;
        (employer.LegalName, employer.Rfc).ShouldBe(("Ana Torres López", "TOLA800101AB1"));
        (await PunchPipelineTests.EventsAsync(world.Anchors.Database))
            .Where(static message => message.Type == nameof(RegisterPublicVerificationV1))
            .ShouldAllBe(static message => !message.PayloadJson.Contains("Ana Torres", StringComparison.Ordinal) && !message.PayloadJson.Contains("TOLA800101AB1", StringComparison.Ordinal));
    }

    // Delivers the command that registers the code of the export (its only one in the outbox) and reads the record it leaves in the public registry.
    private static async Task<PublicVerificationRow> RegisteredAsync(World world, Guid job)
    {
        var message = (await PunchPipelineTests.EventsAsync(world.Anchors.Database))
            .Where(static message => message.Type == nameof(RegisterPublicVerificationV1))
            .Single(message => PunchPipelineTests.Read<RegisterPublicVerificationV1>(message).ExportJobId == job);
        message.TenantId.ShouldBe(TestDatabase.TenantA.Value);
        await PublicVerificationRecordTests.DeliverAsync(world.Anchors.Database.Services, message);
        var code = PunchPipelineTests.Read<RegisterPublicVerificationV1>(message).Code;
        return (await PublicVerificationRecordTests.RecordAsync(world.Anchors.Database, code)).ShouldNotBeNull();
    }

    // What the job of the queue exports needs besides the world: Reporting and its worker over the doubles of the facts of datos/ (part 29f), the real
    // ledger and evidence of Integrity, the template of the class, the signer of the platform and the container of the exports of the test.
    private static void AddJob(IServiceCollection services, ExportSources sources, LocalManifestKeys keys, BlobContainerClient exports)
    {
        services.AddReportingModule();
        services.AddSingleton<IOrganizationQueries>(sources.Organization);
        services.AddSingleton<IAttendanceQueries>(sources.Attendance);
        services.AddSingleton<ITimeTrackingQueries>(sources.TimeTracking);
        services.AddSingleton<ICorrectionExportQueries>(sources.Corrections);
        services.AddSingleton<IAuthorityExportTemplates>(new OneTemplate(Template));
        services.AddSingleton<IManifestSigner>(keys);
        services.AddUnusedExportServices();
        services.AddUnusedHangfire();
        services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA, TestDatabase.TenantB));

        // The store of the worker (AddJornadaExportFiles) over the container of the test, before the worker of Reporting, which generates only with it.
        services.AddScoped<IExportBlobStore>(provider => new BlobExportStore(exports, provider.GetRequiredService<ITenantContext>(), blockSize: 4096));
        services.AddReportingWorker();
    }

    // The export of the class (D2..D4 at Monterrey), queued as RequestAuthorityExportHandler leaves it (part 29e-1), with an id of its own.
    private static Task<Guid> QueueAsync(World world) => QueueAsync(world, Job(TestDatabase.TenantA));

    // An export queued as RequestAuthorityExportHandler leaves it, with an id of its own.
    private static async Task<Guid> QueueAsync(World world, ExportJob job)
    {
        job.Id = Guid.CreateVersion7();
        job.Status = nameof(ExportJobStatus.Queued);
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        context.ExportJobs.Add(job);
        await context.SaveChangesAsync(Token);
        return job.Id;
    }

    // As Hangfire runs it, inside its tenant (TenantJobFilter); without a context of Hangfire it is the last attempt.
    private static async Task RunJobAsync(World world, Guid job)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().RunAsync(TestDatabase.TenantA, job, null, Token);
    }

    private static async Task GenerateAsync(World world, Guid job, bool lastAttempt)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(job, lastAttempt, Token);
    }

    // The export, its single file and the bytes of its blob in the container of the exports.
    private static async Task<(ExportJob Export, ExportFile File, byte[] Zip)> StoredAsync(World world, Guid job)
    {
        var (export, files) = await RowsAsync(world, job);
        var file = files.ShouldHaveSingleItem();
        var blobs = await BlobsAsync(world.Exports!);
        blobs.ShouldContain(file.BlobPath);
        var zip = (await world.Exports!.GetBlobClient(file.BlobPath).DownloadContentAsync(Token)).Value;
        zip.Details.ContentType.ShouldBe("application/zip");
        return (export, file, zip.Content.ToArray());
    }

    private static async Task<(ExportJob Export, List<ExportFile> Files)> RowsAsync(World world, Guid job)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = world.Anchors.Database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var export = await context.ExportJobs.AsNoTracking().SingleAsync(row => row.Id == job, Token);
        var files = await context.ExportFiles.AsNoTracking().Where(file => file.ExportJobId == job).ToListAsync(Token);
        return (export, files);
    }

    // Failed with the code of an integrity incident and announced, with nothing of a package: no file, no manifest, no code, no cut kept.
    private static async Task FailedWithoutFilesAsync(World world, Guid job)
    {
        var (export, files) = await RowsAsync(world, job);
        (export.Status, export.ErrorCode, export.CompletedAtUtc, export.RowCount, export.ManifestSha256, export.ManifestKid, export.VerificationCode)
            .ShouldBe((nameof(ExportJobStatus.Failed), ExportGenerationErrors.EvidenceIntegrity, null, null, null, null, null));
        export.ErrorCode.ShouldBe("ExportEvidenceIntegrity");
        files.ShouldBeEmpty();
        var ended = (await PunchPipelineTests.EventsAsync(world.Anchors.Database))
            .Where(message => message.Type == nameof(ExportCompletedV1))
            .Select(static message => PunchPipelineTests.Read<ExportCompletedV1>(message))
            .Where(completed => completed.ExportId == job);
        ended.ShouldHaveSingleItem().ShouldBe(new ExportCompletedV1(job, ExportJobKind.Authority, ExportJobOutcome.Failed));
    }

    private static ChainCut Head(World world, EmployeeId employee)
    {
        var head = world.Chains[(TestDatabase.TenantA, employee)][^1];
        return new ChainCut(head.Seq, head.EntryHash);
    }

    /// <summary>The catalogue of templates with the template of the class.</summary>
    private sealed class OneTemplate(AuthorityExportTemplate template) : IAuthorityExportTemplates
    {
        public Task<IReadOnlyList<AuthorityExportTemplateChoice>> GetChoicesAsync(LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthorityExportTemplate?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(id == template.Id ? template : null);
    }
}
