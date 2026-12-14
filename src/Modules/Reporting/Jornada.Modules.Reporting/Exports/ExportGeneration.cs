using System.Buffers.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// A worker takes an export to generate it (BLK-F1-029 part 29g-3): one waiting in the queue, or one a worker left half-way (06 ENT-ExportJob, the
/// second <c>SUPUESTO</c> of <see cref="ExportJobs"/>). The answer is the export as it was taken, whose row version names this generation.
/// </summary>
/// <param name="ExportId">The export.</param>
internal sealed record StartExportGenerationCommand(Guid ExportId) : ICommand<ExportJob>;

/// <summary>A file a generation wrote and committed in the container <c>exports</c>, with its path (06 ENT-ExportFile).</summary>
/// <param name="FileName">The name of the file in the export.</param>
/// <param name="BlobPath">Its path: <c>{tenantId}/{exportJobId}/{uuid}</c>.</param>
/// <param name="ContentType">Its media type.</param>
/// <param name="Sha256">The SHA-256 of its bytes.</param>
/// <param name="SizeBytes">Its size.</param>
internal sealed record StoredExportFile(string FileName, string BlobPath, string ContentType, byte[] Sha256, long SizeBytes);

/// <summary>
/// The generation taken with <paramref name="Generation"/> wrote its package: the export is completed, with its cut, its rows and what identifies its
/// signed manifest (06 ENT-ExportJob <c>ManifestSha256</c>, <c>ManifestKid</c>, <c>VerificationCode</c>; BLK-F1-030 part 30d-2), and its code is
/// registered in the public registry of verification with what a third party may read of it (BLK-F1-031 part 31d).
/// </summary>
/// <param name="ExportId">The export.</param>
/// <param name="Generation">The row version of the export when the generation took it.</param>
/// <param name="Files">Its files: the ZIP of its evidence package.</param>
/// <param name="RowCount">The rows of the files of <c>datos/</c>.</param>
/// <param name="CutoffJson">The cut of the generation (<see cref="ExportCutoffs"/>).</param>
/// <param name="ManifestSha256">The SHA-256 of the <c>manifest.json</c> of the package (32 bytes).</param>
/// <param name="ManifestKid">The key that signed it (<c>export-signing-v{n}</c>).</param>
/// <param name="VerificationCode">The code of verification the manifest declares (<see cref="VerificationCodes"/>).</param>
/// <param name="GeneratedAt">The <c>generatedAt</c> of the manifest: when its cut was taken.</param>
/// <param name="EmployerLegalName">
/// The name of the employer the public registry may show (<see cref="PublicVerifications.EmployerLegalName"/>): its legal name when it is a persona moral,
/// null for a persona física.
/// </param>
internal sealed record CompleteExportGenerationCommand(
    Guid ExportId,
    byte[] Generation,
    IReadOnlyList<StoredExportFile> Files,
    int RowCount,
    string CutoffJson,
    byte[] ManifestSha256,
    string ManifestKid,
    string VerificationCode,
    Instant GeneratedAt,
    string? EmployerLegalName)
    : ICommand<Guid>;

/// <summary>The generation taken with <paramref name="Generation"/> could not generate the export: it failed, with the code that says why.</summary>
/// <param name="ExportId">The export.</param>
/// <param name="Generation">The row version of the export when the generation took it.</param>
/// <param name="ErrorCode">Why, a code without personal data (<see cref="ExportGenerationErrors"/>).</param>
internal sealed record FailExportGenerationCommand(Guid ExportId, byte[] Generation, string ErrorCode) : ICommand<Guid>;

/// <summary>
/// What the commands of a generation share: the answer when the export is no longer theirs, and the event that tells how it ended (07 §5.2
/// <c>ExportCompletedV1</c>).
/// </summary>
internal static class ExportGenerations
{
    /// <summary>The longest <c>ErrorCode</c> (<c>rep.ExportJob</c>, 64 characters).</summary>
    public const int MaxErrorCodeLength = 64;

