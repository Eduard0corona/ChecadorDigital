using Jornada.SharedKernel;

namespace Jornada.Modules.Notifications.Persistence;

/// <summary>
/// A row of <c>notif.NotificationDelivery</c> (06 ENT-NotificationDelivery, RF-NOT-001): the push or the e-mail of a <see cref="Notification"/>, one per
/// channel, as <see cref="Domain.Delivery.ChannelFallback"/> plans it and its attempts leave it. The text sent outside Mexico is generic (D22, D26) and is not
/// stored; neither is the token nor the address it went to.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21b): <see cref="Channel"/> is only <c>Push</c> or <c>Email</c>. In-app is the notification itself, and SMS is not a
/// notification channel in the MVP (RF-NOT-001), although 06 lists <c>Sms</c>.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 21b): <c>Suppressible</c>, like its notification: the application inserts it and moves its status, attempts, provider id, last error
/// and sending instant. The retention role has no direct DML on it since BLK-F1-033 part 33g-1f-2b: like its notification, it is suppressed only by the
/// signed boundary <c>retention.usp_SuppressNotifications</c>, before its notification (06 §8), which refuses it today.
/// </para>
/// </remarks>
internal sealed class NotificationDelivery : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid NotificationId { get; set; }

    /// <summary><see cref="Domain.NotificationChannel.Push"/> or <see cref="Domain.NotificationChannel.Email"/>.</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary><see cref="Domain.Delivery.DeliveryStatus"/>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The attempts made; 0 until the first one.</summary>
    public short Attempts { get; set; }

    /// <summary>The id the provider gave the message (FCM, APNs, ACS), after an attempt.</summary>
    public string? ProviderMessageId { get; set; }

    /// <summary>
    /// Why it was not attempted (<see cref="Domain.Delivery.SkipReason"/>, exactly when <see cref="Status"/> is <c>Skipped</c>, 21a), or the code of the last
    /// failure: a code of letters and digits, never a message, an address or a token.
    /// </summary>
    public string? LastErrorCode { get; set; }

    /// <summary>When the provider accepted it; present exactly when <see cref="Status"/> is <c>Sent</c>.</summary>
    public DateTime? SentAtUtc { get; set; }
}
