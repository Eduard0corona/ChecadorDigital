namespace Jornada.Modules.Notifications.Domain.Delivery;

/// <summary>The status of a delivery (06 ENT-NotificationDelivery <c>Status</c> vc(16)). The name is what is stored: never rename a member.</summary>
internal enum DeliveryStatus
{
    /// <summary>To be sent, or to be sent again.</summary>
    Pending,

    /// <summary>The provider accepted it.</summary>
    Sent,

    /// <summary>It did not arrive and will not be retried.</summary>
    Failed,

    /// <summary>It was not attempted, for the <see cref="SkipReason"/> it records.</summary>
    Skipped,
}

/// <summary>Why a delivery was not attempted (stored in 06 <c>LastErrorCode</c>). The name is what is stored: never rename a member.</summary>
internal enum SkipReason
{
    /// <summary>The channel is turned off in this environment: e-mail until ACS is provisioned (D58), push until the app and its accounts exist (D60).</summary>
    ChannelDisabled,

    /// <summary>The recipient has no active push token (06 ENT-DeviceToken).</summary>
    NoPushToken,

    /// <summary>The recipient has no e-mail address.</summary>
    NoEmailAddress,
}

/// <summary>What a recipient can be reached by, read when the notification is created.</summary>
/// <param name="ActivePushTokens">How many active push tokens the recipient has (06 ENT-DeviceToken <c>Status</c>).</param>
/// <param name="HasEmailAddress">Whether the recipient has an e-mail address.</param>
internal sealed record RecipientReach(int ActivePushTokens, bool HasEmailAddress);

/// <summary>The external channels turned on in this environment (D58: e-mail off until ACS is provisioned; D60: push off until the app exists).</summary>
/// <param name="PushEnabled">Whether push is on.</param>
/// <param name="EmailEnabled">Whether e-mail is on.</param>
internal sealed record ChannelSwitches(bool PushEnabled, bool EmailEnabled)
{
    /// <summary>Both off: the default of every environment until the owner turns a channel on (D58).</summary>
    public static ChannelSwitches Off { get; } = new(PushEnabled: false, EmailEnabled: false);
}

/// <summary>A delivery the notification gets: one per channel (06 PK <c>(TenantId, NotificationId, Channel)</c>).</summary>
/// <param name="Channel"><see cref="NotificationChannel.Push"/> or <see cref="NotificationChannel.Email"/>.</param>
/// <param name="IsFallback">Whether it exists only because a push did not or could not arrive (RF-NOT-001 CA2).</param>
/// <param name="Skip">Why it is not attempted; null if it is.</param>
internal sealed record PlannedDelivery(NotificationChannel Channel, bool IsFallback, SkipReason? Skip)
{
    /// <summary>Its first status: <see cref="DeliveryStatus.Pending"/>, or <see cref="DeliveryStatus.Skipped"/> with its reason.</summary>
    public DeliveryStatus InitialStatus => Skip is null ? DeliveryStatus.Pending : DeliveryStatus.Skipped;

    /// <summary>Whether it is attempted.</summary>
    public bool IsAttempted => Skip is null;
}

/// <summary>The deliveries of a new notification and the channels it reaches.</summary>
/// <param name="Deliveries">The deliveries, push first; in-app is the notification itself and is not one of them.</param>
internal sealed record DeliveryPlan(IReadOnlyList<PlannedDelivery> Deliveries)
{
    /// <summary>The channels the notification is attempted on: always in-app, then each delivery that is attempted.</summary>
    public IReadOnlyList<NotificationChannel> Attempted =>
        [NotificationChannel.InApp, .. Deliveries.Where(static delivery => delivery.IsAttempted).Select(static delivery => delivery.Channel)];

    /// <summary>The delivery of <paramref name="channel"/>; null if there is none.</summary>
    /// <param name="channel">The channel.</param>
    public PlannedDelivery? For(NotificationChannel channel) => Deliveries.SingleOrDefault(delivery => delivery.Channel == channel);
}

/// <summary>What a push provider answered for one token (FCM HTTP v1, APNs; ADR-013).</summary>
internal enum PushTokenResult
{
    /// <summary>The provider accepted the message for the token.</summary>
    Accepted,

    /// <summary>The token is no longer valid: FCM <c>UNREGISTERED</c>, APNs 410 or <c>BadDeviceToken</c> (05 §10.2 step 5).</summary>
    InvalidToken,

