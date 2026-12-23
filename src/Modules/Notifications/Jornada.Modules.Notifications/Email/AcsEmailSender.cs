using Azure;
using Azure.Communication.Email;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Identity;
using Jornada.Modules.Notifications.Domain.Delivery;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// <see cref="IEmailSender"/> over Azure Communication Services Email (05 §19.1; D42; ADR-013 decision 3; BLK-F1-021 part 21f), with the official SDK
/// (<c>Azure.Communication.Email</c>) and the managed identity of the worker: no connection string and no access key exist, so none is in Key Vault either
/// (invariant 11). Each e-mail is plain text, to one recipient, without tracking of opens or clicks.
/// </summary>
/// <remarks>
/// <para>
/// One request per e-mail and no retry in the SDK (<c>MaxRetries = 0</c>): <see cref="EmailRetryPolicy"/> retries only the answers that prove ACS did not take
/// the message, between runs of the job. The send waits for ACS to accept the operation (<see cref="WaitUntil.Started"/>: the 202), not for the delivery to
/// the mailbox: what ACS reports after it goes to its delivery logs (D42), not to <c>notif</c>.
/// </para>
/// <para>
/// The logs and the spans of the SDK are off (<c>IsLoggingEnabled</c>, <c>IsDistributedTracingEnabled</c>): the message of an error of ACS may repeat the
/// address, and neither a log nor a span carries it (08 PRV-029; invariant 9). This class logs only the status of the answer and the type of an exception.
/// </para>
/// </remarks>
internal sealed partial class AcsEmailSender : IEmailSender
{
    /// <summary>How long one request waits for ACS: past it the outcome is unknown, and it is not retried.</summary>
    public static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(30);

    private const int MaxProviderMessageIdLength = 128;

    private readonly EmailClient _client;
    private readonly string _senderAddress;
    private readonly ILogger<AcsEmailSender> _logger;

    /// <summary>A sender over <paramref name="client"/>, from <paramref name="senderAddress"/>.</summary>
    /// <param name="client">The client of ACS (<see cref="Create"/>).</param>
    /// <param name="senderAddress">The address that sends, of a verified domain.</param>
    /// <param name="logger">The logger.</param>
    public AcsEmailSender(EmailClient client, string senderAddress, ILogger<AcsEmailSender> logger)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(senderAddress);
        ArgumentNullException.ThrowIfNull(logger);
        _client = client;
        _senderAddress = senderAddress;
        _logger = logger;
    }

    /// <summary>The sender of the options, entering ACS with <paramref name="credential"/> (the managed identity of the worker).</summary>
    /// <param name="options">The options, with e-mail on (<see cref="EmailDeliveryOptionsValidator"/>).</param>
    /// <param name="credential">The credential of the identity of the worker.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="transport">The transport of the requests; null for the one of the SDK (the tests pass one that never leaves the process).</param>
    public static AcsEmailSender Create(
        EmailDeliveryOptions options, TokenCredential credential, ILogger<AcsEmailSender> logger, HttpPipelineTransport? transport = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(credential);
        if (!options.Enabled || options.Endpoint is null || string.IsNullOrWhiteSpace(options.SenderAddress))
        {
            throw new InvalidOperationException($"The sender of ACS needs e-mail on, with its endpoint and its sender ({EmailDeliveryOptions.Section}).");
        }

        var clientOptions = new EmailClientOptions(EmailClientOptions.ServiceVersion.V2023_03_31);
        clientOptions.Retry.MaxRetries = 0;
        clientOptions.Retry.NetworkTimeout = NetworkTimeout;
        clientOptions.Diagnostics.IsLoggingEnabled = false;
        clientOptions.Diagnostics.IsLoggingContentEnabled = false;
        clientOptions.Diagnostics.IsDistributedTracingEnabled = false;
        if (transport is not null)
        {
            clientOptions.Transport = transport;
        }

        return new AcsEmailSender(new EmailClient(options.Endpoint, credential, clientOptions), options.SenderAddress, logger);
    }

    /// <inheritdoc />
    public async Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        var message = new EmailMessage(
            _senderAddress,
            new EmailRecipients(new List<EmailAddress> { new(email.To.Value) }),
            new EmailContent(email.Subject) { PlainText = email.PlainText })
        {
            UserEngagementTrackingDisabled = true,
        };

        try
        {
            var operation = await _client.SendAsync(WaitUntil.Started, message, email.OperationId, cancellationToken).ConfigureAwait(false);
            return new EmailReceipt(EmailOutcome.Accepted, ProviderMessageIdOf(operation.Id, email.OperationId));
        }
        catch (RequestFailedException failure)
        {
            var outcome = OutcomeOf(failure.Status);
            LogRefused(_logger, failure.Status, outcome);
            return new EmailReceipt(outcome, ProviderMessageId: null);
        }
        catch (AuthenticationFailedException failure)
        {
            // The token of the managed identity did not come: the request never left, so ACS did not take the message and a later attempt may pass.
            LogNoToken(_logger, failure.GetType().Name);
            return new EmailReceipt(EmailOutcome.Unavailable, ProviderMessageId: null);
        }
        catch (OperationCanceledException failure) when (!cancellationToken.IsCancellationRequested)
        {
            // The timeout of the request (NetworkTimeout), not a cancellation of the caller: ACS may have taken it.
            LogUnknown(_logger, failure.GetType().Name);
            return EmailReceipt.Unknown;
        }
    }

    /// <summary>What an error answer of ACS means for the message.</summary>
    /// <param name="status">The HTTP status; 0 when no answer came (a broken connection).</param>
    internal static EmailOutcome OutcomeOf(int status) => status switch
    {
        429 => EmailOutcome.Throttled,
        503 => EmailOutcome.Unavailable,

        // The token was refused (no role on the resource, another tenant of Entra ID): the request was not processed, so a later attempt may pass.
        401 or 403 => EmailOutcome.Unavailable,
        408 => EmailOutcome.Unknown,
        >= 400 and < 500 => EmailOutcome.Rejected,
        _ => EmailOutcome.Unknown,
    };

    // ACS names the operation with the id it was given; anything else that is not a short visible ASCII id is replaced by that id (CK_..._ProviderMessageId).
    private static string ProviderMessageIdOf(string? id, Guid operationId) =>
        id is { Length: > 0 and <= MaxProviderMessageIdLength } && id.All(static character => character is >= '!' and <= '~')
            ? id
            : operationId.ToString("D");

    [LoggerMessage(EventId = 2111, Level = LogLevel.Warning, Message = "ACS answered {Status} to an e-mail of a notification ({Outcome}).")]
    private static partial void LogRefused(ILogger logger, int status, EmailOutcome outcome);

    [LoggerMessage(EventId = 2112, Level = LogLevel.Warning, Message = "The managed identity gave no token for ACS ({ExceptionType}); the e-mail was not sent and is retried.")]
    private static partial void LogNoToken(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 2113, Level = LogLevel.Warning, Message = "An e-mail of a notification timed out ({ExceptionType}); its outcome is unknown and it is not retried.")]
    private static partial void LogUnknown(ILogger logger, string exceptionType);
}
