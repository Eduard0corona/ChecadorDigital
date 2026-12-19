namespace Jornada.Modules.Notifications.Contracts;

/// <summary>
/// Marker of the Notifications contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go here: since
/// BLK-F1-009 part 9e, the port <c>NotificationRequests.INotificationRequests</c> (05 §3.4). It lets hosts and architecture tests locate the assembly with
/// <c>typeof(NotificationsContracts).Assembly</c>.
/// </summary>
public static class NotificationsContracts;
