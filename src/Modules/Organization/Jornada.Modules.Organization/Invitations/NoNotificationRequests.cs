using Jornada.Modules.Notifications.Contracts.NotificationRequests;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>
/// <see cref="INotificationRequests"/> of a host without the module Notifications: e-mail is off and nothing is sent. Notifications replaces it
/// (<c>AddNotificationsModule</c>); without it nobody is invited by e-mail, and the container still resolves the handlers of the module.
/// </summary>
internal sealed class NoNotificationRequests : INotificationRequests
{
    public bool EmailEnabled => false;

    public Task<ActivationEmailOutcome> SendActivationEmailAsync(ActivationEmail email, CancellationToken cancellationToken) =>
        Task.FromResult(ActivationEmailOutcome.Disabled);
}