    /// <summary>A failure that may pass: a timeout, a 429 or a 5xx.</summary>
    Retryable,

    /// <summary>A failure that retrying does not fix and that is not the token's fault, such as a credential of the provider.</summary>
    Rejected,
}

/// <summary>What the provider answered for one token of the recipient.</summary>
/// <param name="TokenId">The token (06 ENT-DeviceToken <c>Id</c>; never the token itself, which is personal data).</param>
/// <param name="Result">The answer.</param>
internal sealed record PushTokenOutcome(Guid TokenId, PushTokenResult Result);

/// <summary>What follows an attempt of a push.</summary>
/// <param name="PushStatus">The new status of the push delivery: <see cref="DeliveryStatus.Sent"/>, <see cref="DeliveryStatus.Pending"/> (retried),
/// <see cref="DeliveryStatus.Failed"/> or, when it had no token left to be sent to, <see cref="DeliveryStatus.Skipped"/>.</param>
/// <param name="PushSkip">Why the push was not attempted (stored in 06 <c>LastErrorCode</c>); present exactly when <paramref name="PushStatus"/> is
/// <see cref="DeliveryStatus.Skipped"/>.</param>
/// <param name="TokensToInvalidate">The tokens to mark invalid (RF-NOT-001 CA2).</param>
/// <param name="TokensToRetry">The tokens the retry sends to.</param>
/// <param name="EmailFallback">The e-mail delivery to add because the push did not arrive; null if none is added.</param>
internal sealed record PushAttemptDecision(
    DeliveryStatus PushStatus,
    SkipReason? PushSkip,
    IReadOnlyList<Guid> TokensToInvalidate,
    IReadOnlyList<Guid> TokensToRetry,
    PlannedDelivery? EmailFallback);

/// <summary>
/// The channels a notification goes by, and the fall to in-app and e-mail when a push does not arrive (RF-NOT-001 CA2; 05 §10.2 step 5; 09 §7.1 rule 6). Pure:
/// the caller reads the tokens, the address and the switches, and stores what it decides.
/// </summary>
/// <remarks>
/// <para>
/// The notification is always in-app (05 §10.2 step 4); in-app is in Mexico and is never skipped. Push is attempted when it is a default channel of the event,
/// push is on and the recipient has an active token. E-mail is attempted when it is a default channel, or as the fallback of a push that is not attempted or
/// did not arrive, while e-mail is on (D58) and the recipient has an address. A channel that is a default but is not attempted is recorded as
/// <see cref="DeliveryStatus.Skipped"/> with its reason, so the record of deliveries (RF-NOT-001) says why a person got only the in-app notification.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a push that cannot be attempted (push off, D60, or no active token) falls to e-mail like one rejected for an invalid token: RF-NOT-001 CA2 is
/// about the token, but in both cases the push does not arrive and the e-mail carries the same generic text (D26). The same for a push that failed after its
/// retries or that the provider rejected. The preferences of RF-NOT-004 (BLK-F2-007) will narrow this fallback ("según las preferencias").
/// </para>
/// <para>
/// <c>SUPUESTO:</c> with several tokens, the push arrived if the provider accepted it for any of them; only the tokens it rejected as invalid are marked, and
/// only the tokens with a failure that may pass are retried.
/// </para>
/// </remarks>
internal static class ChannelFallback
{
    /// <summary>The deliveries of a new notification.</summary>
    /// <param name="defaultChannels">The default channels of its event (09 §7.2).</param>
    /// <param name="reach">What the recipient can be reached by.</param>
    /// <param name="switches">The channels turned on.</param>
    public static DeliveryPlan Plan(IReadOnlyCollection<NotificationChannel> defaultChannels, RecipientReach reach, ChannelSwitches switches)
    {
        ArgumentNullException.ThrowIfNull(defaultChannels);
        ArgumentNullException.ThrowIfNull(reach);
        ArgumentNullException.ThrowIfNull(switches);
        ArgumentOutOfRangeException.ThrowIfNegative(reach.ActivePushTokens);

        var deliveries = new List<PlannedDelivery>();
        var pushFalls = false;
        if (defaultChannels.Contains(NotificationChannel.Push))
        {
            SkipReason? skip = !switches.PushEnabled ? SkipReason.ChannelDisabled
                : reach.ActivePushTokens == 0 ? SkipReason.NoPushToken
                : null;
            deliveries.Add(new(NotificationChannel.Push, IsFallback: false, skip));
            pushFalls = skip is not null;
        }

        var emailIsDefault = defaultChannels.Contains(NotificationChannel.Email);
        if (emailIsDefault || pushFalls)
        {
            deliveries.Add(Email(isFallback: !emailIsDefault, reach.HasEmailAddress, switches));
        }

        return new(deliveries);
    }

