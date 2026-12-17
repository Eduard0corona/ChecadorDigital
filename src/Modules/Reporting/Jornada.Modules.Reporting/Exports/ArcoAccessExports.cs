using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Contracts.Exports;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>What an export of kind <c>ArcoAccess</c> keeps in <c>FiltersJson</c> (BLK-F1-033 part 33i-1a): the ARCO request whose access it delivers.</summary>
internal static class ArcoAccessExportRequest
{
    private const string ArcoRequestIdField = "arcoRequestId";

    /// <summary>The filters of the export of the access of <paramref name="arcoRequestId"/>.</summary>
    public static string Json(Guid arcoRequestId) => new JsonObject { [ArcoRequestIdField] = arcoRequestId.ToString("D") }.ToJsonString();

    /// <summary>The ARCO request kept in <paramref name="filtersJson"/>; null when it does not read as <see cref="Json"/> wrote it.</summary>
    public static Guid? Read(string filtersJson)
    {
        try
        {
            return JsonNode.Parse(filtersJson) is JsonObject filters && filters[ArcoRequestIdField] is JsonValue value && value.TryGetValue<string>(out var text)
                && Guid.TryParseExact(text, "D", out var id) && id != Guid.Empty
                ? id
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Takes the command <see cref="RequestExportV1"/> of another module (05 §3.4; BLK-F1-033 part 33i-1a) and queues the export it asks for
/// (<see cref="QueueRequestedExportCommand"/>), in the transaction of the delivery. A command that could never be kept (a kind of a newer sender, an empty
/// id) is logged and dropped instead of retried forever; the log names nothing.
/// </summary>
internal sealed partial class RequestExportConsumer(IDispatcher dispatcher, ILogger<RequestExportConsumer> logger) : IIntegrationEventConsumer<RequestExportV1>
{
    public async Task HandleAsync(RequestExportV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (!Enum.IsDefined(integrationEvent.Kind) || integrationEvent.ExportId == Guid.Empty || integrationEvent.SubjectId == Guid.Empty
            || integrationEvent.RequestedByUserId == Guid.Empty)
        {
            LogDropped(logger);
            return;
        }

        var queued = await dispatcher.Send(
            new QueueRequestedExportCommand(
                integrationEvent.ExportId, integrationEvent.Kind, integrationEvent.SubjectId, UserId.From(integrationEvent.RequestedByUserId), context.OccurredAt),
            cancellationToken).ConfigureAwait(false);
        if (queued.IsFailure)
        {
            throw new InvalidOperationException("The requested export could not be queued; the delivery is retried.");
        }
    }

    [LoggerMessage(EventId = 2910, Level = LogLevel.Warning, Message = "A RequestExportV1 was dropped: a kind of a newer sender or an empty id.")]
    private static partial void LogDropped(ILogger logger);
}

/// <summary>Queues the export another module asks for (<see cref="RequestExportV1"/>), once by its id.</summary>
/// <param name="ExportId">The id of the export, given by the sender.</param>
/// <param name="Kind">What it is.</param>
/// <param name="SubjectId">What it is about in the module that asks (an ARCO request).</param>
/// <param name="RequestedBy">Who asked for it.</param>
/// <param name="RequestedAt">When it was asked for: when the command of the sender committed.</param>
internal sealed record QueueRequestedExportCommand(Guid ExportId, RequestedExportKind Kind, Guid SubjectId, UserId RequestedBy, Instant RequestedAt)
    : ICommand<Guid>;

/// <summary>
/// Creates the export another module asks for, in <c>Queued</c>, with <see cref="ExportRequestedV1"/> in the outbox and the audit entry
/// <see cref="AuthorityExports.ExportRequested"/>, in one transaction; an export that already exists by that id is left as it is (a delivery repeated).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-033 part 33i-1a): the limit of the exports in progress of a tenant (<see cref="ExportQueue"/>) does not apply to the access of an
/// ARCO request: it is the answer to a right with a legal term (PRV-018), and a consumer that refused it would be retried until it is poison. The access is
/// generated in the queue <c>exports</c> like any other, and its file lasts 7 days (D39).
/// </remarks>
internal sealed class QueueRequestedExportHandler(ReportingDbContext context, IOutbox outbox, IAuditTrail audit) : ICommandHandler<QueueRequestedExportCommand, Guid>
{
    public async Task<Result<Guid>> Handle(QueueRequestedExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await context.ExportJobs.AsNoTracking().AnyAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false))
        {
            return command.ExportId;
        }

        var requestedAt = ExportGenerations.Utc(command.RequestedAt);
        var job = new ExportJob
        {
            Id = command.ExportId,
            Kind = command.Kind switch
            {
                RequestedExportKind.ArcoAccess => nameof(ExportKind.ArcoAccess),
                _ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "A kind of RequestedExportKind."),
            },
            Status = nameof(ExportJobStatus.Queued),
            FiltersJson = ArcoAccessExportRequest.Json(command.SubjectId),
            RequestedByUserId = command.RequestedBy,
            RequestedAtUtc = requestedAt,
            ExpiresAtUtc = ExportJobs.ExpiresAt(command.RequestedAt).ToDateTimeUtc(),
            CutoffJson = "{}",
            CreatedAtUtc = requestedAt,
            CreatedByUserId = command.RequestedBy,
        };
        context.ExportJobs.Add(job);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // To the queue exports if and only if the export commits.
        outbox.Add(new ExportRequestedV1(job.Id));

        // IAuditTrail: last. The kind and the request it answers (an id); nothing of the titular.
        await audit.RecordAsync(
            new AuditRecord(AuthorityExports.ExportRequested, AuthorityExports.ExportJobEntity, job.Id.ToString("D"))
            {
                Scope = new JsonObject { ["kind"] = job.Kind, ["arcoRequestId"] = command.SubjectId.ToString("D") },
                Changes = [AuditChange.Plain("status", null, JsonValue.Create(job.Status))],
            },
            cancellationToken).ConfigureAwait(false);
        return job.Id;
    }
}