    /// <summary>The export is not there to generate: it does not exist, or it is no longer the one the generation took.</summary>
    public static Error NotTheirs() => Error.Conflict(ExportErrors.InvalidStateTransition, "La exportación ya no está en generación por este trabajo.");

    /// <summary>The event of an export whose generation ended.</summary>
    public static ExportCompletedV1 Ended(ExportJob job, ExportJobOutcome outcome) => new(job.Id, Enum.Parse<ExportJobKind>(job.Kind), outcome);

    /// <summary>
    /// The command that registers the code of an export that completes in the public registry of verification of the platform (07 §5.2, BLK-F1-031 part
    /// 31d): its code, its folio, the SHA-256 of its manifest, the rows of <c>datos/</c>, the <c>generatedAt</c> of its manifest and the name of its
    /// employer only when it is a persona moral. The tenant travels in the envelope of the outbox.
    /// </summary>
    /// <remarks>
    /// Only an export for the authority completes with a manifest (a report completes without one, <see cref="CompleteReportExportHandler"/>; the
    /// other kinds are refused by <see cref="GenerateExportJob"/>): its kind is <see cref="PublicVerificationKind.AuthorityExport"/>. A kind without
    /// its kind of public verification is a fault of the deployment, never a package whose code does not verify.
    /// </remarks>
    public static RegisterPublicVerificationV1 Registered(ExportJob job, CompleteExportGenerationCommand completion) => new(
        completion.VerificationCode,
        job.Id,
        job.Kind == nameof(ExportJobKind.Authority)
            ? PublicVerificationKind.AuthorityExport
            : throw new InvalidOperationException($"An export of kind {job.Kind} has no kind of public verification yet."),
        completion.ManifestSha256,
        completion.EmployerLegalName,
        completion.RowCount,
        completion.GeneratedAt);

    /// <summary>Whether <paramref name="job"/> is still running in the generation that took it with <paramref name="generation"/>.</summary>
    public static bool IsRunningIn(ExportJob job, byte[] generation) =>
        job.Status == nameof(ExportJobStatus.Running) && job.RowVersion.AsSpan().SequenceEqual(generation);

    /// <summary>The instant to the millisecond, as <c>datetime2(3)</c> keeps it, so the row says what the event and the files said.</summary>
    public static DateTime Utc(Instant instant)
    {
        var utc = instant.ToDateTimeUtc();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
    }
}

/// <summary>
/// Takes an export to generate it: <c>Queued</c> or <c>Running</c> to <c>Running</c> (<see cref="ExportJobs"/>), with the instant it was taken. Taking
/// one back from <c>Running</c> is what a worker that restarts does with the export another left half-way; the generation that loses it finds out when
/// it completes (<see cref="CompleteExportGenerationHandler"/>), because the row version it took no longer matches.
/// </summary>
/// <remarks>
/// A cancellation and a taking at the same time: the row version decides which one wins, and the other gets a 409 or nothing to generate.
/// </remarks>
internal sealed class StartExportGenerationHandler(ReportingDbContext context, IClock clock) : ICommandHandler<StartExportGenerationCommand, ExportJob>
{
    public async Task<Result<ExportJob>> Handle(StartExportGenerationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var job = await context.ExportJobs.SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null || !Enum.TryParse<ExportJobStatus>(job.Status, out var from) || ExportJobs.Next(from, ExportJobAction.Start) is not { } to)
        {
            return ExportGenerations.NotTheirs();
        }

        var now = ExportGenerations.Utc(clock.GetCurrentInstant());
        job.Status = to.ToString();
        job.StartedAtUtc = now < job.RequestedAtUtc ? job.RequestedAtUtc : now;
        job.UpdatedAtUtc = job.StartedAtUtc;
        job.UpdatedByUserId = null;

        // Taking it always writes the row, even in the same millisecond as the previous taking: the new row version is what tells the generation that
        // lost it, and EF Core sends nothing for a row whose values did not change.
        context.Entry(job).Property(static job => job.StartedAtUtc).IsModified = true;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Cancelled or taken by another generation after the read.
            return ExportGenerations.NotTheirs();
        }

        return job;
    }
}