    /// <summary>What follows an attempt of the push delivery of a notification.</summary>
    /// <remarks>
    /// An attempt without outcomes is one that could not be made: every token it was meant for (the active tokens of the recipient, or those a retry was
    /// left with) was invalidated before it was sent, by another push or by the recipient. Like a push <see cref="Plan"/> skips for lack of a token, it is
    /// <see cref="DeliveryStatus.Skipped"/> with <see cref="SkipReason.NoPushToken"/> and falls to e-mail, with the same e-mail as <see cref="Plan"/>: none
    /// if the notification already has one, and skipped with its reason if e-mail is off (D58) or the recipient has no address.
    /// </remarks>
    /// <param name="outcomes">What the provider answered for each token the attempt was sent to; empty if no token was left to send it to.</param>
    /// <param name="attempt">The number of this attempt, from 1.</param>
    /// <param name="maxAttempts">The attempts a push gets before it fails (an operational setting, not a legal parameter).</param>
    /// <param name="existingEmail">The e-mail delivery the notification already has (a default channel or an earlier fallback); null if none.</param>
    /// <param name="hasEmailAddress">Whether the recipient has an e-mail address.</param>
    /// <param name="switches">The channels turned on.</param>
    /// <exception cref="ArgumentException">A token repeats, the existing delivery is not an e-mail, or the attempt numbers are out of range.</exception>
    public static PushAttemptDecision AfterPush(
        IReadOnlyList<PushTokenOutcome> outcomes,
        int attempt,
        int maxAttempts,
        PlannedDelivery? existingEmail,
        bool hasEmailAddress,
        ChannelSwitches switches)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        ArgumentNullException.ThrowIfNull(switches);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(attempt, maxAttempts);
        if (outcomes.Select(static outcome => outcome.TokenId).Distinct().Count() != outcomes.Count)
        {
            throw new ArgumentException("An attempt reaches each token once.", nameof(outcomes));
        }

        if (existingEmail is not null && existingEmail.Channel != NotificationChannel.Email)
        {
            throw new ArgumentException("The existing delivery is not the e-mail.", nameof(existingEmail));
        }

        if (outcomes.Count == 0)
        {
            return new(DeliveryStatus.Skipped, SkipReason.NoPushToken, [], [], EmailFallback(existingEmail, hasEmailAddress, switches));
        }

        var invalid = Tokens(outcomes, PushTokenResult.InvalidToken);
        if (outcomes.Any(static outcome => outcome.Result == PushTokenResult.Accepted))
        {
            return new(DeliveryStatus.Sent, PushSkip: null, invalid, [], EmailFallback: null);
        }

        var retryable = Tokens(outcomes, PushTokenResult.Retryable);
        if (retryable.Count > 0 && attempt < maxAttempts)
        {
            return new(DeliveryStatus.Pending, PushSkip: null, invalid, retryable, EmailFallback: null);
        }

        return new(DeliveryStatus.Failed, PushSkip: null, invalid, [], EmailFallback(existingEmail, hasEmailAddress, switches));
    }

    /// <summary>The e-mail a push that did not arrive falls to: none if the notification already has one (it never gets two).</summary>
    private static PlannedDelivery? EmailFallback(PlannedDelivery? existingEmail, bool hasEmailAddress, ChannelSwitches switches) =>
        existingEmail is null ? Email(isFallback: true, hasEmailAddress, switches) : null;

    private static PlannedDelivery Email(bool isFallback, bool hasEmailAddress, ChannelSwitches switches) =>
        new(NotificationChannel.Email, isFallback, !switches.EmailEnabled ? SkipReason.ChannelDisabled : !hasEmailAddress ? SkipReason.NoEmailAddress : null);

    private static IReadOnlyList<Guid> Tokens(IReadOnlyList<PushTokenOutcome> outcomes, PushTokenResult result) =>
        [.. outcomes.Where(outcome => outcome.Result == result).Select(static outcome => outcome.TokenId)];
}