/// <summary>
/// Writes the file of an export of kind <c>ArcoAccess</c> for <see cref="GenerateExportJob"/> (BLK-F1-033 part 33i-1a): the package of the access that
/// Compliance reads in one <c>SNAPSHOT</c> read (<see cref="IArcoAccessPackages.ReadAsync"/>, <see cref="ISnapshotReader"/>), written as its canonical
/// bytes (JCS, the library of the verifier) to the container <c>exports</c> while its SHA-256 is computed, which must be the one of its content; and the
/// completion with that file and its delivery (<see cref="CompleteArcoAccessExportCommand"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (33i-1a): one file, <c>acceso-arco-{exportId}.json</c> (<see cref="FileName"/>), as <c>application/json</c>, named by the export and
/// nothing personal. The PDF with folios and hashes of 08 §4.10 is 33i-2 (it waits for 29h, D62). A request that does not order this access now
/// (<see cref="ArcoAccessRefusedException"/>) fails the export at once with the code of Compliance.
/// </remarks>
internal sealed class ArcoAccessExportGenerator(IArcoAccessPackages packages, ISnapshotReader snapshot, IExportBlobStore store)
{
    /// <summary>The media type of the package.</summary>
    public const string ContentType = "application/json";

    /// <summary>The basis of the cut of a package: when Compliance read its data.</summary>
    public const string CutoffBasis = "ArcoAccessReadAt";

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>The name of the package of <paramref name="exportId"/> in the export and in its download.</summary>
    public static string FileName(Guid exportId) => $"acceso-arco-{exportId:D}.json";

    /// <summary>The cut of a package: when its data was read.</summary>
    public static string Cutoff(Instant readAt) => new JsonObject { ["basis"] = CutoffBasis, ["takenAt"] = InstantText.Format(readAt) }.ToJsonString();

    /// <summary>Writes and commits the package of <paramref name="job"/>, with its path in <paramref name="paths"/> before it starts.</summary>
    /// <param name="job">The export, as its generation took it.</param>
    /// <param name="paths">The paths of the files of this generation, by name: what a failure deletes.</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    /// <exception cref="ExportGenerationException">The export cannot be generated: its filters, or a request that does not order the access now.</exception>
    public async Task<CompleteArcoAccessExportCommand> ProduceAsync(ExportJob job, Dictionary<string, string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(paths);
        if (ArcoAccessExportRequest.Read(job.FiltersJson) is not { } arcoRequestId)
        {
            throw new ExportGenerationException(ExportGenerationErrors.FiltersUnreadable, "The filters of the export do not read as its request wrote them.");
        }

        ArcoAccessPackage package;
        try
        {
            package = await snapshot.ReadAsync(token => packages.ReadAsync(arcoRequestId, job.Id, token), cancellationToken).ConfigureAwait(false);
        }
        catch (ArcoAccessRefusedException refused)
        {
            throw new ExportGenerationException(Code(refused), "The ARCO request does not order this access now.");
        }

        var bytes = Jcs.Canonicalize(package.Content);
        if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(package.Delivery.PackageSha256.Span))
        {
            throw new InvalidOperationException("The canonical bytes of the package are not those whose SHA-256 Compliance gave.");
        }

        var fileName = FileName(job.Id);
        var path = store.NewPath(job.Id);
        paths.Add(fileName, path);
        var upload = store.Start(path, ContentType);
        await using (upload.ConfigureAwait(false))
        {
            byte[] sha256;
            long size;
            var file = new ExportFileStream(upload.Content);
            await using (file.ConfigureAwait(false))
            {
                await file.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                (sha256, size) = (file.Sha256(), file.Length);
            }

            await upload.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new CompleteArcoAccessExportCommand(job.Id, job.RowVersion, new StoredExportFile(fileName, path, ContentType, sha256, size), package.Delivery);
        }
    }

    /// <summary>The code of a refusal as the export records it: the one of Compliance, which names no one, within the 64 characters of the column.</summary>
    internal static string Code(ArcoAccessRefusedException refused) =>
        refused.Code is { Length: > 0 and <= ExportGenerations.MaxErrorCodeLength } code && code.All(char.IsAsciiLetterOrDigit)
            ? code
            : ExportGenerationErrors.GenerationFailed;
}

