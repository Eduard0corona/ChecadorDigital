using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Escalation;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Notifications.Persistence;

/// <summary>The channel of a notice of an escalated missing punch (06 ENT-MissingPunchEscalationNotice <c>Channel</c>). The name is what is stored.</summary>
internal enum EscalationNoticeChannel
{
    /// <summary>The web: the in-app notifications of its recipients (D59). E-mail and push, if they are added, are other channels and other notices.</summary>
    Web,
}

/// <summary>Where a notice of an escalated missing punch stands (06 ENT-MissingPunchEscalationNotice <c>Status</c>). The name is what is stored.</summary>
internal enum EscalationNoticeStatus
{
    /// <summary>Created, not delivered yet.</summary>
    Pending,

    /// <summary>The last attempt found no authorized recipient: the minimized alert of 05 §16 was raised, and the reconciliation retries it.</summary>
    Unroutable,

    /// <summary>The notifications of its authorized recipients were created, in the same transaction as this status (D59). Final.</summary>
    Delivered,

    /// <summary>The occurrence was no longer open when it was going to be delivered (<see cref="EscalationClosedReason"/>). Final.</summary>
    Closed,
}

/// <summary>Why a notice of an escalated missing punch closed without a delivery (06 ENT-MissingPunchEscalationNotice <c>ClosedReason</c>).</summary>
internal enum EscalationClosedReason
{
    /// <summary>The occurrence was resolved before the notice was delivered (RN-025: "si ya se resolvió, no avisa").</summary>
    Resolved,
}

/// <summary>
/// The notice of an occurrence of a missing punch that escalated (06 ENT-MissingPunchEscalationNotice; RN-025, D59; BLK-F1-021 part 21g-1): one per tenant,
/// occurrence and channel, whether the event <c>MissingPunchEscalatedV1</c> or the reconciliation (part 21g-2) creates it, and what happened to it. Only ids
/// and enumerations. <see cref="RowVersion"/> is the control of concurrency: two deliveries of the same occurrence at once do not both deliver it.
/// </summary>
/// <remarks>
/// <para>
/// Its retention is R-LAB with dissociation (06 §8, category «Solicitudes e incidencias»), not the 90 days of the notifications: without the row the
/// reconciliation would give the notice again. Only the retention role deletes or dissociates it (<c>Suppressible</c>); the application inserts it and
/// updates only its status.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 21g-1): every attempt that decides something (delivered, unroutable or closed) counts in <see cref="Attempts"/> and sets
/// <see cref="LastAttemptAtUtc"/>; the count stops at the largest <c>smallint</c> instead of failing a delivery (a notice retried every few minutes for
/// months). <c>SUPUESTO</c> (part 21g-2): so does a retry of the reconciliation that failed and was rolled back, which leaves its status as it was, so the
/// same run does not take it again and the next one takes it after the others.
/// </para>
/// </remarks>
internal sealed class MissingPunchEscalationNotice : ITenantOwned
{
    /// <summary>The tenant (row-level security).</summary>
    public TenantId TenantId { get; set; }

    /// <summary>The occurrence of the missing punch (06 ENT-MissingPunch <c>OccurrenceId</c>): with the tenant and the channel, the key.</summary>
    public Guid OccurrenceId { get; set; }

    /// <summary>The channel of the notice.</summary>
    public EscalationNoticeChannel Channel { get; set; }

    /// <summary>The row of Attendance when the notice was created; a move of the row changes it there, not the key here.</summary>
    public Guid MissingPunchId { get; set; }

    /// <summary>The worker of the missing punch.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The date of the workday of the missing punch.</summary>
    public DateOnly WorkdayDate { get; set; }

    /// <summary>The type of the punch that is missing.</summary>
    public MissingPunchKind MissingType { get; set; }

    /// <summary>The category of routing the event carried: a hint, never an authorization (the recipients are revalidated when it is delivered).</summary>
    public MissingPunchRecipient RecipientCategory { get; set; }

    /// <summary>Where the notice stands.</summary>
    public EscalationNoticeStatus Status { get; set; }

    /// <summary>The attempts that decided something.</summary>
    public short Attempts { get; set; }

    /// <summary>The last attempt.</summary>
    public DateTime? LastAttemptAtUtc { get; set; }

    /// <summary>When the notifications of its recipients were created; set exactly when it is <see cref="EscalationNoticeStatus.Delivered"/>.</summary>
    public DateTime? DeliveredAtUtc { get; set; }

    /// <summary>Why it closed; set exactly when it is <see cref="EscalationNoticeStatus.Closed"/>.</summary>
    public EscalationClosedReason? ClosedReason { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>Whether nothing more happens to it: delivered or closed (RN-025: "sin recordatorios").</summary>
    public bool IsFinal => Status is EscalationNoticeStatus.Delivered or EscalationNoticeStatus.Closed;

    /// <summary>A new notice of the occurrence, <see cref="EscalationNoticeStatus.Pending"/>, created by the system at <paramref name="now"/>.</summary>
    /// <param name="occurrence">The occurrence and the category of its event.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="now">Now.</param>
    public static MissingPunchEscalationNotice Pending(EscalatedMissingPunch occurrence, EscalationNoticeChannel channel, Instant now)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        return new MissingPunchEscalationNotice
        {
            OccurrenceId = occurrence.OccurrenceId,
            Channel = channel,
            MissingPunchId = occurrence.MissingPunchId,
            EmployeeId = occurrence.EmployeeId,
            WorkdayDate = occurrence.WorkdayDate.ToDateOnly(),
            MissingType = occurrence.Kind,
            RecipientCategory = occurrence.Category,
            Status = EscalationNoticeStatus.Pending,
            CreatedAtUtc = Stored(now),
        };
    }

    /// <summary>The occurrence was no longer open: closed as <see cref="EscalationClosedReason.Resolved"/>, without notifications.</summary>
    /// <param name="now">Now.</param>
    /// <exception cref="InvalidOperationException">It is final already.</exception>
    public void Close(Instant now)
    {
        Attempt(now);
        Status = EscalationNoticeStatus.Closed;
        ClosedReason = EscalationClosedReason.Resolved;
    }

    /// <summary>No authorized recipient now: unroutable until a later attempt finds one.</summary>
    /// <param name="now">Now.</param>
    /// <exception cref="InvalidOperationException">It is final already.</exception>
    public void MarkUnroutable(Instant now)
    {
        Attempt(now);
        Status = EscalationNoticeStatus.Unroutable;
    }

    /// <summary>Delivered: only in the same transaction that creates the notifications of its recipients (D59).</summary>
    /// <param name="now">Now.</param>
    /// <exception cref="InvalidOperationException">It is final already.</exception>
    public void MarkDelivered(Instant now)
    {
        Attempt(now);
        Status = EscalationNoticeStatus.Delivered;
        DeliveredAtUtc = Stored(now);
    }

    /// <summary>06 §1: datetime2(3).</summary>
    private static DateTime Stored(Instant instant) => Instant.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds()).ToDateTimeUtc();

    private void Attempt(Instant now)
    {
        if (IsFinal)
        {
            throw new InvalidOperationException($"A notice {Status} is final: it is neither delivered nor closed again (RN-025, no reminders).");
        }

        Attempts = Attempts == short.MaxValue ? short.MaxValue : (short)(Attempts + 1);
        LastAttemptAtUtc = Stored(now);
        UpdatedAtUtc = LastAttemptAtUtc;
    }
}
