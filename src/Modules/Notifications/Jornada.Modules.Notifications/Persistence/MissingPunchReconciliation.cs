using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Notifications.Persistence;

/// <summary>
/// The state of the reconciliation of the notices of escalated missing punches of one tenant (06 ENT-MissingPunchReconciliation; RN-025, D59; BLK-F1-021
/// part 21g-2): its cutoff, where each of its three parts goes and how its last run ended. One row per tenant. Only instants, positions of the cursor of
/// <c>IAttendanceQueries.ListEscalatedOccurrencesAsync</c> (<see cref="ReconciliationCheckpoint"/>) and a code of error: no personal data.
/// </summary>
/// <remarks>
/// <para>
/// Its retention is operational, while the tenant lives (06 §8, «Operativas»): the purge of the tenant deletes it. Only the retention role deletes it
/// (<c>Suppressible</c>); the application inserts it and updates everything but <see cref="CutoffUtc"/>, which the database itself keeps unchanged
/// (<c>appUpdateColumns</c> of <c>db/security/table-classes.json</c>): a later start never moves the cutoff (RN-025).
/// </para>
/// <para>Each checkpoint is the position of the last occurrence its part processed, never a position it has not processed.</para>
/// </remarks>
internal sealed class MissingPunchReconciliation : ITenantOwned
{
    /// <summary>The tenant (row-level security): the key.</summary>
    public TenantId TenantId { get; set; }

    /// <summary>
    /// The instant of the first start of the reconciliation in the tenant: the initial part reads what escalated before it, and the periodic part starts a
    /// margin before it (RN-025). Set once.
    /// </summary>
    public DateTime CutoffUtc { get; set; }

    /// <summary>The position the initial part reached; none before its first page and after it completed.</summary>
    public string? InitialCheckpointJson { get; set; }

    /// <summary>When the initial part processed its last page; none while it has not.</summary>
    public DateTime? InitialCompletedAtUtc { get; set; }

    /// <summary>The position the periodic part reached; none while it has processed nothing (it starts a margin before the cutoff).</summary>
    public string? PeriodicCheckpointJson { get; set; }

    /// <summary>The position the pass of the backup in progress reached; none between passes.</summary>
    public string? BackupCheckpointJson { get; set; }

    /// <summary>When the backup completed its last pass: the upper bound of the next pass; none while it has completed none (the cutoff is the bound).</summary>
    public DateTime? BackupPassCompletedAtUtc { get; set; }

    /// <summary>When the last run ended, whether it succeeded or not.</summary>
    public DateTime? LastRunAtUtc { get; set; }

    /// <summary>The runs that failed in a row since the last that succeeded.</summary>
    public short Attempts { get; set; }

    /// <summary>The code of the error of the last run that failed (the name of the type of the exception), never a message; none after a run that succeeded.</summary>
    public string? LastErrorCode { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>The cutoff as an instant.</summary>
    public Instant Cutoff => Instant.FromDateTimeUtc(DateTime.SpecifyKind(CutoffUtc, DateTimeKind.Utc));

    /// <summary>When the backup completed its last pass, as an instant.</summary>
    public Instant? BackupPassCompletedAt =>
        BackupPassCompletedAtUtc is { } completed ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(completed, DateTimeKind.Utc)) : null;

    /// <summary>The reconciliation of <paramref name="tenant"/> that starts now: its cutoff is <paramref name="now"/>, to the millisecond (06 §1, datetime2(3)).</summary>
    /// <param name="tenant">The tenant: the key, set here because the stamp of the tenant never changes a key.</param>
    /// <param name="now">Now.</param>
    public static MissingPunchReconciliation Start(TenantId tenant, Instant now)
    {
        var stored = Stored(now);
        return new MissingPunchReconciliation { TenantId = tenant, CutoffUtc = stored, CreatedAtUtc = stored };
    }

    /// <summary>06 §1: datetime2(3).</summary>
    /// <param name="instant">The instant.</param>
    public static DateTime Stored(Instant instant) => Instant.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds()).ToDateTimeUtc();

    /// <summary>The instant <paramref name="instant"/> as it is stored (06 §1, datetime2(3)).</summary>
    /// <param name="instant">The instant.</param>
    public static Instant Truncated(Instant instant) => Instant.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds());

    /// <summary>A change of the system at <paramref name="now"/>.</summary>
    /// <param name="now">Now.</param>
    public void Touch(Instant now) => UpdatedAtUtc = Stored(now);
}