/// <summary>
/// Completes an export with its files (06 ENT-ExportFile, append-only), its rows, its cut, its manifest (its SHA-256, the key that signed it and its code
/// of verification, BLK-F1-030 part 30d-2) and the 7 days of its files from now (D39, the first <c>SUPUESTO</c> of <see cref="ExportJobs"/>), and
/// <see cref="ExportCompletedV1"/> and <see cref="RegisterPublicVerificationV1"/> (07 §5.2, BLK-F1-031 part 31d) in the outbox, in one transaction: a
/// completion that rolls back registers nothing. Only the generation that took it: another one (taken back meanwhile) gets the 409 and deletes its own files.
/// </summary>
internal sealed class CompleteExportGenerationHandler(ReportingDbContext context, IOutbox outbox, IClock clock)
    : ICommandHandler<CompleteExportGenerationCommand, Guid>
{
    /// <summary>The bytes of a SHA-256 (06 <c>ManifestSha256</c> b32).</summary>
    private const int Sha256Length = 32;

    /// <summary>The longest <c>ManifestKid</c> (06 vc(64)).</summary>
    private const int MaxKidLength = 64;

    public async Task<Result<Guid>> Handle(CompleteExportGenerationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // What identifies the manifest is written once and then shown and verified (07 GET /exports/{exportId}, BLK-F1-031): never a value out of form.
        // Refused before the row is read, so the export stays as it was; the job fails it at once (GenerateExportJob).
        if (command.ManifestSha256 is not { Length: Sha256Length }
            || !ManifestSignatureV1.IsKid(command.ManifestKid)
            || command.ManifestKid.Length > MaxKidLength
            || !VerificationCodes.IsValid(command.VerificationCode))
        {
            throw new ExportCompletionRefusedException(
                "A completed export has the SHA-256 of its manifest, the kid export-signing-v{n} that signed it and a code of verification.");
        }

        var job = await context.ExportJobs.SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null || !ExportGenerations.IsRunningIn(job, command.Generation))
        {
            return ExportGenerations.NotTheirs();
        }

        var now = clock.GetCurrentInstant();
        var completed = ExportGenerations.Utc(now);
        if (job.StartedAtUtc is { } started && completed < started)
        {
            completed = started;
        }

        context.ExportFiles.AddRange(command.Files.Select(file => new ExportFile
        {
            ExportJobId = job.Id,
            FileName = file.FileName,
            BlobPath = file.BlobPath,
            Sha256 = file.Sha256,
            SizeBytes = file.SizeBytes,
            ContentType = file.ContentType,
        }));
        job.Status = nameof(ExportJobStatus.Completed);
        job.CompletedAtUtc = completed;
        // completed may be the start read from SQL, whose kind is not Utc: a clock behind the request (the start is then the request).
        job.ExpiresAtUtc = ExportJobs.ExpiresAt(ExportReads.Moment(completed)).ToDateTimeUtc();
        job.RowCount = command.RowCount;
        job.CutoffJson = command.CutoffJson;
        job.ManifestSha256 = command.ManifestSha256;
        job.ManifestKid = command.ManifestKid;
        job.VerificationCode = command.VerificationCode;
        job.UpdatedAtUtc = completed;
        job.UpdatedByUserId = null;
        outbox.Add(ExportGenerations.Ended(job, ExportJobOutcome.Completed));
        outbox.Add(ExportGenerations.Registered(job, command));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Taken back by another generation between the read and the save.
            return ExportGenerations.NotTheirs();
        }

        return job.Id;
    }
}

