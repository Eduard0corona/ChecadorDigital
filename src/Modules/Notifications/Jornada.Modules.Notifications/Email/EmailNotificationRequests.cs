using Jornada.Modules.Notifications.Contracts.NotificationRequests;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Templates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// <see cref="INotificationRequests"/> over the e-mail of the notifications (D58; BLK-F1-009 part 9e): the same settings (<see cref="EmailDeliveryOptions"/>)
/// and the same sender (<see cref="IEmailSender"/>: ACS with the managed identity of the worker), so there is one adapter of the provider and no secret of
/// its own. The e-mail is written with <see cref="ActivationEmailTemplate"/> and sent once; nothing of it is stored, logged or measured here. A sender that
/// throws (other than for the cancellation of the caller) leaves the outcome unknown, as in <see cref="EmailDeliveryJob"/>: the provider may have taken the
/// e-mail, and the message of the exception, which may name the address, never leaves this class.
/// </summary>
/// <param name="options">The e-mail of this environment.</param>
/// <param name="sender">The sender of the environment: the one that refuses while e-mail is off, ACS with it on, or the one of a test.</param>
/// <param name="logger">The log of a sender that threw: the type of its exception only.</param>
internal sealed partial class EmailNotificationRequests(IOptions<EmailDeliveryOptions> options, IEmailSender sender, ILogger<EmailNotificationRequests> logger)
    : INotificationRequests
{
    /// <inheritdoc />
    public bool EmailEnabled => options.Value.Enabled;

    /// <inheritdoc />
    public async Task<ActivationEmailOutcome> SendActivationEmailAsync(ActivationEmail email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        if (!EmailEnabled)
        {
            return ActivationEmailOutcome.Disabled;
        }

        var message = ActivationEmailTemplate.Render(email.Code);
        EmailReceipt receipt;
        try
        {
            receipt = await sender.SendAsync(new OutgoingEmail(email.OperationId, new EmailRecipientAddress(email.Address), message.Title, message.Body), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Whatever the sender throws, the provider may have taken the e-mail: its outcome is unknown.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogSenderThrew(logger, exception.GetType().Name);
            return ActivationEmailOutcome.Unknown;
        }

        return receipt.Outcome switch
        {
            EmailOutcome.Accepted => ActivationEmailOutcome.Sent,
            EmailOutcome.Throttled or EmailOutcome.Unavailable => ActivationEmailOutcome.NotSentRetry,
            EmailOutcome.Rejected => ActivationEmailOutcome.Rejected,
            _ => ActivationEmailOutcome.Unknown,
        };
    }

    [LoggerMessage(EventId = 2120, Level = LogLevel.Warning, Message = "The sender of e-mail threw ({ExceptionType}) on an activation e-mail; its outcome is unknown.")]
    private static partial void LogSenderThrew(ILogger logger, string exceptionType);
}
