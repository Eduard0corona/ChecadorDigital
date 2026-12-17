using Jornada.Modules.Notifications.Domain.Delivery;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// Sends one e-mail of a notification (05 §10.2 step 5: <c>IEmailSender</c>; ADR-013 decision 3; D58: an interface independent of the provider). Its types are
/// the module's, never the provider's: the adapter of ACS (<see cref="AcsEmailSender"/>) is one implementation, and the tests use their own.
/// </summary>
internal interface IEmailSender
{
    /// <summary>
    /// Sends <paramref name="email"/> once, without retrying: whether to try again is decided by <see cref="EmailRetryPolicy"/>, which retries only an answer
    /// that proves the provider did not take the message. It never throws for an answer of the provider; it may throw when the attempt is cancelled.
    /// </summary>
    /// <param name="email">The e-mail.</param>
    /// <param name="cancellationToken">Cancels the attempt; its outcome is then unknown.</param>
    /// <returns>What the provider answered.</returns>
    Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken);
}

/// <summary>
/// The address an e-mail goes to (06 ENT-User <c>Email</c>, <b>DP</b>). It is read when the e-mail is sent and is never stored in <c>notif</c>, logged, put in
/// a metric or a span, nor written in a message of an error (08 PRV-029; invariant 9): <see cref="ToString"/> hides it, so an interpolation by mistake
/// writes nothing of the person.
/// </summary>
internal sealed class EmailRecipientAddress
{
    /// <summary>The address.</summary>
    /// <param name="value">The address as the account has it.</param>
    public EmailRecipientAddress(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>The address, for the provider and nothing else.</summary>
    public string Value { get; }

    /// <summary>Never the address.</summary>
    public override string ToString() => "[address]";
}

/// <summary>An e-mail of a notification, already written: generic (D22, D26), in plain text, with the link that opens the notification after signing in.</summary>
/// <param name="OperationId">
/// The id the provider gets for this attempt (ACS <c>Operation-Id</c>): the same for every attempt of the same delivery
/// (<see cref="EmailOperationIds"/>). It names no person.
/// </param>
/// <param name="To">Who it goes to.</param>
/// <param name="Subject">The subject: the generic text of its event.</param>
/// <param name="PlainText">The body, in plain text.</param>
internal sealed record OutgoingEmail(Guid OperationId, EmailRecipientAddress To, string Subject, string PlainText)
{
    /// <summary>Never the address nor the text.</summary>
    public override string ToString() => $"{nameof(OutgoingEmail)} {{ {nameof(OperationId)} = {OperationId:D} }}";
}

/// <summary>What the provider answered for an e-mail.</summary>
/// <param name="Outcome">The answer.</param>
/// <param name="ProviderMessageId">The id the provider gave the message (ACS: the id of the operation), when it accepted it; ASCII, at most 128 characters.</param>
internal sealed record EmailReceipt(EmailOutcome Outcome, string? ProviderMessageId)
{
    /// <summary>An answer that tells nothing: the attempt broke before the provider answered.</summary>
    public static EmailReceipt Unknown { get; } = new(EmailOutcome.Unknown, ProviderMessageId: null);
}

/// <summary>The sender while e-mail is off (D58): nothing reaches it, because the job of e-mail does not run; if something did, it refuses before sending.</summary>
internal sealed class DisabledEmailSender : IEmailSender
{
    /// <summary>The one instance.</summary>
    public static DisabledEmailSender Instance { get; } = new();

    /// <inheritdoc />
    public Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken) =>
        throw new InvalidOperationException($"E-mail is off in this environment ({EmailDeliveryOptions.Section}:Enabled, D58): nothing is sent.");
}
