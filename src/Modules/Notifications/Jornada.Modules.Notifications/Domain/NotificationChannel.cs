namespace Jornada.Modules.Notifications.Domain;

/// <summary>
/// A channel a notification reaches its recipient by (RF-NOT-001, 05 §10.1). <see cref="InApp"/> is the notification itself (06 ENT-Notification, in Mexico);
/// <see cref="Push"/> and <see cref="Email"/> are deliveries (06 ENT-NotificationDelivery) that leave Mexico and carry only generic text (D22, D26, D42).
/// </summary>
/// <remarks>
/// SMS is not a notification channel in the MVP (RF-NOT-001: only activation and OTP, RF-ADM-008), so it is not here although 06 lists <c>Sms</c> among the
/// channels of a delivery. The name is what a delivery stores (06 <c>Channel</c> vc(8)): never rename a member.
/// </remarks>
internal enum NotificationChannel
{
    /// <summary>The in-app center of the web and the app (RF-NOT-002): the full text, in Mexico.</summary>
    InApp,

    /// <summary>Push through FCM or APNs (ADR-013): generic text, the notification id and a deep link.</summary>
    Push,

    /// <summary>E-mail through Azure Communication Services (D42): generic text and a link that requires signing in.</summary>
    Email,
}
