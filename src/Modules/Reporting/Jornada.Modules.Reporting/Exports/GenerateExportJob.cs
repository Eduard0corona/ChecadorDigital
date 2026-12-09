using Hangfire;
using Hangfire.Server;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;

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
/// takes the export (<see cref="StartExportGenerationCommand"/>), reads its template and its facts in one <c>SNAPSHOT</c> transaction while it writes
/// each file to the container <c>exports</c> (<see cref="ISnapshotReader"/>, <see cref="AuthorityExportGenerator"/>, <see cref="IExportBlobStore"/>), and
/// then completes it with its files, their SHA-256, its cut and <see cref="ExportCompletedV1"/> in one transaction
/// (<see cref="CompleteExportGenerationCommand"/>).
/// </summary>
/// <remarks>
/// <para>
/// An export that cannot be generated (<see cref="ExportGenerationException"/>: its template or its employer is gone, its filters do not read, a format
/// not written yet) fails at once with its code. Any other failure (SQL, the storage) is retried by Hangfire <see cref="Retries"/> times, and the last one
/// fails the export with <see cref="ExportGenerationErrors.GenerationFailed"/>. Either way, the files the attempt committed are deleted, and whatever
/// could not be deleted is removed by the lifecycle policy of the container (part 29i). A worker that stops leaves the export <c>Running</c>, and Hangfire
/// runs the job again after the restart: the export is taken back and generated again from a new cut.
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
/// Nothing personal is logged: only the code of the failure and the type of an exception.
/// </para>
/// </remarks>
internal sealed partial class GenerateExportJob(IServiceScopeFactory scopes, IClock clock, ILogger<GenerateExportJob> logger)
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

    // The template, the plan and the files, written inside one SNAPSHOT read; the paths of the files opened go into paths as they are opened, so a
    // failure half-way knows what to delete.
    private async Task<CompleteExportGenerationCommand> ProduceAsync(ExportJob job, Dictionary<string, string> paths, CancellationToken cancellationToken)
    {
        if (job.Kind != nameof(ExportKind.Authority))
        {
            throw new ExportGenerationException(ExportGenerationErrors.KindNotSupported, $"Exports of kind {job.Kind} are not generated by this deployment.");
        }

        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var services = scope.ServiceProvider;
            var template = await FindTemplateAsync(services.GetRequiredService<IAuthorityExportTemplates>(), job, cancellationToken).ConfigureAwait(false);
            var plan = AuthorityExportPlan.For(job, template.Definition)
                ?? throw new ExportGenerationException(ExportGenerationErrors.FiltersUnreadable, "The filters of the export do not read as its request wrote them.");
            var store = services.GetRequiredService<IExportBlobStore>();
            var generator = services.GetRequiredService<AuthorityExportGenerator>();
            Instant? takenAt = null;
            var generated = await services.GetRequiredService<ISnapshotReader>().ReadAsync(
                read =>
                {
                    takenAt = clock.GetCurrentInstant();
                    return generator.GenerateAsync(plan, Open, read);
                },
                cancellationToken).ConfigureAwait(false);
            return new CompleteExportGenerationCommand(
                job.Id,
                job.RowVersion,
                [.. generated.Files.Select(file => new StoredExportFile(file.FileName, paths[file.FileName], file.ContentType, file.Sha256, file.SizeBytes))],
                generated.RowCount,
                ExportCutoffs.Json(takenAt ?? clock.GetCurrentInstant(), generated.Cut));

            IExportBlobUpload Open(string fileName, string contentType)
            {
                var path = store.NewPath(job.Id);
                paths.Add(fileName, path);
                return store.Start(path, contentType);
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
}
