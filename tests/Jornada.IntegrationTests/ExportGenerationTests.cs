using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Azure.Storage.Blobs;
using Hangfire;
using Hangfire.Common;
using Hangfire.Storage;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Reporting;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The generation of an authority export in the queue <c>exports</c> (05 §9.2 and §11.4, ADR-019; BLK-F1-029 part 29g-3) over SQL Server and a real Blob
/// service (Azurite), with the facts of the modules behind their contracts (the doubles of part 29f) and evidence without segments
/// (<see cref="EvidenceDouble"/>): the export is one evidence package (BLK-F1-030 part 30d-2), in the container with the SHA-256 and the size its row says,
/// signed by <see cref="LocalManifestKeys"/>, and the export completes with its cut, its rows, its expiry, the SHA-256 of its manifest, its key, its code
/// of verification and <c>ExportCompletedV1</c>; a worker who left is in it (RF-AUT-001 CA1); each workday has its start and end with their offsets and
/// the exact coordinates only when asked (RF-AUT-002 CA1, CA2); an export that cannot be generated fails with its code; a failure of a source, the read
/// of its template included, is retried and fails the export on the last attempt; a generation taken back by another deletes its package; a completion
/// whose answer is lost keeps its package when it committed; a worker that stops leaves it running; a cancelled export is not generated; and a request
/// reaches a server of its own that generates it inside its tenant. <c>EvidencePackageTests.Job.cs</c> runs the job over the real evidence of Integrity.
/// </summary>
public sealed class ExportGenerationTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private const string Mty = "America/Monterrey";

    private const string Tij = "America/Tijuana";

    private static readonly Guid Employer = Guid.Parse("0199e000-0000-7000-8000-0000000000e1");

    private static readonly Guid Monterrey = Guid.Parse("0199e000-0000-7000-8000-0000000005a1");

    private static readonly Guid Template = Guid.Parse("0199e000-0000-7000-8000-0000000007e1");

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a001"));

    private static readonly EmployeeId Beto = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a002"));

    private static readonly UserId Requester = UserId.From(Guid.Parse("0199e000-0000-7000-8000-00000000b001"));

    private static readonly DateTime RequestedAt = new(2027, 7, 15, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>When the generation runs: five seconds after the request, with ticks below the millisecond that the row does not keep.</summary>
    private static readonly Instant Now = Instant.FromUtc(2027, 7, 15, 18, 0, 5) + Duration.FromTicks(1_234_567);

    private static readonly DateTime NowInRow = new(2027, 7, 15, 18, 0, 5, 123, DateTimeKind.Utc);

    private static readonly ChainCut AnaHead = new(2, SHA256.HashData("ana"u8));

    private static readonly ChainCut BetoHead = new(7, SHA256.HashData("beto"u8));

    /// <summary>The delays of the retries of a generation (05 §9.2): a minute, five and fifteen.</summary>
    private static readonly int[] RetryDelays = [60, 300, 900];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("RF", "RF-AUT-001")]
    [Trait("RF", "RF-AUT-002")]
    public async Task RF_AUT_001_CA1_and_RF_AUT_002_CA1_each_file_is_in_the_container_and_the_export_completes_with_their_hashes_its_cut_and_its_event()
    {
        await using var world = await WorldAsync();
        var job = await RequestAsync(world.Database, coordinates: false);

        await RunAsync(world.Database, job);

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.StartedAtUtc, export.CompletedAtUtc, export.ExpiresAtUtc, export.RowCount, export.ErrorCode)
            .ShouldBe(
                (nameof(ExportJobStatus.Completed), NowInRow, NowInRow, NowInRow.AddDays(7), 8, null),
                "two workdays, two punches, two workers and a row without agreement per worker");
        export.CutoffJson.ShouldBe(ExportCutoffs.Json(Now, new Dictionary<EmployeeId, ChainCut> { [Ana] = AnaHead, [Beto] = BetoHead }));

        // One file, the package, whose row names its blob under the prefix of its tenant and export, and the blob has exactly the bytes the row describes
        // (05 §11.4, TST-052).
        var file = (await FilesAsync(world.Database, job)).ShouldHaveSingleItem();
        (file.FileName, file.ContentType).ShouldBe(($"paquete-probatorio-{job:D}.zip", "application/zip"));
        file.BlobPath.ShouldStartWith($"{TestDatabase.TenantA.Value:D}/{job:D}/");
        var blobs = await BlobsAsync(world.Container);
        blobs.Keys.ShouldBe([file.BlobPath]);
        var (zip, contentType) = blobs[file.BlobPath];
        // The hashes as text: a tuple compares two arrays by reference, never by their bytes.
        (Convert.ToHexString(SHA256.HashData(zip)), (long)zip.Length, contentType).ShouldBe((Convert.ToHexString(file.Sha256), file.SizeBytes, "application/zip"));

        // The manifest the export keeps: its SHA-256, the key that signed it, and the code of verification it declares, with the folio of the export.
        var package = Package(zip);
        var manifest = ManifestV1.Parse(package[PackageV1.ManifestPath]);
        (manifest.Folio, manifest.Tenant, manifest.VerificationCode, export.ManifestKid)
            .ShouldBe((job, TestDatabase.TenantA.Value, export.VerificationCode, "export-signing-v1"));
        VerificationCodes.IsValid(export.VerificationCode).ShouldBeTrue();
        Convert.ToHexString(export.ManifestSha256.ShouldNotBeNull()).ShouldBe(Convert.ToHexString(SHA256.HashData(package[PackageV1.ManifestPath])));
        ManifestSignatureV1.Verify(package[PackageV1.SignaturePath], package[PackageV1.ManifestPath], await world.Keys.GetAsync(Token))
            .ShouldBe(new SignatureVerification(null, "export-signing-v1"));
        manifest.Cutoff.Chains.Select(static chain => (chain.Employee, chain.Seq)).ShouldBe([(Ana.Value, 2L), (Beto.Value, 7L)]);
        world.Evidence.Asked.ShouldBe([2], "the evidence of both chains of the cut, in one page");

        // RF-AUT-001 CA1: Beto left on 15 March and is in it; RF-AUT-002 CA1: each start and end with its offset, in the zone of reference and in that of
        // the capture (Ana clocked in from a browser in Tijuana).
        Csv.Read(package["datos/trabajadores.csv"]).Select(static row => (row["employee.number"], row["employment.end"]))
            .ShouldBe([("001", ""), ("002", "2027-03-15")]);
        var workdays = Csv.Read(package["datos/jornadas.csv"]);
        (workdays[0]["workday.start"], workdays[0]["workday.end"], workdays[0]["workday.startLocal"], workdays[0]["workday.endLocal"])
            .ShouldBe(("2027-03-03T09:00:00-06:00", "2027-03-03T18:00:00-06:00", "2027-03-03T07:00:00-08:00", "2027-03-03T18:00:00-06:00"));
        Csv.Read(package["datos/marcajes.csv"]).ShouldAllBe(static row => row["punch.latitude"] == string.Empty && row["punch.longitude"] == string.Empty);

        // datos/convenios.csv (part 30f): neither chain has an act on the agreement, so a row without agreement per worker, read in one page.
        Csv.Read(package["datos/convenios.csv"]).Select(static row => (row["seccion"], row["numero_trabajador"]))
            .ShouldBe([("sin_convenio", "001"), ("sin_convenio", "002")]);
        world.Sources.Agreements.Asked.Select(static asked => asked.Chains.Count).ShouldBe([2]);

        var ended = (await PunchPipelineTests.EventsAsync(world.Database)).Where(static message => message.Type == nameof(ExportCompletedV1)).ToList();
        PunchPipelineTests.Read<ExportCompletedV1>(ended.ShouldHaveSingleItem())
            .ShouldBe(new ExportCompletedV1(job, ExportJobKind.Authority, ExportJobOutcome.Completed));
        ended[0].TenantId.ShouldBe(TestDatabase.TenantA.Value);

        // And in the same transaction, the command that registers its code in the public registry of verification (07 §5.2, BLK-F1-031 part 31d), in
        // its tenant: its folio, the SHA-256 of its manifest, its rows, the generatedAt of its manifest and the legal name of its employer, a persona moral.
        var registered = (await PunchPipelineTests.EventsAsync(world.Database)).Where(static message => message.Type == nameof(RegisterPublicVerificationV1)).ToList();
        registered.ShouldHaveSingleItem().TenantId.ShouldBe(TestDatabase.TenantA.Value);
        var registration = PunchPipelineTests.Read<RegisterPublicVerificationV1>(registered[0]);
        (registration.Code, registration.ExportJobId, registration.Kind, registration.EmployerLegalName, registration.RecordCount, registration.GeneratedAt)
            .ShouldBe((export.VerificationCode, job, PublicVerificationKind.AuthorityExport, "Comercial del Norte, S.A. de C.V.", 8, Now));
        Convert.ToHexString(registration.ManifestSha256.Span).ShouldBe(Convert.ToHexString(export.ManifestSha256.ShouldNotBeNull()));
        registered[0].PayloadJson.ShouldNotContain("CNO010101AB1", Case.Sensitive, "the RFC stays in the package");

        // A job of the same export run again (a delivery repeated) finds it finished and writes nothing.
        await RunAsync(world.Database, job);
        (await FilesAsync(world.Database, job)).Count.ShouldBe(1);
        (await BlobsAsync(world.Container)).Count.ShouldBe(1);
        (await PunchPipelineTests.EventsAsync(world.Database)).Count(static message => message.Type == nameof(ExportCompletedV1)).ShouldBe(1);
        (await PunchPipelineTests.EventsAsync(world.Database)).Count(static message => message.Type == nameof(RegisterPublicVerificationV1)).ShouldBe(1);
        var again = await ExportAsync(world.Database, job);
        (again.CutoffJson, again.VerificationCode).ShouldBe((export.CutoffJson, export.VerificationCode));
    }

    [Fact]
    [Trait("RF", "RF-AUT-002")]
    [Trait("PRV", "PRV-035")]
    public async Task RF_AUT_002_CA2_the_exact_coordinates_reach_the_container_only_in_an_export_whose_request_included_them()
    {
        await using var world = await WorldAsync();
        var job = await RequestAsync(world.Database, coordinates: true);

        await RunAsync(world.Database, job);

        var blobs = await BlobsAsync(world.Container);
        var punches = Csv.Read(Data(blobs, await FilesAsync(world.Database, job), "marcajes.csv"));
        (punches[0]["punch.latitude"], punches[0]["punch.longitude"]).ShouldBe(("25.6866", "-100.3161"));
        world.Sources.TimeTracking.Asked.ShouldContain(static asked => asked.WithCoordinates);
    }

    [Fact]
    public async Task A_template_with_xlsx_files_is_generated_by_the_job_into_the_package_with_typed_cells_and_their_hashes_without_rows()
    {
        // BLK-F1-029 part 29h-1: the workdays and the workers as XLSX, the punches as CSV.
        await using var world = await WorldAsync();
        world.Templates.Versions[Template] = new AuthorityExportTemplate(Template, "STPS-JORNADAS", 1, new ExportTemplateDefinition(
        [
            ExportSources.File("jornadas", ExportVocabulary.Workdays, ExportFileFormat.Xlsx),
            ExportSources.File("marcajes", ExportVocabulary.Punches),
            ExportSources.File("trabajadores", ExportVocabulary.Employees, ExportFileFormat.Xlsx),
        ]));
        var job = await RequestAsync(world.Database, coordinates: false);

        await RunAsync(world.Database, job);

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.RowCount, export.ErrorCode).ShouldBe((nameof(ExportJobStatus.Completed), 8, null), "the rows of the sheets count");
        var file = (await FilesAsync(world.Database, job)).ShouldHaveSingleItem();
        var package = Package((await BlobsAsync(world.Container))[file.BlobPath].Content);
        var manifest = ManifestV1.Parse(package[PackageV1.ManifestPath]);
        ManifestSignatureV1.Verify(package[PackageV1.SignaturePath], package[PackageV1.ManifestPath], await world.Keys.GetAsync(Token))
            .ShouldBe(new SignatureVerification(null, "export-signing-v1"));

        // jornada-manifest/v1 gives rows only to a .csv or a .jsonl: each sheet is declared by its SHA-256 and its size.
        var data = manifest.Files.Where(static entry => entry.Path.StartsWith("datos/", StringComparison.Ordinal)).ToList();
        data.Select(static entry => (entry.Path, entry.Rows)).ShouldBe(
        [
            ("datos/convenios.csv", 2L), ("datos/correcciones.csv", 0L), ("datos/jornadas.xlsx", null), ("datos/marcajes.csv", 2L),
            ("datos/trabajadores.xlsx", null),
        ]);
        foreach (var entry in data)
        {
            Convert.ToHexString(entry.Sha256.Span).ShouldBe(Convert.ToHexString(SHA256.HashData(package[entry.Path])), entry.Path);
            entry.Bytes.ShouldBe(package[entry.Path].LongLength, entry.Path);
        }

        // RF-AUT-002 CA1 in a sheet: each start and end with its offset, as text; the date of the workday as a date and its minutes as numbers.
        var workdays = Xlsx.Read(package["datos/jornadas.xlsx"]);
        workdays.Name.ShouldBe("jornadas");
        var headers = workdays.Rows[0].Select(static cell => cell.Value).ToList();
        headers.ShouldBe(ExportSources.EveryField.Files[0].Columns.Select(static column => (string?)column.Header));
        workdays.Rows.Count.ShouldBe(3);
        var ana = workdays.Rows[1];
        string Text(string key) => ana[headers.IndexOf(key)].AsCsvText();
        (Text("workday.start"), Text("workday.end"), Text("workday.startLocal"), Text("workday.endLocal"))
            .ShouldBe(("2027-03-03T09:00:00-06:00", "2027-03-03T18:00:00-06:00", "2027-03-03T07:00:00-08:00", "2027-03-03T18:00:00-06:00"));
        ana[headers.IndexOf("workday.start")].IsText.ShouldBeTrue();
        (ana[headers.IndexOf("workday.date")].IsNumber, Text("workday.date")).ShouldBe((true, "2027-03-03"));
        ana[headers.IndexOf("workday.effectiveMinutes")].IsNumber.ShouldBeTrue();
        Xlsx.ReadWithMiniExcel(package["datos/jornadas.xlsx"])[1][Column(headers.IndexOf("workday.date"))].ShouldBe(new DateTime(2027, 3, 3));

        var workers = Xlsx.Read(package["datos/trabajadores.xlsx"]);
        var workerHeaders = workers.Rows[0].Select(static cell => cell.Value).ToList();
        workers.Rows.Skip(1).Select(row => (row[workerHeaders.IndexOf("employee.number")].Value, row[workerHeaders.IndexOf("employment.end")].AsCsvText()))
            .ShouldBe([("001", ""), ("002", "2027-03-15")], "Beto left on 15 March (RF-AUT-001 CA1)");
        workers.Rows[2][workerHeaders.IndexOf("employment.end")].IsNumber.ShouldBeTrue();
        Csv.Read(package["datos/marcajes.csv"]).Count.ShouldBe(2);
    }

    [Fact]
    public async Task An_export_that_cannot_be_generated_fails_at_once_with_its_code_and_its_event_and_leaves_no_file()
    {
        await using var world = await WorldAsync();
        world.Templates.Versions.Clear();
        var job = await RequestAsync(world.Database, coordinates: false);

        await RunAsync(world.Database, job);

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.ErrorCode, export.CompletedAtUtc, export.RowCount)
            .ShouldBe((nameof(ExportJobStatus.Failed), ExportGenerationErrors.TemplateNotFound, null, null));
        (await FilesAsync(world.Database, job)).ShouldBeEmpty();
        (await BlobsAsync(world.Container)).ShouldBeEmpty();
        var ended = (await PunchPipelineTests.EventsAsync(world.Database)).Single(static message => message.Type == nameof(ExportCompletedV1));
        PunchPipelineTests.Read<ExportCompletedV1>(ended).ShouldBe(new ExportCompletedV1(job, ExportJobKind.Authority, ExportJobOutcome.Failed));
    }

    [Fact]
    public async Task A_failure_of_a_source_deletes_what_the_attempt_wrote_is_retried_and_on_the_last_attempt_fails_the_export()
    {
        await using var world = await WorldAsync();
        // A template whose file of workers goes before that of the punches: the first is in the package when the read of the punches fails.
        world.Templates.Versions[Template] = new AuthorityExportTemplate(
            Template,
            "STPS-JORNADAS",
            1,
            new ExportTemplateDefinition([ExportSources.File("trabajadores", ExportVocabulary.Employees), ExportSources.File("marcajes", ExportVocabulary.Punches)]));
        world.Sources.TimeTracking.Failure = new TimeoutException("The read of the punches timed out.");
        var job = await RequestAsync(world.Database, coordinates: false);

        // The package of the attempt is never committed, so nothing reaches the container, and Hangfire retries the job.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            await Should.ThrowAsync<TimeoutException>(() => scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(job, lastAttempt: false, Token));
        }

        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Running), "the retry takes it back");
        (await BlobsAsync(world.Container)).ShouldBeEmpty("a package that was not whole is never committed");
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(static message => message.Type == nameof(ExportCompletedV1));

        // The last attempt fails it.
        await RunAsync(world.Database, job);

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.ErrorCode).ShouldBe((nameof(ExportJobStatus.Failed), ExportGenerationErrors.GenerationFailed));
        (await FilesAsync(world.Database, job)).ShouldBeEmpty();
        (await BlobsAsync(world.Container)).ShouldBeEmpty();
        var ended = (await PunchPipelineTests.EventsAsync(world.Database)).Single(static message => message.Type == nameof(ExportCompletedV1));
        PunchPipelineTests.Read<ExportCompletedV1>(ended).Status.ShouldBe(ExportJobOutcome.Failed);
    }

    [Fact]
    public async Task A_generation_whose_export_another_took_back_deletes_its_files_and_leaves_the_export_to_the_other()
    {
        await using var world = await WorldAsync();
        var job = await RequestAsync(world.Database, coordinates: false);

        // While this generation reads its template, a worker that restarted takes the export back (a new row version).
        world.Templates.WhileFinding = async () =>
        {
            await using var other = world.Database.Services.CreateAsyncScope();
            (await other.ServiceProvider.GetRequiredService<IDispatcher>().Send(new StartExportGenerationCommand(job), Token)).IsSuccess.ShouldBeTrue();
        };

        await RunAsync(world.Database, job);

        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Running), "the other generation writes it");
        (await FilesAsync(world.Database, job)).ShouldBeEmpty();
        (await BlobsAsync(world.Container)).ShouldBeEmpty("the files of the generation that lost it are nobody's");
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(static message => message.Type == nameof(ExportCompletedV1));
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(
            static message => message.Type == nameof(RegisterPublicVerificationV1), "the code of a package that is nobody's is never registered");
    }

    [Fact]
    public async Task A_completion_that_rolls_back_registers_no_code_and_the_one_that_commits_registers_its_own_once()
    {
        await using var world = await WorldAsync();
        var job = await RequestAsync(world.Database, coordinates: false);
        byte[] generation;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            generation = (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new StartExportGenerationCommand(job), Token)).Value!.RowVersion;
        }

        // The command is already in the buffer of the outbox when SQL Server refuses the file (a path out of the form of CK_ExportFile_BlobPath): the
        // transaction rolls back, and with it the registration of the code (BLK-F1-031 part 31d).
        var cutoff = ExportCutoffs.Json(Now, new Dictionary<EmployeeId, ChainCut>());
        var refused = new CompleteExportGenerationCommand(
            job, generation, [new StoredExportFile($"paquete-probatorio-{job:D}.zip", "not-a-path", "application/zip", new byte[32], 1)], 0, cutoff,
            SHA256.HashData("refused"u8), "export-signing-v1", "AAAA-BBBB-CCCC", Now, "Comercial del Norte, S.A. de C.V.");
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            await Should.ThrowAsync<DbUpdateException>(() => scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(refused, Token));
        }

        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Running));
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(
            static message => message.Type == nameof(RegisterPublicVerificationV1) || message.Type == nameof(ExportCompletedV1));

        // The same generation with its file in form completes, and registers its own code, once.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(refused with { Files = [], VerificationCode = "DDDD-EEEE-FFFF" }, Token))
                .IsSuccess.ShouldBeTrue();
        }

        var registered = (await PunchPipelineTests.EventsAsync(world.Database)).Where(static message => message.Type == nameof(RegisterPublicVerificationV1));
        PunchPipelineTests.Read<RegisterPublicVerificationV1>(registered.ShouldHaveSingleItem()).Code.ShouldBe("DDDD-EEEE-FFFF");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_completion_whose_answer_is_lost_keeps_its_files_when_it_committed_and_otherwise_deletes_them_and_is_retried(bool committed)
    {
        await using var world = await WorldAsync();
        world.Faults.LostCompletion = committed ? LostAnswer.AfterCommit : LostAnswer.BeforeCommit;
        var job = await RequestAsync(world.Database, coordinates: false);

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            var generation = scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(job, lastAttempt: false, Token);
            if (committed)
            {
                await generation;
            }
            else
            {
                await Should.ThrowAsync<IOException>(generation);
            }
        }

        var export = await ExportAsync(world.Database, job);
        var files = await FilesAsync(world.Database, job);
        var blobs = await BlobsAsync(world.Container);
        if (committed)
        {
            // The export is completed and announced: every row names a blob that is there, and nothing is left to retry.
            export.Status.ShouldBe(nameof(ExportJobStatus.Completed));
            files.Count.ShouldBe(1);
            blobs.Keys.ShouldBe(files.Select(static file => file.BlobPath), ignoreOrder: true, "the files of a completed export are never deleted");
            (await PunchPipelineTests.EventsAsync(world.Database)).Count(static message => message.Type == nameof(ExportCompletedV1)).ShouldBe(1);
            (await PunchPipelineTests.EventsAsync(world.Database)).Count(static message => message.Type == nameof(RegisterPublicVerificationV1)).ShouldBe(1);
        }
        else
        {
            export.Status.ShouldBe(nameof(ExportJobStatus.Running), "the retry takes it back");
            files.ShouldBeEmpty();
            blobs.ShouldBeEmpty("the files of an attempt that did not complete are nobody's");
            (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(static message => message.Type == nameof(RegisterPublicVerificationV1));
        }
    }

    [Fact]
    public async Task A_completion_whose_manifest_is_out_of_form_is_refused_and_the_export_stays_running_and_unchanged()
    {
        await using var world = await WorldAsync();
        var job = await RequestAsync(world.Database, coordinates: false);
        byte[] generation;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            generation = (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new StartExportGenerationCommand(job), Token)).Value!.RowVersion;
        }

        var before = await ExportAsync(world.Database, job);
        var valid = new CompleteExportGenerationCommand(
            job, generation, [], 0, ExportCutoffs.Json(Now, new Dictionary<EmployeeId, ChainCut>()), new byte[32], "export-signing-v1", "V7Q2-K9M4-XP3D", Now, null);

        // A SHA-256 of 31 bytes, a kid out of form and a code with a letter Crockford's base32 does not have (U): each refused before the row is read.
        CompleteExportGenerationCommand[] refusals =
            [valid with { ManifestSha256 = new byte[31] }, valid with { ManifestKid = "foo" }, valid with { VerificationCode = "V7Q2-K9M4-XP3U" }];
        foreach (var refused in refusals)
        {
            using (TenantScope.Begin(TestDatabase.TenantA))
            {
                await using var scope = world.Database.Services.CreateAsyncScope();
                await Should.ThrowAsync<ExportCompletionRefusedException>(() => scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(refused, Token));
            }

            var after = await ExportAsync(world.Database, job);
            (after.Status, after.CompletedAtUtc, after.RowCount, after.CutoffJson, after.ManifestSha256, after.ManifestKid, after.VerificationCode, after.UpdatedAtUtc)
                .ShouldBe((nameof(ExportJobStatus.Running), null, null, before.CutoffJson, null, null, null, before.UpdatedAtUtc));
            after.RowVersion.ShouldBe(before.RowVersion, "the row is not written");
            (await FilesAsync(world.Database, job)).ShouldBeEmpty();
            (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(static message => message.Type == nameof(ExportCompletedV1));
        }

        // The same completion with every value in form completes it: the refusals were for the values only.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(valid, Token)).IsSuccess.ShouldBeTrue();
        }

        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_package_whose_kid_is_out_of_form_fails_the_export_at_once_without_a_retry_and_leaves_no_blob(bool refusedByTheCompletion)
    {
        await using var world = await WorldAsync();

        // The signer names a kid out of form (the writer refuses it when it writes manifest.jws), or the package is whole and committed and its
        // completion carries one (the handler refuses it): either way the same package fails again, so not even an attempt before the last one retries.
        if (refusedByTheCompletion)
        {
            world.Faults.CompletionKid = "foo";
        }
        else
        {
            world.Signer.Kid = "foo";
        }

        var job = await RequestAsync(world.Database, coordinates: false);

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(job, lastAttempt: false, Token);
        }

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.ErrorCode, export.ManifestKid, export.ManifestSha256, export.VerificationCode)
            .ShouldBe((nameof(ExportJobStatus.Failed), ExportGenerationErrors.GenerationFailed, null, null, null));
        (await FilesAsync(world.Database, job)).ShouldBeEmpty();
        (await BlobsAsync(world.Container)).ShouldBeEmpty("the package of a refused completion is deleted, and a refused signature is never committed");
        var ended = (await PunchPipelineTests.EventsAsync(world.Database)).Single(static message => message.Type == nameof(ExportCompletedV1));
        PunchPipelineTests.Read<ExportCompletedV1>(ended).Status.ShouldBe(ExportJobOutcome.Failed);
    }

    [Fact]
    public async Task A_transient_failure_reading_the_template_is_retried_and_only_a_definition_that_no_longer_fits_fails_the_export_at_once()
    {
        await using var world = await WorldAsync();
        // Without a retrying strategy, EF Core wraps a transient failure of SQL (a failover, throttling) in an InvalidOperationException.
        world.Templates.Failure = new InvalidOperationException("An exception has been raised that is likely due to a transient failure.", new TimeoutException());
        var job = await RequestAsync(world.Database, coordinates: false);

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            await Should.ThrowAsync<InvalidOperationException>(
                () => scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(job, lastAttempt: false, Token));
        }

        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Running), "Hangfire retries it");
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(static message => message.Type == nameof(ExportCompletedV1));

        // A stored definition that no longer fits the vocabulary fails it at once, before the last attempt: generating it again fails again.
        world.Templates.Failure = new AuthorityExportTemplateUnfitException();
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(job, lastAttempt: false, Token);
        }

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.ErrorCode).ShouldBe((nameof(ExportJobStatus.Failed), ExportGenerationErrors.TemplateNotFound));
    }

    [Fact]
    public async Task A_worker_that_stops_while_the_package_is_signed_leaves_the_export_running_even_on_the_last_attempt_and_nothing_in_the_container()
    {
        await using var world = await WorldAsync();
        var job = await RequestAsync(world.Database, coordinates: false);
        using var stop = new CancellationTokenSource();
        world.Signer.WhileSigning = stop.Cancel;

        // The worker stops once every file of the package is written, while its manifest is signed: the upload is never committed, and the export waits
        // for the restart, which Hangfire runs again, instead of failing on its last attempt.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            await Should.ThrowAsync<OperationCanceledException>(
                () => scope.ServiceProvider.GetRequiredService<GenerateExportJob>().GenerateAsync(job, lastAttempt: true, stop.Token));
        }

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.ErrorCode, export.VerificationCode).ShouldBe((nameof(ExportJobStatus.Running), null, null));
        (await FilesAsync(world.Database, job)).ShouldBeEmpty();
        (await BlobsAsync(world.Container)).ShouldBeEmpty("a package that was not whole is never committed");
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(static message => message.Type == nameof(ExportCompletedV1));

        // After the restart it is generated again, from a new cut.
        world.Signer.WhileSigning = null;
        await RunAsync(world.Database, job);
        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
        (await BlobsAsync(world.Container)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_worker_whose_clock_is_behind_the_request_completes_the_export_at_the_request_and_keeps_its_files_7_days_from_it()
    {
        // The worker reads a minute before the request: the start is the request (as SQL gives it back) and the completion is not before the start.
        var clock = new FieldEncryptionTests.MutableClock(Now - Duration.FromMinutes(1));
        await using var world = await WorldAsync(clock: clock);

        // Seeded with another expiry, so the 7 days from the request are only there if the completion writes them (review of #427).
        var job = await RequestAsync(world.Database, coordinates: false, expires: RequestedAt.AddDays(1));

        await RunAsync(world.Database, job);

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.StartedAtUtc, export.CompletedAtUtc, export.ExpiresAtUtc)
            .ShouldBe((nameof(ExportJobStatus.Completed), RequestedAt, RequestedAt, RequestedAt.AddDays(7)));
        (await BlobsAsync(world.Container)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_cancelled_export_is_not_generated()
    {
        await using var world = await WorldAsync();
        var job = await RequestAsync(world.Database, coordinates: false, status: ExportJobStatus.Cancelled);

        await RunAsync(world.Database, job);

        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Cancelled));
        world.Sources.TimeTracking.Asked.ShouldBeEmpty("nothing is read");
        (await BlobsAsync(world.Container)).ShouldBeEmpty();
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldNotContain(static message => message.Type == nameof(ExportCompletedV1));
    }

    [Fact]
    [Trait("TST", "TST-051")]
    public async Task A_request_reaches_the_queue_exports_whose_own_server_of_at_most_two_workers_generates_it_inside_its_tenant()
    {
        await using var world = await WorldAsync(jobServer: true);
        var job = await RequestAsync(world.Database, coordinates: false);

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<IntegrationEventRegistry>().HandlersOf(typeof(ExportRequestedV1)).ShouldBe([typeof(ExportRequestedConsumer)]);
            await scope.ServiceProvider.GetRequiredService<ExportRequestedConsumer>()
                .HandleAsync(new ExportRequestedV1(job), new IntegrationEventContext(Guid.CreateVersion7(), TestDatabase.TenantA, Now), Token);
        }

        var monitoring = world.Database.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
        var enqueued = monitoring.EnqueuedJobs(JornadaQueues.Exports, 0, 10).ShouldHaveSingleItem();
        (enqueued.Value.Job.Type, enqueued.Value.Job.Method.Name).ShouldBe((typeof(GenerateExportJob), nameof(GenerateExportJob.RunAsync)));
        var retry = JobFilterProviders.Providers.GetFilters(enqueued.Value.Job).Select(static filter => filter.Instance).OfType<AutomaticRetryAttribute>()
            .ShouldHaveSingleItem("its own retries replace the global ones");
        retry.Attempts.ShouldBe(GenerateExportJob.Retries);
        retry.DelaysInSeconds.ShouldBe(RetryDelays);

        var servers = world.Database.Services.GetServices<IHostedService>().Where(static service => service is not OutboxDispatcher).ToList();
        foreach (var server in servers)
        {
            await server.StartAsync(Token);
        }

        try
        {
            (await WaitForFinalStateAsync(monitoring, enqueued.Key)).ShouldBe("Succeeded");
            var everyOther = string.Join(',', JornadaQueues.All.Where(static queue => queue is not (JornadaQueues.Exports or JornadaQueues.Imports)));
            monitoring.Servers().Select(static server => (string.Join(',', server.Queues), server.WorkersCount))
                .ShouldBe([(everyOther, 5), (JornadaQueues.Exports, 2), (JornadaQueues.Imports, 2)], ignoreOrder: true);
        }
        finally
        {
            foreach (var server in Enumerable.Reverse(servers))
            {
                await server.StopAsync(CancellationToken.None);
            }
        }

        (await ExportAsync(world.Database, job)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
        (await FilesAsync(world.Database, job)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_export_keeps_its_files_7_days_and_then_the_daily_cleanup_deletes_them_and_expires_it_keeping_its_rows()
    {
        // A, completed now; B, completed a day later (05 §11.4: each keeps its files 7 days from its completion).
        var clock = new FieldEncryptionTests.MutableClock(Now);
        await using var world = await WorldAsync(clock: clock);
        var first = await RequestAsync(world.Database, coordinates: false);
        await RunAsync(world.Database, first);
        clock.Now = Now + Duration.FromDays(1);
        var second = await RequestAsync(world.Database, coordinates: false);
        await RunAsync(world.Database, second);
        var firstFiles = await FilesAsync(world.Database, first);
        var secondFiles = await FilesAsync(world.Database, second);
        (await BlobsAsync(world.Container)).Count.ShouldBe(2);

        // A millisecond before A expires, nothing is due.
        clock.Now = Now + Duration.FromDays(7) - Duration.FromMilliseconds(1);
        (await ExpireAsync(world.Database)).ShouldBe(0);
        (await BlobsAsync(world.Container)).Count.ShouldBe(2);
        (await ExportAsync(world.Database, first)).Status.ShouldBe(nameof(ExportJobStatus.Completed));

        // When A expires, the cleanup deletes its package and expires it; its rows stay, with the name and the hash of the file. B is untouched.
        clock.Now = Now + Duration.FromDays(7);
        (await ExpireAsync(world.Database)).ShouldBe(1);
        var expired = await ExportAsync(world.Database, first);
        (expired.Status, expired.UpdatedAtUtc, expired.UpdatedByUserId).ShouldBe((nameof(ExportJobStatus.Expired), NowInRow.AddDays(7), null));
        (await FilesAsync(world.Database, first)).Select(static file => (file.BlobPath, Convert.ToHexString(file.Sha256)))
            .ShouldBe(firstFiles.Select(static file => (file.BlobPath, Convert.ToHexString(file.Sha256))));
        (await BlobsAsync(world.Container)).Keys.ShouldBe(secondFiles.Select(static file => file.BlobPath), ignoreOrder: true);
        (await ExportAsync(world.Database, second)).Status.ShouldBe(nameof(ExportJobStatus.Completed));

        // Running it again (a retry, or the next day before B expires) finds nothing.
        (await ExpireAsync(world.Database)).ShouldBe(0);
        (await BlobsAsync(world.Container)).Count.ShouldBe(1);

        // The day after, B expires too; a file already gone (the lifecycle policy of the container) does not stop it.
        await world.Container.DeleteBlobAsync(secondFiles[0].BlobPath, cancellationToken: Token);
        clock.Now = Now + Duration.FromDays(8);
        (await ExpireAsync(world.Database)).ShouldBe(1);
        (await ExportAsync(world.Database, second)).Status.ShouldBe(nameof(ExportJobStatus.Expired));
        (await BlobsAsync(world.Container)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_daily_cleanup_of_a_tenant_neither_expires_nor_deletes_the_expired_exports_of_another_tenant()
    {
        // An export of A and one of B, both completed now, with their files in the same container (SEC-002, TST-051; finding of the review of #310).
        var clock = new FieldEncryptionTests.MutableClock(Now);
        await using var world = await WorldAsync(clock: clock);
        var ours = await RequestAsync(world.Database, coordinates: false);
        await RunAsync(world.Database, ours);
        var theirs = await RequestAsync(world.Database, coordinates: false, tenant: TestDatabase.TenantB);
        await RunAsync(world.Database, theirs, TestDatabase.TenantB);
        var theirFiles = await FilesAsync(world.Database, theirs, TestDatabase.TenantB);
        theirFiles.Count.ShouldBe(1);
        foreach (var file in theirFiles)
        {
            file.BlobPath.ShouldStartWith($"{TestDatabase.TenantB.Value:D}/{theirs:D}/");
        }

        (await BlobsAsync(world.Container)).Count.ShouldBe(2);

        // When both are due, the cleanup of A expires and deletes only its own; the export of B stays completed, with its rows and its files.
        clock.Now = Now + Duration.FromDays(7);
        (await ExpireAsync(world.Database)).ShouldBe(1);
        (await ExportAsync(world.Database, ours)).Status.ShouldBe(nameof(ExportJobStatus.Expired));
        var untouched = await ExportAsync(world.Database, theirs, TestDatabase.TenantB);
        (untouched.Status, untouched.UpdatedByUserId).ShouldBe((nameof(ExportJobStatus.Completed), null));
        (await FilesAsync(world.Database, theirs, TestDatabase.TenantB)).Select(static file => (file.BlobPath, Convert.ToHexString(file.Sha256)))
            .ShouldBe(theirFiles.Select(static file => (file.BlobPath, Convert.ToHexString(file.Sha256))));
        (await BlobsAsync(world.Container)).Keys.ShouldBe(theirFiles.Select(static file => file.BlobPath), ignoreOrder: true);

        // Only the cleanup of B, inside B, expires it.
        (await ExpireAsync(world.Database, TestDatabase.TenantB)).ShouldBe(1);
        (await ExportAsync(world.Database, theirs, TestDatabase.TenantB)).Status.ShouldBe(nameof(ExportJobStatus.Expired));
        (await BlobsAsync(world.Container)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RNF_012_the_export_of_one_worker_for_a_year_is_measured_from_the_queue_to_its_files()
    {
        // 10 BLK-F1-029 and RNF-012: "1 trabajador × 1 año ≤ 30 s (informativo)". A workday of 09:00 to 18:00 in Monterrey (UTC−6) each weekday of the
        // year that ends on the day of the request, with its two punches, of Ana alone. It writes the time in the output of the test and asserts only that
        // the export completed with every row, because the machine of CI is not the one of production (as RNF-004, PunchLatencyTests); the sources are the
        // doubles of the contracts of 29f, so what is measured is the generation, its files and its rows, and TST-104 (BLK-F3-002) measures the rest.
        await using var world = await WorldAsync();
        var from = new LocalDate(2026, 7, 15);
        var to = new LocalDate(2027, 7, 14);
        var seq = AnaHead.LastSeq;
        var workdays = 1;
        for (var day = from; day <= to; day = day.PlusDays(1))
        {
            if (day.DayOfWeek is IsoDayOfWeek.Saturday or IsoDayOfWeek.Sunday || day == new LocalDate(2027, 3, 3))
            {
                continue;
            }

            var start = day.At(new LocalTime(15, 0)).InUtc().ToInstant();
            var end = start + Duration.FromHours(9);
            var clockIn = ExportFacts.Punch(Employer, Monterrey, start, Mty, Mty, seq: ++seq);
            var clockOut = ExportFacts.Punch(Employer, Monterrey, end, Mty, Mty, PunchTypeCode.ClockOut, seq: ++seq);
            world.Sources.TimeTracking.Add(Ana, clockIn);
            world.Sources.TimeTracking.Add(Ana, clockOut);
            world.Sources.Attendance.Add(Ana, ExportFacts.Workday(day, Employer, Monterrey, Mty, start, end, [clockIn.Punch.PunchId, clockOut.Punch.PunchId]));
            workdays++;
        }

        world.Sources.Ledger.Heads[Ana] = new ChainCut(seq, SHA256.HashData("ana, a year"u8));
        var job = await RequestAsync(world.Database, coordinates: false, from: from, to: to, employees: [Ana.Value]);

        var started = Stopwatch.GetTimestamp();
        await RunAsync(world.Database, job);
        var took = Stopwatch.GetElapsedTime(started);

        var export = await ExportAsync(world.Database, job);
        (export.Status, export.RowCount).ShouldBe(
            (nameof(ExportJobStatus.Completed), (3 * workdays) + 2), "each workday, its two punches, the worker and their row without agreement");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"RNF-012 authority export of 1 worker × 1 year: {workdays} workdays, {2 * workdays} punches, {export.RowCount} rows in "
            + $"{took.TotalMilliseconds:F0} ms (budget 30 s, informative)");
    }

    // Ana since 2020 and Beto, who left on 15 March, in Monterrey; a workday and a punch of each; their chains; the template; a container of their own.
    private async Task<World> WorldAsync(bool jobServer = false, IClock? clock = null)
    {
        var profile = new EmployerProfile(Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1", [new(Guid.CreateVersion7(), "Y9876543210", Monterrey, true)]);
        var sources = new ExportSources(profile);
        sources.Organization.Labels[Monterrey] = new WorkSiteLabel(Monterrey, "MTY", "Planta Monterrey");
        sources.Add(
            new EmployerEmployment(Ana, Guid.CreateVersion7(), "001", new LocalDate(2020, 1, 1), null, [new(Monterrey, Mty, new LocalDate(2020, 1, 1), null)]),
            "Ana Torres");
        sources.Add(
            new EmployerEmployment(Beto, Guid.CreateVersion7(), "002", new LocalDate(2021, 5, 1), new LocalDate(2027, 3, 15),
                [new(Monterrey, Mty, new LocalDate(2021, 5, 1), new LocalDate(2027, 3, 16))]),
            "Beto Ruiz");

        var clockIn = ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 3, 3, 15, 0), Tij, Mty,
            coordinates: new PunchCoordinates(25.6866m, -100.3161m, 12, false, false), seq: 1);
        var clockOut = ExportFacts.Punch(Employer, Monterrey, Instant.FromUtc(2027, 3, 4, 0, 0), Mty, Mty, PunchTypeCode.ClockOut, seq: 2);
        sources.TimeTracking.Add(Ana, clockIn);
        sources.TimeTracking.Add(Ana, clockOut);
        sources.Attendance.Add(Ana, ExportFacts.Workday(
            new LocalDate(2027, 3, 3), Employer, Monterrey, Mty, Instant.FromUtc(2027, 3, 3, 15, 0), Instant.FromUtc(2027, 3, 4, 0, 0),
            [clockIn.Punch.PunchId, clockOut.Punch.PunchId]));
        sources.Attendance.Add(Beto, ExportFacts.Workday(
            new LocalDate(2027, 3, 10), Employer, Monterrey, Mty, Instant.FromUtc(2027, 3, 10, 14, 0), Instant.FromUtc(2027, 3, 10, 22, 0)));
        sources.Ledger.Heads[Ana] = AnaHead;
        sources.Ledger.Heads[Beto] = BetoHead;

        var templates = new TemplatesDouble();
        templates.Versions[Template] = new AuthorityExportTemplate(Template, "STPS-JORNADAS", 1, ExportSources.EveryField);
        var faults = new Faults();
        var evidence = new EvidenceDouble();
        var signing = new ManifestSigningOptions { ActiveKey = "export-signing-v1" };
        signing.PublishedKeys.Add("export-signing-v1");
        var keys = new LocalManifestKeys(signing);
        var signer = new StoppableSigner(keys);
        var container = await azurite.NewContainerAsync();
        var database = await TestDatabase.CreateAsync(sql, withReporting: true, withOutbox: true, withJobs: jobServer, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddReportingModule();
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock ?? new FixedClock(Now)));
            services.AddSingleton<IOrganizationQueries>(sources.Organization);
            services.AddSingleton<IAttendanceQueries>(sources.Attendance);
            services.AddSingleton<ITimeTrackingQueries>(sources.TimeTracking);
            services.AddSingleton<ICorrectionExportQueries>(sources.Corrections);
            services.AddSingleton<IIntegrityLedger>(sources.Ledger);
            services.AddSingleton<IIntegrityEvidence>(evidence);
            services.AddSingleton<IAgreementEvidence>(sources.Agreements);
            services.AddSingleton<IManifestSigner>(signer);
            services.AddSingleton<IAuthorityExportTemplates>(templates);
            services.AddUnusedExportServices();
            if (jobServer)
            {
                services.AddJornadaJobServer(static options =>
                {
                    options.WorkerCount = 5;
                    options.SchedulePollingInterval = TimeSpan.FromSeconds(1);
                });
            }
            else
            {
                services.AddUnusedHangfire();
            }

            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA));

            // The store of the worker (AddJornadaExportFiles) over the container of the test, before the worker of Reporting, which generates only with it.
            services.AddScoped<IExportBlobStore>(provider => new BlobExportStore(container, provider.GetRequiredService<ITenantContext>(), blockSize: 64));
            services.AddReportingWorker();

            // The dispatcher of each scope, which loses the answer of a completion when a test says so (Faults).
            var dispatcher = services.Single(static service => service.ServiceType == typeof(IDispatcher));
            services.Replace(ServiceDescriptor.Scoped<IDispatcher>(provider =>
                new FaultyDispatcher((IDispatcher)ActivatorUtilities.CreateInstance(provider, dispatcher.ImplementationType!), faults)));
        });
        return new World(database, container, sources, evidence, keys, signer, templates, faults);
    }

    // An export for the authority as RequestAuthorityExportHandler writes it (part 29e-1), of March and the work site of Monterrey unless told otherwise.
    private static async Task<Guid> RequestAsync(
        TestDatabase database,
        bool coordinates,
        ExportJobStatus status = ExportJobStatus.Queued,
        TenantId? tenant = null,
        LocalDate? from = null,
        LocalDate? to = null,
        Guid[]? employees = null,
        DateTime? expires = null)
    {
        var justification = coordinates ? "La inspección pide dónde se marcó" : null;
        var request = new AuthorityExportRequest(
            Employer, employees is null ? [Monterrey] : [], employees ?? [], from ?? new LocalDate(2027, 3, 1), to ?? new LocalDate(2027, 3, 31),
            ExportReasonCode.Inspection, "Orden 12/2027", coordinates, false, justification);
        var job = new ExportJob
        {
            Id = Guid.CreateVersion7(),
            Kind = nameof(ExportKind.Authority),
            Status = status.ToString(),
            FiltersJson = RequestAuthorityExportHandler.Filters(request).ToJsonString(),
            TemplateId = Template,
            ReasonCode = nameof(ExportReasonCode.Inspection),
            Reference = "Orden 12/2027",
            IncludeSensitive = coordinates,
            SensitiveJustification = justification,
            RequestedByUserId = Requester,
            RequestedAtUtc = RequestedAt,
            ExpiresAtUtc = expires ?? RequestedAt.AddDays(7),
            CreatedAtUtc = RequestedAt,
            CreatedByUserId = Requester,
        };

        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        context.ExportJobs.Add(job);
        await context.SaveChangesAsync(Token);
        return job.Id;
    }

    // As Hangfire runs it, inside its tenant (TenantJobFilter); without a context of Hangfire it is the last attempt.
    private static async Task RunAsync(TestDatabase database, Guid job, TenantId? tenant = null)
    {
        var current = tenant ?? TestDatabase.TenantA;
        using var tenantScope = TenantScope.Begin(current);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GenerateExportJob>().RunAsync(current, job, null, Token);
    }

    // As Hangfire runs the cleanup of a tenant, inside it (TenantJobFilter).
    private static async Task<int> ExpireAsync(TestDatabase database, TenantId? tenant = null)
    {
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ExpiredExportsJob>().ExpireAsync(Token);
    }

    private static async Task<ExportJob> ExportAsync(TestDatabase database, Guid job, TenantId? tenant = null)
    {
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().ExportJobs.AsNoTracking().SingleAsync(export => export.Id == job, Token);
    }

    private static async Task<List<ExportFile>> FilesAsync(TestDatabase database, Guid job, TenantId? tenant = null)
    {
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().ExportFiles.AsNoTracking()
            .Where(file => file.ExportJobId == job).OrderBy(static file => file.FileName).ToListAsync(Token);
    }

    // Every blob of the container with its bytes and its type.
    private static async Task<Dictionary<string, (byte[] Content, string ContentType)>> BlobsAsync(BlobContainerClient container)
    {
        var blobs = new Dictionary<string, (byte[], string)>(StringComparer.Ordinal);
        await foreach (var item in container.GetBlobsAsync(cancellationToken: Token))
        {
            var download = (await container.GetBlobClient(item.Name).DownloadContentAsync(Token)).Value;
            blobs[item.Name] = (download.Content.ToArray(), download.Details.ContentType);
        }

        return blobs;
    }

    // A file of datos/ in the package, the single file of the export.
    private static byte[] Data(Dictionary<string, (byte[] Content, string ContentType)> blobs, List<ExportFile> files, string fileName) =>
        Package(blobs[files.ShouldHaveSingleItem().BlobPath].Content)[$"datos/{fileName}"];

    // The letter of the column at an index (the keys of a row MiniExcel reads back), up to Z.
    private static string Column(int index) => ((char)('A' + index)).ToString();

    // Every entry of a package with its bytes, as System.IO.Compression reads them.
    private static Dictionary<string, byte[]> Package(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            using var content = entry.Open();
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            entries.Add(entry.FullName, copy.ToArray());
        }

        return entries;
    }

    private static async Task<string> WaitForFinalStateAsync(IMonitoringApi monitoring, string jobId)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(60);
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var state = monitoring.JobDetails(jobId)?.History.FirstOrDefault()?.StateName;
            if (state is "Succeeded" or "Failed" or "Deleted")
            {
                return state;
            }

            await Task.Delay(100, Token);
        }

        return "Timeout";
    }

    private sealed record World(
        TestDatabase Database,
        BlobContainerClient Container,
        ExportSources Sources,
        EvidenceDouble Evidence,
        LocalManifestKeys Keys,
        StoppableSigner Signer,
        TemplatesDouble Templates,
        Faults Faults) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Database.DisposeAsync();
            Keys.Dispose();
        }
    }

    /// <summary>The catalogue of templates as Reporting reads it (part 29c-1), with a hook while a version is read and a failure of the read.</summary>
    private sealed class TemplatesDouble : IAuthorityExportTemplates
    {
        public Dictionary<Guid, AuthorityExportTemplate> Versions { get; } = [];

        public Func<Task>? WhileFinding { get; set; }

        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<AuthorityExportTemplateChoice>> GetChoicesAsync(LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async Task<AuthorityExportTemplate?> FindAsync(Guid id, CancellationToken cancellationToken)
        {
            if (WhileFinding is { } hook)
            {
                WhileFinding = null;
                await hook();
            }

            return Failure is { } failure ? throw failure : Versions.GetValueOrDefault(id);
        }
    }

    /// <summary>
    /// The signer of the platform (<see cref="LocalManifestKeys"/>), during whose signature the worker stops when a test says so, and which names another
    /// kid in its signature when a test says so.
    /// </summary>
    private sealed class StoppableSigner(LocalManifestKeys keys) : IManifestSigner
    {
        public Action? WhileSigning { get; set; }

        public string? Kid { get; set; }

        public async Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken)
        {
            WhileSigning?.Invoke();
            var signature = await keys.SignAsync(manifest, cancellationToken);
            return Kid is { } kid ? signature with { Kid = kid } : signature;
        }
    }

    /// <summary>Where the answer of a completion is lost: nowhere, before its commit, or after it.</summary>
    private enum LostAnswer
    {
        None,
        BeforeCommit,
        AfterCommit,
    }

    private sealed class Faults
    {
        public LostAnswer LostCompletion { get; set; }

        /// <summary>The kid a completion carries to its handler instead of its own, when a test says so.</summary>
        public string? CompletionKid { get; set; }
    }

    /// <summary>
    /// The dispatcher of a scope, which cuts the connection of a completion before or after its commit, or gives the handler a completion with another
    /// kid, when a test says so.
    /// </summary>
    private sealed class FaultyDispatcher(IDispatcher inner, Faults faults) : IDispatcher
    {
        public async Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken)
        {
            if (command is CompleteExportGenerationCommand completion && faults.CompletionKid is { } kid)
            {
                return await inner.Send((ICommand<TResult>)(object)(completion with { ManifestKid = kid }), cancellationToken);
            }

            if (command is not CompleteExportGenerationCommand || faults.LostCompletion == LostAnswer.None)
            {
                return await inner.Send(command, cancellationToken);
            }

            if (faults.LostCompletion == LostAnswer.BeforeCommit)
            {
                throw new IOException("The connection was cut before the commit.");
            }

            (await inner.Send(command, cancellationToken)).IsSuccess.ShouldBeTrue("the completion committed");
            throw new IOException("The connection was cut after the commit.");
        }

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => inner.Query(query, cancellationToken);
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
