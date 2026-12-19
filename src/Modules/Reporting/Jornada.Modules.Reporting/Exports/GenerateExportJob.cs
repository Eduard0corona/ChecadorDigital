using Hangfire;
using Hangfire.Server;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>The jobs that generate the exports of a tenant (<see cref="GenerateExportJob"/>).</summary>
internal interface IExportGenerationJobs
{
    /// <summary>Enqueues the generation of an export.</summary>
    /// <param name="tenant">The tenant of the export.</param>
    /// <param name="exportId">The export.</param>
    void Enqueue(TenantId tenant, Guid exportId);
}

/// <summary>
/// The jobs on Hangfire, in the queue <c>exports</c> (05 §9.2, ADR-019), each with its <see cref="TenantId"/> as argument (<see cref="TenantJobFilter"/>).
/// </summary>
internal sealed class HangfireExportGenerationJobs(IBackgroundJobClient client) : IExportGenerationJobs
{
    public void Enqueue(TenantId tenant, Guid exportId) =>
        client.Enqueue<GenerateExportJob>(JornadaQueues.Exports, job => job.RunAsync(tenant, exportId, null, CancellationToken.None));
}

/// <summary>
/// Gives each export requested to the queue <c>exports</c> (<see cref="ExportRequestedV1"/>, BLK-F1-029 part 29g-3). The job decides whether there is
/// something to generate: a delivery repeated enqueues a job that takes the export back while it is <c>Running</c> (the earlier generation then deletes
/// its files) and does nothing once it is finished or cancelled.
/// </summary>
internal sealed class ExportRequestedConsumer(IExportGenerationJobs jobs) : IIntegrationEventConsumer<ExportRequestedV1>
{
    public Task HandleAsync(ExportRequestedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        jobs.Enqueue(context.TenantId, integrationEvent.ExportId);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Generates an export in the queue <c>exports</c> (05 §9.2 and §11.4, ADR-019; BLK-F1-029 part 29g-3), inside its tenant (<c>TenantJobFilter</c>). It
/// takes the export (<see cref="StartExportGenerationCommand"/>), writes its evidence package (05 §5.7, 04 REP-028; BLK-F1-030 part 30d-2) as one ZIP to
/// the container <c>exports</c> (<see cref="EvidencePackageWriter"/>, which reads the template files, the cut and the evidence of Integrity in one
/// <c>SNAPSHOT</c> read and signs the manifest; <see cref="IExportBlobStore"/>), and then completes it with that single file, its SHA-256, its cut, the
/// SHA-256 of its manifest, the key that signed it, its code of verification and <see cref="ExportCompletedV1"/> in one transaction
/// (<see cref="CompleteExportGenerationCommand"/>). The export of a report (BLK-F1-032 part 32i-1) is written by <see cref="ReportExportGenerator"/>, with
/// the scope of its requester resolved again, and completed with its CSV and the workers it holds (<see cref="CompleteReportExportCommand"/>), with the
/// same failures, retries and deletions; so is the package of the access of an ARCO request (BLK-F1-033 part 33i-1a, <see cref="ArcoAccessExportGenerator"/>,
/// <see cref="CompleteArcoAccessExportCommand"/>).
/// </summary>
/// <remarks>
/// <para>
/// An export that cannot be generated (<see cref="ExportGenerationException"/>: its template or its employer is gone, its filters do not read, a format
/// not written yet, a manifest that does not take the form of <c>jornada-manifest/v1</c>) fails at once with its code. Evidence that does not verify
/// (<see cref="EvidenceIntegrityException"/>: a chain, a proof or an anchor of WORM that does not hold) is an integrity incident: it fails at once with
/// <see cref="ExportGenerationErrors.EvidenceIntegrity"/>, never retried (it does not heal by itself), and is logged at <c>Critical</c> with the day and
/// the <c>seq</c> only, as <c>VerifyIntegrityJob</c> raises its alert P1 (RNF-026). Any other failure (SQL, the storage, WORM unreachable, the signer of
/// Key Vault) is retried by Hangfire <see cref="Retries"/> times, and the last one fails the export with
/// <see cref="ExportGenerationErrors.GenerationFailed"/>. Either way, the package the attempt committed is deleted (one not committed never reaches the
/// container), and whatever could not be deleted is removed by the lifecycle policy of the container (part 29i). A worker that stops leaves the export
/// <c>Running</c>, and Hangfire runs the job again after the restart: the export is taken back and generated again from a new cut, with a new code.
/// </para>
/// <para>
/// Two jobs of the same export (a delivery repeated after its job was enqueued) never write it twice: the second takes it back and generates it again
/// from a new cut, and the first finds out when it completes, because the row version it took no longer matches; it then deletes its own files.
/// <c>SUPUESTO:</c> a job does not tell an export left by a worker that stopped from one another job is still generating, so a delivery repeated during
/// a generation costs a whole generation again.
/// </para>
/// <para>
/// A completion whose answer is lost (the connection cut after the commit, the worker stopping during it) does not delete its files before it reads
/// whether the export holds them: if it does, the export is completed and the job ends; if that cannot be read, the files stay for the lifecycle policy.
/// </para>
/// <para>
/// Nothing personal is logged: only the code of the failure, the type of an exception and, for evidence that does not verify, its UTC day and its
/// <c>seq</c>; never the worker of <see cref="EvidenceIntegrityException.Employee"/>, which neither the row nor Hangfire keeps.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (30d-2): the package is one file named <c>paquete-probatorio-{folio}.zip</c> (<see cref="PackageFileName"/>), with the folio of its
/// manifest and of <c>LEEME.txt</c> and nothing personal, as <c>application/zip</c>. An <see cref="ArgumentException"/> of the writer (its manifest out of
/// form, or a request the evidence refuses) is deterministic and fails the export at once with <see cref="ExportGenerationErrors.GenerationFailed"/>; a
/// <see cref="System.Security.Cryptography.CryptographicException"/> of the signer is retried like a source, since an operator can fix the keys of Key
/// Vault within the retries.
/// </para>
/// <para>
/// A completion that refuses what the package declares of its manifest (<see cref="ExportCompletionRefusedException"/>: a SHA-256, a kid or a code out of
/// form) is deterministic too: the export fails at once with <see cref="ExportGenerationErrors.GenerationFailed"/> and its committed package is deleted,
/// without a retry. Only that type: any other failure of the completion keeps the path of a lost answer.
/// </para>
/// </remarks>
internal sealed partial class GenerateExportJob(IServiceScopeFactory scopes, ILogger<GenerateExportJob> logger)
{
    /// <summary>How many times Hangfire retries a generation that failed for something other than the export itself.</summary>
    public const int Retries = 3;

    /// <summary>How long the deletion of the files of a failed attempt may take.</summary>
    private static readonly TimeSpan DeletionTimeout = TimeSpan.FromMinutes(1);

    /// <summary>Generates the export, unless it is finished, cancelled or taken by another generation.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="exportId">The export.</param>
    /// <param name="context">What Hangfire knows of the run (its retries); null when it is enqueued.</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    // When even the failure of the export cannot be written on the last attempt, the job stays failed in Hangfire, in sight, and is not deleted.
    [AutomaticRetry(Attempts = Retries, DelaysInSeconds = [60, 300, 900], ExceptOn = [typeof(JobWithoutTenantException)])]
    public Task RunAsync(TenantId tenant, Guid exportId, PerformContext? context, CancellationToken cancellationToken) =>
        GenerateAsync(exportId, (context?.GetJobParameter<int>("RetryCount", allowStale: true) ?? Retries) >= Retries, cancellationToken);

    /// <summary>Generates the export; <paramref name="lastAttempt"/> says whether a failure that is not of the export fails it or is retried.</summary>
    /// <param name="exportId">The export.</param>
    /// <param name="lastAttempt">Whether Hangfire will not retry this run.</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    internal async Task GenerateAsync(Guid exportId, bool lastAttempt, CancellationToken cancellationToken)
    {
        var started = await SendAsync(new StartExportGenerationCommand(exportId), cancellationToken).ConfigureAwait(false);
        if (started.IsFailure)
        {
            LogNothingToGenerate(logger);
            return;
        }

        var job = started.Value!;
        var generation = job.RowVersion;
        Dictionary<string, string> paths = new(StringComparer.Ordinal);
        try
        {
            var completion = await ProduceAsync(job, paths, cancellationToken).ConfigureAwait(false);
            Result<Guid> completed;
            try
            {
                completed = await SendAsync(completion, cancellationToken).ConfigureAwait(false);
            }
            catch (ExportCompletionRefusedException refused)
            {
                // The completion refused what the package declares of its manifest before it read the row: nothing committed, and the same package is
                // refused again. Deterministic, so the export fails at once and its package is deleted, like one that cannot be generated (MINOR of #356).
                throw new ExportGenerationException("The completion of the export refused what its package declares of its manifest.", refused);
            }
            catch (Exception)
            {
                // The completion may have committed and only its answer been lost (the connection cut after the commit, the worker stopping during
                // it): its files are then the export's, and deleting them would leave rows, a SHA-256 and an ExportCompletedV1 that name nothing.
                switch (await HoldsFilesAsync(job.Id, paths.Values).ConfigureAwait(false))
                {
                    case true:
                        LogCompletedDespiteItsAnswer(logger);
                        return;
                    case null:
                        // Unknown: the files stay, and the lifecycle policy of the container removes them if no row names them (part 29i).
                        paths.Clear();
                        break;
                }

                throw;
            }

            if (completed.IsFailure)
            {
                // Taken back by another generation meanwhile: that one writes the export, and these files are nobody's.
                LogTakenBack(logger);
                await DeleteAsync(paths.Values).ConfigureAwait(false);
            }
        }
        catch (ExportGenerationException failure)
        {
            LogCannotGenerate(logger, failure.Code);
            await DeleteAsync(paths.Values).ConfigureAwait(false);
            await FailAsync(exportId, generation, failure.Code, cancellationToken).ConfigureAwait(false);
        }
        catch (EvidenceIntegrityException incident)
        {
            // An integrity incident (SEC-006, SEC-007): never retried, and the worker it names stays out of the log, the row and Hangfire.
            LogEvidenceDoesNotVerify(logger, incident.Day is { } day ? LocalDatePattern.Iso.Format(day) : null, incident.Seq);
            await DeleteAsync(paths.Values).ConfigureAwait(false);
            await FailAsync(exportId, generation, ExportGenerationErrors.EvidenceIntegrity, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The worker stops: the export stays Running, and Hangfire runs the job again after the restart.
            await DeleteAsync(paths.Values).ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (lastAttempt)
        {
            LogFailed(logger, exception.GetType().Name);
            await DeleteAsync(paths.Values).ConfigureAwait(false);
            await FailAsync(exportId, generation, ExportGenerationErrors.GenerationFailed, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogRetried(logger, exception.GetType().Name);
            await DeleteAsync(paths.Values).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// The name of the package of <paramref name="exportId"/> in the export and in its download (06 ENT-ExportFile <c>FileName</c>):
    /// <c>paquete-probatorio-{folio}.zip</c>, the folio of its manifest in lower case and nothing personal (<c>SUPUESTO</c>, 30d-2).
    /// </summary>
    /// <param name="exportId">The export: the folio of its manifest.</param>
    internal static string PackageFileName(Guid exportId) => $"paquete-probatorio-{exportId:D}.zip";

    // The template, the plan and the package: one upload, written by the evidence package writer (one SNAPSHOT read, then the signature) and committed
    // only once the ZIP is whole. Its path goes into paths before it is started, so a failure after the commit knows what to delete; an upload disposed
    // before its commit leaves nothing in the container.
    private Task<ICommand<Guid>> ProduceAsync(ExportJob job, Dictionary<string, string> paths, CancellationToken cancellationToken) => job.Kind switch
    {
        nameof(ExportKind.Authority) => ProduceAuthorityAsync(job, paths, cancellationToken),
        nameof(ExportKind.Report) => ProduceReportAsync(job, paths, cancellationToken),
        nameof(ExportKind.ArcoAccess) => ProduceArcoAccessAsync(job, paths, cancellationToken),
        _ => throw new ExportGenerationException(ExportGenerationErrors.KindNotSupported, $"Exports of kind {job.Kind} are not generated by this deployment."),
    };

    // The file of a report (BLK-F1-032 part 32i-1): the scope of its requester resolved again, the report and its CSV in one upload.
    private async Task<ICommand<Guid>> ProduceReportAsync(ExportJob job, Dictionary<string, string> paths, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<ReportExportGenerator>().ProduceAsync(job, paths, cancellationToken).ConfigureAwait(false);
        }
    }

    // The package of the access of an ARCO request (BLK-F1-033 part 33i-1a): read by Compliance in one SNAPSHOT read, then one upload.
    private async Task<ICommand<Guid>> ProduceArcoAccessAsync(ExportJob job, Dictionary<string, string> paths, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<ArcoAccessExportGenerator>().ProduceAsync(job, paths, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ICommand<Guid>> ProduceAuthorityAsync(ExportJob job, Dictionary<string, string> paths, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var services = scope.ServiceProvider;
            var template = await FindTemplateAsync(services.GetRequiredService<IAuthorityExportTemplates>(), job, cancellationToken).ConfigureAwait(false);
            var plan = AuthorityExportPlan.For(job, template.Definition)
                ?? throw new ExportGenerationException(ExportGenerationErrors.FiltersUnreadable, "The filters of the export do not read as its request wrote them.");

            // A new code for each attempt: only the one of the package that completes is kept, with the manifest that declares it.
            var request = EvidencePackageRequest.For(job, template, plan, VerificationCodes.New());
            var writer = services.GetRequiredService<EvidencePackageWriter>();
            var store = services.GetRequiredService<IExportBlobStore>();
            var fileName = PackageFileName(job.Id);
            var path = store.NewPath(job.Id);
            paths.Add(fileName, path);
            var upload = store.Start(path, EvidencePackageWriter.ContentType);
            await using (upload.ConfigureAwait(false))
            {
                WrittenEvidencePackage written;
                try
                {
                    written = await writer.WriteAsync(request, upload.Content, cancellationToken).ConfigureAwait(false);
                }
                catch (ArgumentException exception)
                {
                    // The manifest out of the form of jornada-manifest/v1, or a request the evidence refuses: the same facts fail the same way again.
                    throw new ExportGenerationException("The evidence package of the export cannot be written as jornada-manifest/v1 asks.", exception);
                }

                await upload.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new CompleteExportGenerationCommand(
                    job.Id,
                    job.RowVersion,
                    [new StoredExportFile(fileName, path, EvidencePackageWriter.ContentType, written.Sha256, written.SizeBytes)],
                    written.RowCount,
                    ExportCutoffs.Json(written.TakenAt, written.Cut),
                    written.ManifestSha256,
                    written.ManifestKid,
                    written.VerificationCode,
                    written.TakenAt,
                    written.EmployerLegalName);
            }
        }
    }

    private static async Task<AuthorityExportTemplate> FindTemplateAsync(IAuthorityExportTemplates templates, ExportJob job, CancellationToken cancellationToken)
    {
        const string Gone = "The template version of the export is not in the catalogue.";
        if (job.TemplateId is not { } id)
        {
            throw new ExportGenerationException(ExportGenerationErrors.TemplateNotFound, Gone);
        }

        try
        {
            return await templates.FindAsync(id, cancellationToken).ConfigureAwait(false)
                ?? throw new ExportGenerationException(ExportGenerationErrors.TemplateNotFound, Gone);
        }
        catch (AuthorityExportTemplateUnfitException)
        {
            // The stored definition no longer fits the vocabulary of this deployment: generating it again fails again. Only this type: EF Core wraps
            // a transient failure of SQL in an InvalidOperationException, and that one is retried like any other failure of a source.
            throw new ExportGenerationException(ExportGenerationErrors.TemplateNotFound, "The template version of the export no longer fits this deployment.");
        }
    }

    // Whether the export holds the files of this generation, that is, whether its completion committed; null when it cannot be known. It has its own
    // timeout, not the stop of the worker, which may be what cut the completion.
    private async Task<bool?> HoldsFilesAsync(Guid exportId, IEnumerable<string> paths)
    {
        var mine = paths.ToHashSet(StringComparer.Ordinal);
        if (mine.Count == 0)
        {
            return false;
        }

        try
        {
            using var timeout = new CancellationTokenSource(DeletionTimeout);
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var stored = await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().ExportFiles.AsNoTracking()
                    .Where(file => file.ExportJobId == exportId)
                    .Select(static file => file.BlobPath)
                    .ToListAsync(timeout.Token)
                    .ConfigureAwait(false);
                return stored.Exists(mine.Contains);
            }
        }
        catch (Exception exception)
        {
            LogNotKnown(logger, exception.GetType().Name);
            return null;
        }
    }

    private async Task FailAsync(Guid exportId, byte[] generation, string code, CancellationToken cancellationToken)
    {
        var failed = await SendAsync(new FailExportGenerationCommand(exportId, generation, code), cancellationToken).ConfigureAwait(false);
        if (failed.IsFailure)
        {
            LogTakenBack(logger);
        }
    }

    private async Task<Result<T>> SendAsync<T>(ICommand<T> command, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, cancellationToken).ConfigureAwait(false);
        }
    }

    // Deletes the files of an attempt that did not complete. It never throws: it runs while another exception leaves the job, and what it cannot delete
    // the lifecycle policy of the container removes (part 29i).
    private async Task DeleteAsync(IEnumerable<string> paths)
    {
        var pending = paths.ToList();
        if (pending.Count == 0)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(DeletionTimeout);
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var store = scope.ServiceProvider.GetRequiredService<IExportBlobStore>();
                foreach (var path in pending)
                {
                    await store.DeleteAsync(path, timeout.Token).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception)
        {
            LogNotDeleted(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 2901, Level = LogLevel.Information, Message = "An export has nothing to generate: it is finished, cancelled or taken by another generation.")]
    private static partial void LogNothingToGenerate(ILogger logger);

    [LoggerMessage(EventId = 2902, Level = LogLevel.Warning, Message = "An export cannot be generated ({ErrorCode}); it failed.")]
    private static partial void LogCannotGenerate(ILogger logger, string errorCode);

    [LoggerMessage(EventId = 2903, Level = LogLevel.Warning, Message = "The generation of an export failed ({ExceptionType}); Hangfire retries it.")]
    private static partial void LogRetried(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 2904, Level = LogLevel.Error, Message = "The generation of an export failed ({ExceptionType}) on its last attempt; it failed.")]
    private static partial void LogFailed(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 2905, Level = LogLevel.Warning, Message = "An export was taken back by another generation; the files of this one are deleted.")]
    private static partial void LogTakenBack(ILogger logger);

    [LoggerMessage(EventId = 2906, Level = LogLevel.Warning, Message = "The files of a failed export generation could not be deleted ({ExceptionType}); the lifecycle policy removes them.")]
    private static partial void LogNotDeleted(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 2907, Level = LogLevel.Warning, Message = "The completion of an export committed although its answer was lost; its files are kept.")]
    private static partial void LogCompletedDespiteItsAnswer(ILogger logger);

    [LoggerMessage(EventId = 2908, Level = LogLevel.Warning, Message = "Whether an export completion committed is not known ({ExceptionType}); its files are kept.")]
    private static partial void LogNotKnown(ILogger logger, string exceptionType);

    // The day and the seq only (the message of the exception names no more, and its worker never reaches a log): like the findings of VerifyIntegrityJob.
    [LoggerMessage(
        EventId = 2909,
        Level = LogLevel.Critical,
        Message = "The evidence of an export does not verify (UTC day {Day}, seq {Seq}); the export failed with ExportEvidenceIntegrity (alert P1, RNF-026).")]
    private static partial void LogEvidenceDoesNotVerify(ILogger logger, string? day, long? seq);
}
