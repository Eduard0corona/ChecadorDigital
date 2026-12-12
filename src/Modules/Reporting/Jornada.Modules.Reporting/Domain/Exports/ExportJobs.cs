using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>What an export is (06 ENT-ExportJob <c>Kind</c>); this block generates <see cref="Authority"/>, the others arrive with their blocks.</summary>
internal enum ExportKind
{
    /// <summary>For the labour authority, with a template of the catalogue (RF-AUT-001, RN-242).</summary>
    Authority,

    /// <summary>For the payroll, with a layout (RF-INT-002, BLK-F3-002).</summary>
    Payroll,

    /// <summary>A report <c>REP-###</c> of 04 (RF-REP-012).</summary>
    Report,

    /// <summary>The certificate of their record a worker asks for (RF-MAR-014, BLK-F1-027).</summary>
    EmployeeCertificate,

    /// <summary>The data of a person who exercised their right of access (LFPDPPP art. 22).</summary>
    ArcoAccess,

    /// <summary>The full export a tenant takes with it when it cancels, available 30 days (RF-PLT-005, PRV-027).</summary>
    TenantOffboarding,
}

/// <summary>The status of an export (06 ENT-ExportJob <c>Status</c>).</summary>
internal enum ExportJobStatus
{
    /// <summary>Requested, waiting in the queue <c>exports</c>.</summary>
    Queued,

    /// <summary>A worker is generating it.</summary>
    Running,

    /// <summary>Its files are in the storage and can be downloaded until <c>ExpiresAtUtc</c>.</summary>
    Completed,

    /// <summary>It could not be generated; <c>ErrorCode</c> says why.</summary>
    Failed,

    /// <summary>Its requester cancelled it while it was in the queue.</summary>
    Cancelled,

    /// <summary>Its files expired after 7 days and were deleted; the row stays as the log (R-AUD).</summary>
    Expired,
}

/// <summary>What happens to an export.</summary>
internal enum ExportJobAction
{
    /// <summary>A worker takes it from the queue.</summary>
    Start,

    /// <summary>The worker finished writing its files.</summary>
    Complete,

    /// <summary>The worker could not generate it.</summary>
    Fail,

    /// <summary>Its requester cancels it (07 <c>POST /exports/{exportId}/cancel</c>: "Cancela si está en cola").</summary>
    Cancel,

    /// <summary>The cleaning deletes its files after their 7 days.</summary>
    Expire,
}

/// <summary>Who may see and do what with an export (07 API-Exports).</summary>
/// <param name="IsRequester">The person is the one who requested it.</param>
/// <param name="IsTenantAdmin">The person is a <c>TenantAdmin</c> of its tenant.</param>
internal readonly record struct ExportViewer(bool IsRequester, bool IsTenantAdmin);

/// <summary>
/// The life of an export, pure (06 ENT-ExportJob, D39): the statuses and their changes, how long its files live and who sees it. Each change is written by
/// the command or the job that makes it; nothing goes back from a final status.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-029 part 29b): the 7 days of the files count from when they are written, not from the request: <c>ExpiresAtUtc</c> (not null
/// in 06) is the request plus 7 days while it waits and is set again when it completes. A job that waits longer than that in the queue is not expired:
/// it has no files yet.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a worker that dies while generating leaves the export <see cref="ExportJobStatus.Running"/>; the job of part 29g takes it back
/// (<see cref="ExportJobAction.Start"/> from <see cref="ExportJobStatus.Running"/>) instead of leaving it stuck, because generating is idempotent: the
/// files are written again from the same cut.
/// </para>
/// </remarks>
internal static class ExportJobs
{
    /// <summary>How long the files of an export live (06 <c>ExpiresAtUtc</c>, UX-075: "archivo conservado 7 días").</summary>
    public static readonly Duration FileLifetime = Duration.FromDays(7);

    private static readonly Dictionary<(ExportJobStatus From, ExportJobAction Action), ExportJobStatus> Transitions = new()
    {
        [(ExportJobStatus.Queued, ExportJobAction.Start)] = ExportJobStatus.Running,
        [(ExportJobStatus.Running, ExportJobAction.Start)] = ExportJobStatus.Running,
        [(ExportJobStatus.Running, ExportJobAction.Complete)] = ExportJobStatus.Completed,
        [(ExportJobStatus.Running, ExportJobAction.Fail)] = ExportJobStatus.Failed,
        [(ExportJobStatus.Queued, ExportJobAction.Cancel)] = ExportJobStatus.Cancelled,
        [(ExportJobStatus.Completed, ExportJobAction.Expire)] = ExportJobStatus.Expired,
    };

    /// <summary>The status <paramref name="action"/> leaves from <paramref name="from"/>; null when it does not apply (07 <c>InvalidStateTransition</c>).</summary>
    /// <param name="from">The status in force.</param>
    /// <param name="action">What happens.</param>
    public static ExportJobStatus? Next(ExportJobStatus from, ExportJobAction action) => Transitions.TryGetValue((from, action), out var to) ? to : null;

    /// <summary>When the files of an export written at <paramref name="writtenAt"/> (or requested, while it waits) expire.</summary>
    /// <param name="writtenAt">When it completed, or when it was requested.</param>
    public static Instant ExpiresAt(Instant writtenAt) => writtenAt + FileLifetime;

    /// <summary>Whether the files of a completed export are still there at <paramref name="now"/>: they expire at <paramref name="expiresAt"/> exactly.</summary>
    /// <param name="status">The status of the export.</param>
    /// <param name="expiresAt">Its <c>ExpiresAtUtc</c>.</param>
    /// <param name="now">Now.</param>
    public static bool FilesAvailable(ExportJobStatus status, Instant expiresAt, Instant now) => status == ExportJobStatus.Completed && now < expiresAt;

    /// <summary>
    /// The code a request for a download link answers with, or null when one can be issued (07 <c>/download-links</c>): a completed export whose files
    /// expired is <see cref="ExportErrors.ExportFileExpired"/> (409), the expired one too, and one that is not completed is
    /// <see cref="ExportErrors.InvalidStateTransition"/> (409).
    /// </summary>
    /// <param name="status">The status of the export.</param>
    /// <param name="expiresAt">Its <c>ExpiresAtUtc</c>.</param>
    /// <param name="now">Now.</param>
    public static string? LinkRefusal(ExportJobStatus status, Instant expiresAt, Instant now) => status switch
    {
        ExportJobStatus.Completed when now < expiresAt => null,
        ExportJobStatus.Completed or ExportJobStatus.Expired => ExportErrors.ExportFileExpired,
        _ => ExportErrors.InvalidStateTransition,
    };

    /// <summary>Whether <paramref name="viewer"/> sees the export, its files and their links (07: "Solicitante, ADM").</summary>
    /// <param name="viewer">Who asks.</param>
    public static bool CanSee(ExportViewer viewer) => viewer.IsRequester || viewer.IsTenantAdmin;

    /// <summary>Whether <paramref name="viewer"/> may cancel the export (07 <c>/cancel</c>: "Solicitante").</summary>
    /// <param name="viewer">Who asks.</param>
    public static bool CanCancel(ExportViewer viewer) => viewer.IsRequester;
}