/// <summary>
/// The completion of an export refused what its package declares of its manifest (<see cref="CompleteExportGenerationHandler"/>): a SHA-256 that is not
/// 32 bytes, a kid out of the form <c>export-signing-v{n}</c> or a code of verification out of its form. It is refused before the row is read, so the
/// export stays as it was. The same package is refused again, so <see cref="GenerateExportJob"/> fails the export at once instead of retrying it (MINOR
/// of the review of #356, BLK-F1-030 part 30e); an explicit type, so the job never mistakes another <see cref="ArgumentException"/> for it.
/// </summary>
internal sealed class ExportCompletionRefusedException : ArgumentException
{
    /// <summary>Creates the exception.</summary>
    public ExportCompletionRefusedException()
        : this("The completion of an export refused what its package declares of its manifest.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    public ExportCompletionRefusedException(string message)
        : base(message, "command")
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    /// <param name="innerException">The cause.</param>
    public ExportCompletionRefusedException(string message, Exception innerException)
        : base(message, "command", innerException)
    {
    }
}

/// <summary>
/// Fails an export with the code that says why (06 <c>ErrorCode</c>, no personal data) and <see cref="ExportCompletedV1"/> in the outbox, in one
/// transaction. Only the generation that took it: the export another generation took back is that one's to finish.
/// </summary>
internal sealed class FailExportGenerationHandler(ReportingDbContext context, IOutbox outbox, IClock clock) : ICommandHandler<FailExportGenerationCommand, Guid>
{
    public async Task<Result<Guid>> Handle(FailExportGenerationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.ErrorCode) || command.ErrorCode.Length > ExportGenerations.MaxErrorCodeLength)
        {
            throw new ArgumentException("The code of a failed export is a code of at most 64 characters.", nameof(command));
        }

        var job = await context.ExportJobs.SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null || !ExportGenerations.IsRunningIn(job, command.Generation))
        {
            return ExportGenerations.NotTheirs();
        }

        job.Status = nameof(ExportJobStatus.Failed);
        job.ErrorCode = command.ErrorCode;
        job.UpdatedAtUtc = ExportGenerations.Utc(clock.GetCurrentInstant());
        job.UpdatedByUserId = null;
        outbox.Add(ExportGenerations.Ended(job, ExportJobOutcome.Failed));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ExportGenerations.NotTheirs();
        }

        return job.Id;
    }
}

/// <summary>
/// The cut of an export as <c>rep.ExportJob.CutoffJson</c> keeps it (05 §11.4: "con corte en el <c>seq</c> de cada cadena al iniciar"): when the
/// generation read, and the head of the chain of each worker of the export that has one, by worker. Identifiers, counters and hashes: nothing personal.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 29g-3): the shape is <c>{"basis":"ChainHeadSeq","takenAt":"…Z","chains":[{"employeeId":"…","seq":n,"entryHash":"…"}]}</c>, the
/// chains ordered by the id of the worker, the instant in RFC 3339 with milliseconds and the hash in base64url without padding, as the canonical JSON of
/// the chain writes them (05 §7.3); the manifest of BLK-F1-030 declares the cut from it.
/// </remarks>
internal static class ExportCutoffs
{
    /// <summary>What the cut is: the <c>seq</c> of the chain of each worker (05 §11.4).</summary>
    public const string Basis = "ChainHeadSeq";

    private static readonly InstantPattern Moment = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>The cut read at <paramref name="takenAt"/> with the heads <paramref name="chains"/>.</summary>
    /// <param name="takenAt">When the generation started to read.</param>
    /// <param name="chains">The head of the chain of each worker that has one.</param>
    public static string Json(Instant takenAt, IReadOnlyDictionary<EmployeeId, ChainCut> chains)
    {
        ArgumentNullException.ThrowIfNull(chains);
        var heads = new JsonArray();
        foreach (var (employee, cut) in chains.OrderBy(static chain => chain.Key.Value.ToString("D"), StringComparer.Ordinal))
        {
            heads.Add(new JsonObject
            {
                ["employeeId"] = employee.Value.ToString("D"),
                ["seq"] = cut.LastSeq,
                ["entryHash"] = Base64Url.EncodeToString(cut.LastEntryHash.Span),
            });
        }

        return new JsonObject { ["basis"] = Basis, ["takenAt"] = Moment.Format(takenAt), ["chains"] = heads }.ToJsonString();
    }
}
