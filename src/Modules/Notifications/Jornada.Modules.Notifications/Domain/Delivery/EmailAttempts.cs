using NodaTime;

namespace Jornada.Modules.Notifications.Domain.Delivery;

/// <summary>What the e-mail provider answered for one message (ACS; ADR-013 decision 3). Provider-independent: the adapter maps its answer to one of these.</summary>
internal enum EmailOutcome
{
    /// <summary>The provider accepted the message (ACS: 202).</summary>
    Accepted,

    /// <summary>The provider refused it for now because of its limits (429): it did not take the message, and a later attempt may pass.</summary>
    Throttled,

    /// <summary>
    /// The provider was not available (503), or it refused the identity of the worker (401, 403, or no token came): it did not take the message, and a later
    /// attempt may pass once the identity or its role is fixed.
    /// </summary>
    Unavailable,

    /// <summary>The provider refused the message for a reason that retrying does not fix (another 4xx: the request, the sender, the recipient).</summary>
    Rejected,

    /// <summary>
    /// Nobody knows whether the provider took the message: the request timed out, the connection broke, the attempt was cancelled, the provider answered a
    /// 5xx other than 503, or the sender threw.
    /// </summary>
    Unknown,
}

/// <summary>Why an e-mail delivery failed or is retried (stored in 06 <c>LastErrorCode</c>). The name is what is stored: never rename a member.</summary>
/// <remarks>A code of letters and digits, never a message of the provider nor an address (CK_NotificationDelivery_LastErrorCode), and never a <see cref="SkipReason"/>.</remarks>
internal enum EmailFailure
{
    /// <summary><see cref="EmailOutcome.Throttled"/>.</summary>
    ProviderThrottled,

    /// <summary><see cref="EmailOutcome.Unavailable"/>.</summary>
    ProviderUnavailable,

    /// <summary><see cref="EmailOutcome.Rejected"/>.</summary>
    ProviderRejected,

    /// <summary><see cref="EmailOutcome.Unknown"/>, or an attempt that was claimed and never recorded its outcome (the worker stopped while it sent).</summary>
    OutcomeUnknown,
}

/// <summary>What follows an attempt of an e-mail delivery.</summary>
/// <param name="Status"><see cref="DeliveryStatus.Sent"/>, <see cref="DeliveryStatus.Pending"/> (retried later) or <see cref="DeliveryStatus.Failed"/>.</param>
/// <param name="Failure">Why it was not sent; null exactly when it was.</param>
internal sealed record EmailAttemptDecision(DeliveryStatus Status, EmailFailure? Failure);

/// <summary>
/// The retries of an e-mail delivery (05 §10.2 step 5; BLK-F1-021 part 21f). Pure: the job of e-mail reads the deliveries that are due and stores what this
/// decides.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c>: an e-mail is sent at most once. Only an answer that proves the provider did not take the message (<see cref="EmailOutcome.Throttled"/>,
/// <see cref="EmailOutcome.Unavailable"/>) is retried. An attempt whose outcome is unknown (a timeout, a broken connection, a 500) is never retried: the
/// provider may have taken it, and a second e-mail with the same notice is worse than a lost one, because the notification is always in-app (05 §10.2
/// step 4). The retries are persisted between runs of the job (<c>Attempts</c> and <c>LastErrorCode</c>), not in the process: a retry in the process
/// (<c>Microsoft.Extensions.Http.Resilience</c>, 05 §10.2) would repeat a request whose outcome is unknown.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the waits are counted from the delivery of the notification (06 <c>DeliverAfterUtc</c>), not from the last attempt, because
/// <c>notif.NotificationDelivery</c> stores no instant of an attempt and this part adds no column: attempt 2 is due 1 minute after it, attempt 3 after 6
/// and attempt 4 after 21 (waits of 1, 5 and 15 minutes when the job runs on time). An operational setting, not a legal parameter (01 §5). With a backlog
/// (the job stopped, or e-mail was turned on with old deliveries pending) every wait is already over: the job then makes at most one attempt per delivery
/// per run and one batch of retries per run, so the attempts of an old e-mail are about one run (a minute) apart, never in a burst. Counting from the last
/// attempt needs a column of 06 (<c>PA-021-25</c>).
/// </para>
/// </remarks>
internal static class EmailRetryPolicy
{
    /// <summary>The attempts an e-mail gets before it fails.</summary>
    public const int MaxAttempts = 4;

    /// <summary>The failures that are retried while attempts remain: those that prove the provider did not take the message.</summary>
    public static IReadOnlyList<EmailFailure> Retryable { get; } = [EmailFailure.ProviderThrottled, EmailFailure.ProviderUnavailable];

    /// <summary>How long after the delivery of its notification the next attempt of an e-mail is due.</summary>
    /// <param name="attemptsMade">The attempts already made, from 0 to <see cref="MaxAttempts"/> − 1.</param>
    public static Duration DueAfter(int attemptsMade)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attemptsMade);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(attemptsMade, MaxAttempts);
        return attemptsMade switch
        {
            0 => Duration.Zero,
            1 => Duration.FromMinutes(1),
            2 => Duration.FromMinutes(6),
            _ => Duration.FromMinutes(21),
        };
    }

    /// <summary>What follows attempt number <paramref name="attempt"/> of an e-mail, which the provider answered with <paramref name="outcome"/>.</summary>
    /// <param name="outcome">The answer of the provider.</param>
    /// <param name="attempt">The number of the attempt, from 1 to <see cref="MaxAttempts"/>.</param>
    public static EmailAttemptDecision After(EmailOutcome outcome, int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(attempt, MaxAttempts);
        var failure = outcome switch
        {
            EmailOutcome.Accepted => (EmailFailure?)null,
            EmailOutcome.Throttled => EmailFailure.ProviderThrottled,
            EmailOutcome.Unavailable => EmailFailure.ProviderUnavailable,
            EmailOutcome.Rejected => EmailFailure.ProviderRejected,
            EmailOutcome.Unknown => EmailFailure.OutcomeUnknown,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "An answer of the provider this policy does not know."),
        };
        if (failure is null)
        {
            return new(DeliveryStatus.Sent, Failure: null);
        }

        var retried = Retryable.Contains(failure.Value) && attempt < MaxAttempts;
        return new(retried ? DeliveryStatus.Pending : DeliveryStatus.Failed, failure);
    }
}
