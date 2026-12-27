using Jornada.Application;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Organization.Importing;

/// <summary>
/// The operating constants of the turn of the imports of a tenant (06 ENT-ImportJob, Turno por tenant and Retomas acotadas; 05 §9.2), from the section
/// <c>Imports:Turn</c>. Defaults are the initial values of 06; they are reviewed with measurement (05 §20), never hard-coded in a rule.
/// </summary>
internal sealed class ImportTurnOptions
{
    /// <summary>The section of the configuration.</summary>
    public const string Section = "Imports:Turn";

    /// <summary>
    /// The seconds an attempt keeps its turn without persisting progress (06: "plazo de la fase", initial 10 min): past them its worker counts as fallen
    /// and the job waits again, to be taken back.
    /// </summary>
    public int PhaseTimeoutSeconds { get; set; } = 600;

    /// <summary>The consecutive takes back of a fallen attempt without progress (06: <c>RetakeCount</c>, initial 3); one more fails the validation.</summary>
    public int RetakeLimit { get; set; } = 3;

    /// <summary>How many rows of the file each transaction of the validation writes, renewing the turn (its compare-and-set) each time.</summary>
    public int RowsPerBatch { get; set; } = 500;

    /// <summary>Whether the values make sense (validated when the host starts).</summary>
    public bool IsValid => PhaseTimeoutSeconds is >= 30 and <= 86_400 && RetakeLimit is >= 0 and <= 100 && RowsPerBatch is >= 1 and <= 5_000;

    /// <summary>The deadline of a phase as a span.</summary>
    public TimeSpan PhaseTimeout => TimeSpan.FromSeconds(PhaseTimeoutSeconds);
}

/// <summary>What the turn of a tenant knows of a job that waits, or that holds the turn (06 ENT-ImportJob).</summary>
/// <param name="Id">The job.</param>
/// <param name="Status">Its state.</param>
/// <param name="QueuedAtUtc">Since when it waits.</param>
/// <param name="AttemptId">The attempt that took it, if any.</param>
/// <param name="LastProgressAtUtc">The last progress persisted by that attempt.</param>
/// <param name="HaltedAtUtc">When its confirmation stopped, if it did.</param>
/// <param name="CommitResumedByUserId">Who resumed its confirmation last, if anybody.</param>
/// <param name="AdmissionSequence">The position of the admission of its commit.</param>
internal sealed record ImportTurnJob(
    Guid Id,
    string Status,
    DateTime QueuedAtUtc,
    Guid? AttemptId,
    DateTime? LastProgressAtUtc,
    DateTime? HaltedAtUtc,
    Guid? CommitResumedByUserId,
    long? AdmissionSequence)
{
    /// <summary>A confirmation that no worker ever took (06: <c>Committing</c> without a halt, <c>AttemptId</c> and <c>CommitResumedByUserId</c> null).</summary>
    public bool IsNeverTakenCommit =>
        Status == ImportVocabulary.Committing && HaltedAtUtc is null && AttemptId is null && CommitResumedByUserId is null;

    /// <summary>Whether this job is a validation (<c>Uploaded</c> or <c>Validating</c>); otherwise a confirmation.</summary>
    public bool IsValidation => Status is ImportVocabulary.Uploaded or ImportVocabulary.Validating;
}

/// <summary>
/// The turn of the imports of a tenant (06 ENT-ImportJob, Turno por tenant and Orden de toma; 07 §1.7: ≤ 1 validation or confirmation in progress per
/// tenant; 05 §9.2). Always read under the lock <c>imports:{TenantId}</c> of the transaction that takes or releases it, so two instances never count zero at
/// once (RCSI).
/// <list type="bullet">
///   <item>In progress: <c>Validating</c>, or <c>Committing</c> without a halt, with an <c>AttemptId</c> and its last progress within the deadline of the
///   phase.</item>
///   <item>Waiting: <c>Uploaded</c>; <c>Committing</c> without a halt and not taken (<c>AttemptId</c> null); and a taken one whose deadline passed (its
///   worker fell). A halted confirmation neither holds nor waits.</item>
///   <item>The order (resolution of the owner of 22-dic-2026, option A): what waits since earlier goes first (<c>QueuedAtUtc</c>, then <c>Id</c>), across
///   kinds and resumptions; the set of the confirmations never taken competes with the earliest <c>QueuedAtUtc</c> of its members, and inside it the one
///   with the lowest <c>AdmissionSequence</c> is chosen, whatever its own <c>QueuedAtUtc</c> (clocks of instances may differ, ADR-015).</item>
/// </list>
/// </summary>
internal static class ImportTurn
{
    /// <summary>Whether a job holds the turn at <paramref name="nowUtc"/>: taken by an attempt that persisted progress within the deadline.</summary>
    public static bool IsInProgress(ImportTurnJob job, DateTime nowUtc, TimeSpan phaseTimeout)
    {
        ArgumentNullException.ThrowIfNull(job);
        var holdingState = job.Status == ImportVocabulary.Validating || (job.Status == ImportVocabulary.Committing && job.HaltedAtUtc is null);
        return holdingState && job.AttemptId is not null && job.LastProgressAtUtc is { } progress && progress > nowUtc - phaseTimeout;
    }