/// <summary>
/// The generation taken with <paramref name="Generation"/> wrote the package of an access: the export is completed with it, and the delivery recorded.
/// </summary>
/// <param name="ExportId">The export.</param>
/// <param name="Generation">The row version of the export when the generation took it.</param>
/// <param name="File">The package.</param>
/// <param name="Delivery">What it delivers (ids, counts and digests).</param>
internal sealed record CompleteArcoAccessExportCommand(Guid ExportId, byte[] Generation, StoredExportFile File, ArcoAccessDelivery Delivery) : ICommand<Guid>;

/// <summary>
/// Completes the export of an access with its file (06 ENT-ExportFile, append-only), its titular (<c>rep.ExportEmployee</c>), its items, its cut, the 7
/// days of its file from now (D39) and <see cref="ExportCompletedV1"/>, and records the delivery in Compliance (<see cref="IArcoAccessPackages.RecordDeliveredAsync"/>:
/// the execution of each category and its audit entry), in one transaction: the access is delivered if and only if its file is in the export. Only the
/// generation that took it; another one gets the 409 and deletes its file. A request that no longer orders this access fails the export at once.
/// </summary>
internal sealed class CompleteArcoAccessExportHandler(ReportingDbContext context, IArcoAccessPackages packages, IOutbox outbox, IClock clock)
    : ICommandHandler<CompleteArcoAccessExportCommand, Guid>
{
    public async Task<Result<Guid>> Handle(CompleteArcoAccessExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var job = await context.ExportJobs.SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null || job.Kind != nameof(ExportKind.ArcoAccess) || !ExportGenerations.IsRunningIn(job, command.Generation)
            || command.Delivery.ExportId != job.Id)
        {
            return ExportGenerations.NotTheirs();
        }

        try
        {
            await packages.RecordDeliveredAsync(command.Delivery, job.RequestedByUserId, cancellationToken).ConfigureAwait(false);
        }
        catch (ArcoAccessRefusedException refused)
        {
            // Nothing commits: the job fails the export with the code (its answer is not lost, nothing holds the file).
            throw new ExportGenerationException(ArcoAccessExportGenerator.Code(refused), "The ARCO request no longer orders this access.");
        }

        var completed = ExportGenerations.Utc(clock.GetCurrentInstant());
        if (job.StartedAtUtc is { } started && completed < started)
        {
            completed = started;
        }

        var file = command.File;
        context.ExportFiles.Add(new ExportFile
        {
            ExportJobId = job.Id,
            FileName = file.FileName,
            BlobPath = file.BlobPath,
            Sha256 = file.Sha256,
            SizeBytes = file.SizeBytes,
            ContentType = file.ContentType,
        });
        context.ExportEmployees.Add(new ExportEmployee { ExportJobId = job.Id, EmployeeId = command.Delivery.Subject.Value });
        job.Status = nameof(ExportJobStatus.Completed);
        job.CompletedAtUtc = completed;
        job.ExpiresAtUtc = ExportJobs.ExpiresAt(ExportReads.Moment(completed)).ToDateTimeUtc();
        job.RowCount = command.Delivery.ItemCount;
        job.CutoffJson = ArcoAccessExportGenerator.Cutoff(command.Delivery.ReadAt);
        job.UpdatedAtUtc = completed;
        job.UpdatedByUserId = null;
        outbox.Add(ExportGenerations.Ended(job, ExportJobOutcome.Completed));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Taken back by another generation between the read and the save: the delivery recorded above rolls back with the rest.
            return ExportGenerations.NotTheirs();
        }

        return job.Id;
    }
}

/// <summary>
/// The package of an access where Compliance is not composed (a test or a host of Reporting alone): every use is refused, so an export of kind
/// <c>ArcoAccess</c> fails with <see cref="Code"/> instead of being generated without the data. The composition of the hosts registers Compliance, whose
/// registration replaces this one.
/// </summary>
internal sealed class UnconfiguredArcoAccessPackages : IArcoAccessPackages
{
    /// <summary>The code of the refusal.</summary>
    public const string Code = "ArcoAccessNotComposed";

    public Task<ArcoAccessPackage> ReadAsync(Guid arcoRequestId, Guid exportId, CancellationToken cancellationToken) =>
        throw new ArcoAccessRefusedException(Code, "The package of an ARCO access is written by Compliance, which this host does not compose.");

    public Task RecordDeliveredAsync(ArcoAccessDelivery delivery, UserId operatorUser, CancellationToken cancellationToken) =>
        throw new ArcoAccessRefusedException(Code, "The package of an ARCO access is recorded by Compliance, which this host does not compose.");
}