    /// <summary>Whether a job waits for the turn at <paramref name="nowUtc"/> (never one in progress, halted or finished).</summary>
    public static bool IsWaiting(ImportTurnJob job, DateTime nowUtc, TimeSpan phaseTimeout)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.Status switch
        {
            ImportVocabulary.Uploaded => true,
            ImportVocabulary.Validating => !IsInProgress(job, nowUtc, phaseTimeout),
            ImportVocabulary.Committing => job.HaltedAtUtc is null && !IsInProgress(job, nowUtc, phaseTimeout),
            _ => false,
        };
    }

    /// <summary>
    /// The job whose turn it is among <paramref name="jobs"/> (any jobs of the tenant; those not waiting are ignored), or null when none waits or one is in
    /// progress.
    /// </summary>
    public static ImportTurnJob? Next(IReadOnlyCollection<ImportTurnJob> jobs, DateTime nowUtc, TimeSpan phaseTimeout)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        if (jobs.Any(job => IsInProgress(job, nowUtc, phaseTimeout)))
        {
            return null;
        }

        var waiting = jobs.Where(job => IsWaiting(job, nowUtc, phaseTimeout)).ToList();
        var neverTaken = waiting.Where(static job => job.IsNeverTakenCommit).ToList();
        var candidates = waiting.Where(static job => !job.IsNeverTakenCommit)
            .Select(static job => (Key: (job.QueuedAtUtc, job.Id), Job: job))
            .ToList();
        if (neverTaken.Count > 0)
        {
            // The set competes with its earliest wait; inside it, the lowest position of admission (06, Orden de toma).
            var key = neverTaken.Select(static job => (job.QueuedAtUtc, job.Id)).Min();
            var first = neverTaken.OrderBy(static job => job.AdmissionSequence ?? long.MaxValue).ThenBy(static job => job.Id).First();
            candidates.Add((key, first));
        }

        return candidates.Count == 0 ? null : candidates.MinBy(static candidate => candidate.Key).Job;
    }

    /// <summary>
    /// Asks, through the outbox of the transaction of the caller (under the lock of the tenant), for the job of <paramref name="next"/>: its validation
    /// (<see cref="ImportValidationRequestedV1"/>) or its confirmation (<see cref="ImportCommitRequestedV1"/>, part 9g-3a). The job decides in SQL whether
    /// it is still its turn, so a request repeated ends without effects (06, Orden de toma).
    /// </summary>
    public static void Request(IOutbox outbox, ImportTurnJob next)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(next);
        if (next.IsValidation)
        {
            outbox.Add(new ImportValidationRequestedV1(next.Id));
        }
        else
        {
            outbox.Add(new ImportCommitRequestedV1(next.Id));
        }
    }

    /// <summary>
    /// The jobs of the tenant of the scope the turn looks at: those that may hold it or wait for it (<c>Uploaded</c>, <c>Validating</c> and
    /// <c>Committing</c> without a halt). Read under the lock of the tenant, in the transaction of the caller.
    /// </summary>
    public static Task<List<ImportTurnJob>> ReadAsync(OrganizationDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ImportJobs.AsNoTracking()
            .Where(static job => job.Status == ImportVocabulary.Uploaded
                || job.Status == ImportVocabulary.Validating
                || (job.Status == ImportVocabulary.Committing && job.HaltedAtUtc == null))
            .Select(static job => new ImportTurnJob(
                job.Id,
                job.Status,
                job.QueuedAtUtc,
                job.AttemptId,
                job.LastProgressAtUtc,
                job.HaltedAtUtc,
                job.CommitResumedByUserId,
                job.AdmissionSequence))
            .ToListAsync(cancellationToken);
    }
}
