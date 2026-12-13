using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Templates;

namespace Jornada.Modules.Notifications.Tests.Delivery;

/// <summary>
/// The channels a notification goes by and the fall to in-app and e-mail when a push does not arrive (RF-NOT-001 CA2 in its decision; 05 §10.2 step 5;
/// 09 §7.1 rule 6), with e-mail off by default until ACS is provisioned (D58) and push off until the app exists (D60).
/// </summary>
public sealed class ChannelFallbackTests
{
    private static readonly NotificationChannel[] PushInAppEmail = [NotificationChannel.Push, NotificationChannel.InApp, NotificationChannel.Email];
    private static readonly NotificationChannel[] PushInApp = [NotificationChannel.Push, NotificationChannel.InApp];
    private static readonly NotificationChannel[] InAppEmail = [NotificationChannel.InApp, NotificationChannel.Email];
    private static readonly ChannelSwitches BothOn = new(PushEnabled: true, EmailEnabled: true);
    private static readonly RecipientReach Reachable = new(ActivePushTokens: 2, HasEmailAddress: true);
    private static readonly Guid Phone = Guid.Parse("0193f3aa-0000-7000-8000-000000000001");
    private static readonly Guid Tablet = Guid.Parse("0193f3aa-0000-7000-8000-000000000002");

    [Fact]
    public void With_every_channel_on_and_reachable_the_notification_goes_by_its_default_channels_only()
    {
        var plan = ChannelFallback.Plan(PushInAppEmail, Reachable, BothOn);

        plan.Deliveries.ShouldBe([new(NotificationChannel.Push, false, null), new(NotificationChannel.Email, false, null)]);
        plan.Attempted.ShouldBe(PushInAppEmail.Order());

        ChannelFallback.Plan(PushInApp, Reachable, BothOn).Deliveries.ShouldBe([new(NotificationChannel.Push, false, null)]);
        ChannelFallback.Plan([NotificationChannel.InApp], Reachable, BothOn).Deliveries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, 2, nameof(SkipReason.ChannelDisabled))]
    [InlineData(true, 0, nameof(SkipReason.NoPushToken))]
    public void A_push_that_cannot_be_attempted_is_skipped_with_its_reason_and_falls_to_email(bool pushEnabled, int tokens, string skipReason)
    {
        var reason = Enum.Parse<SkipReason>(skipReason);
        var plan = ChannelFallback.Plan(PushInApp, new(tokens, HasEmailAddress: true), BothOn with { PushEnabled = pushEnabled });

        plan.For(NotificationChannel.Push).ShouldBe(new(NotificationChannel.Push, false, reason));
        plan.For(NotificationChannel.Push)!.InitialStatus.ShouldBe(DeliveryStatus.Skipped);
        plan.For(NotificationChannel.Email).ShouldBe(new(NotificationChannel.Email, IsFallback: true, null));
        plan.For(NotificationChannel.Email)!.InitialStatus.ShouldBe(DeliveryStatus.Pending);
        plan.Attempted.ShouldBe([NotificationChannel.InApp, NotificationChannel.Email]);
    }

    [Fact]
    public void D58_with_email_off_by_its_flag_a_push_that_cannot_be_attempted_leaves_the_notification_in_app_only()
    {
        var plan = ChannelFallback.Plan(PushInApp, new(ActivePushTokens: 0, HasEmailAddress: true), ChannelSwitches.Off);

        plan.Deliveries.ShouldBe([new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, true, SkipReason.ChannelDisabled)]);
        plan.Attempted.ShouldBe([NotificationChannel.InApp]);
    }

    [Fact]
    public void An_email_default_channel_is_skipped_when_email_is_off_or_the_recipient_has_no_address_and_is_never_a_fallback()
    {
        ChannelFallback.Plan(InAppEmail, Reachable, BothOn with { EmailEnabled = false }).Deliveries
            .ShouldBe([new(NotificationChannel.Email, false, SkipReason.ChannelDisabled)]);
        ChannelFallback.Plan(InAppEmail, Reachable with { HasEmailAddress = false }, BothOn).Deliveries
            .ShouldBe([new(NotificationChannel.Email, false, SkipReason.NoEmailAddress)]);

        // Push and e-mail as defaults: a push that cannot be attempted adds no second e-mail.
        ChannelFallback.Plan(PushInAppEmail, Reachable with { ActivePushTokens = 0 }, BothOn).Deliveries
            .ShouldBe([new(NotificationChannel.Push, false, SkipReason.NoPushToken), new(NotificationChannel.Email, false, null)]);
    }

    [Fact]
    public void The_events_of_the_catalog_reach_their_recipients_in_app_only_while_push_and_email_are_off()
    {
        foreach (var definition in NotificationCatalog.All)
        {
            var plan = ChannelFallback.Plan(definition.DefaultChannels, Reachable, ChannelSwitches.Off);

            plan.Attempted.ShouldBe([NotificationChannel.InApp], definition.CatalogId);
            plan.Deliveries.ShouldAllBe(delivery => delivery.Skip == SkipReason.ChannelDisabled, definition.CatalogId);
        }
    }

    [Fact]
    public void A_push_rejected_for_an_invalid_token_marks_the_token_and_falls_to_in_app_and_email()
    {
        var plan = ChannelFallback.Plan(PushInApp, Reachable with { ActivePushTokens = 1 }, BothOn);

        var decision = ChannelFallback.AfterPush(
            [new(Phone, PushTokenResult.InvalidToken)], attempt: 1, maxAttempts: 3, plan.For(NotificationChannel.Email), hasEmailAddress: true, BothOn);

        decision.PushStatus.ShouldBe(DeliveryStatus.Failed);
        decision.PushSkip.ShouldBeNull();
        decision.TokensToInvalidate.ShouldBe([Phone]);
        decision.TokensToRetry.ShouldBeEmpty();
        decision.EmailFallback.ShouldBe(new(NotificationChannel.Email, IsFallback: true, null));
    }

    [Fact]
    public void D58_a_push_rejected_for_an_invalid_token_with_email_off_leaves_the_notification_in_app_only()
    {
        var decision = ChannelFallback.AfterPush(
            [new(Phone, PushTokenResult.InvalidToken)], attempt: 1, maxAttempts: 3, existingEmail: null, hasEmailAddress: true, BothOn with { EmailEnabled = false });

        decision.TokensToInvalidate.ShouldBe([Phone]);
        decision.EmailFallback.ShouldBe(new(NotificationChannel.Email, IsFallback: true, SkipReason.ChannelDisabled));
        decision.EmailFallback!.IsAttempted.ShouldBeFalse();
    }

    [Fact]
    public void A_push_accepted_for_any_token_arrived_and_only_the_invalid_tokens_are_marked()
    {
        var decision = ChannelFallback.AfterPush(
            [new(Phone, PushTokenResult.InvalidToken), new(Tablet, PushTokenResult.Accepted)], attempt: 1, maxAttempts: 3, existingEmail: null, hasEmailAddress: true, BothOn);

        ShouldBe(decision, DeliveryStatus.Sent, invalidate: [Phone], retry: [], emailFallback: null);
    }

    [Fact]
    public void A_failure_that_may_pass_is_retried_on_its_tokens_until_the_attempts_run_out_and_then_falls_to_email()
    {
        var outcomes = new PushTokenOutcome[] { new(Phone, PushTokenResult.Retryable), new(Tablet, PushTokenResult.InvalidToken) };

        var retry = ChannelFallback.AfterPush(outcomes, attempt: 2, maxAttempts: 3, existingEmail: null, hasEmailAddress: true, BothOn);
        ShouldBe(retry, DeliveryStatus.Pending, invalidate: [Tablet], retry: [Phone], emailFallback: null);

        var last = ChannelFallback.AfterPush(outcomes, attempt: 3, maxAttempts: 3, existingEmail: null, hasEmailAddress: true, BothOn);
        ShouldBe(last, DeliveryStatus.Failed, invalidate: [Tablet], retry: [], new(NotificationChannel.Email, IsFallback: true, null));
    }

    [Fact]
    public void A_push_the_provider_rejects_for_another_reason_fails_without_marking_the_token_and_falls_to_email()
    {
        var decision = ChannelFallback.AfterPush(
            [new(Phone, PushTokenResult.Rejected)], attempt: 1, maxAttempts: 3, existingEmail: null, hasEmailAddress: false, BothOn);

        ShouldBe(decision, DeliveryStatus.Failed, invalidate: [], retry: [], new(NotificationChannel.Email, IsFallback: true, SkipReason.NoEmailAddress));
    }

    [Fact]
    public void A_notification_that_already_has_its_email_gets_no_second_one()
    {
        var plan = ChannelFallback.Plan(PushInAppEmail, Reachable, BothOn);

        ChannelFallback.AfterPush([new(Phone, PushTokenResult.InvalidToken)], 1, 3, plan.For(NotificationChannel.Email), hasEmailAddress: true, BothOn)
            .EmailFallback.ShouldBeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_push_left_without_tokens_before_it_is_sent_is_skipped_for_lack_of_a_token_and_falls_to_email(int attempt)
    {
        // Pending, on its first attempt or on a retry, and every token it was meant for was invalidated before it was sent (by another push, or by the
        // recipient): nothing is attempted, so it is skipped with the reason Plan gives a push without a token, and falls to e-mail as Plan makes it fall.
        var decision = ChannelFallback.AfterPush([], attempt, maxAttempts: 3, existingEmail: null, hasEmailAddress: true, BothOn);

        ShouldBe(decision, DeliveryStatus.Skipped, invalidate: [], retry: [], new(NotificationChannel.Email, IsFallback: true, null), SkipReason.NoPushToken);
        ChannelFallback.Plan(PushInApp, Reachable with { ActivePushTokens = 0 }, BothOn).Deliveries
            .ShouldBe([new(NotificationChannel.Push, false, decision.PushSkip), decision.EmailFallback!], "the same as a push planned without a token");
    }

    [Fact]
    public void A_push_left_without_tokens_gets_no_second_email_and_without_an_address_its_email_is_skipped_for_that()
    {
        var plan = ChannelFallback.Plan(PushInAppEmail, Reachable, BothOn);

        ShouldBe(
            ChannelFallback.AfterPush([], attempt: 2, maxAttempts: 3, plan.For(NotificationChannel.Email), hasEmailAddress: true, BothOn),
            DeliveryStatus.Skipped,
            invalidate: [],
            retry: [],
            emailFallback: null,
            SkipReason.NoPushToken);
        ShouldBe(
            ChannelFallback.AfterPush([], attempt: 1, maxAttempts: 3, existingEmail: null, hasEmailAddress: false, BothOn),
            DeliveryStatus.Skipped,
            invalidate: [],
            retry: [],
            new(NotificationChannel.Email, IsFallback: true, SkipReason.NoEmailAddress),
            SkipReason.NoPushToken);
    }

    [Fact]
    public void D58_a_push_left_without_tokens_with_email_off_leaves_the_notification_in_app_only()
    {
        var decision = ChannelFallback.AfterPush([], attempt: 1, maxAttempts: 3, existingEmail: null, hasEmailAddress: true, BothOn with { EmailEnabled = false });

        ShouldBe(decision, DeliveryStatus.Skipped, invalidate: [], retry: [], new(NotificationChannel.Email, IsFallback: true, SkipReason.ChannelDisabled), SkipReason.NoPushToken);
        decision.EmailFallback!.IsAttempted.ShouldBeFalse();
    }

    [Fact]
    public void An_attempt_reaches_each_token_once_within_its_attempts()
    {
        Should.Throw<ArgumentException>(() => ChannelFallback.AfterPush([new(Phone, PushTokenResult.Accepted), new(Phone, PushTokenResult.Retryable)], 1, 3, null, true, BothOn));
        Should.Throw<ArgumentOutOfRangeException>(() => ChannelFallback.AfterPush([new(Phone, PushTokenResult.Accepted)], 0, 3, null, true, BothOn));
        Should.Throw<ArgumentOutOfRangeException>(() => ChannelFallback.AfterPush([new(Phone, PushTokenResult.Accepted)], 4, 3, null, true, BothOn));
        Should.Throw<ArgumentOutOfRangeException>(() => ChannelFallback.AfterPush([new(Phone, PushTokenResult.Accepted)], 1, 0, null, true, BothOn));
        Should.Throw<ArgumentException>(() => ChannelFallback.AfterPush(
            [new(Phone, PushTokenResult.Accepted)], 1, 3, new PlannedDelivery(NotificationChannel.Push, false, null), true, BothOn));
        Should.Throw<ArgumentOutOfRangeException>(() => ChannelFallback.Plan(PushInApp, new(-1, true), BothOn));
    }

    /// <summary>Checks a decision field by field: a record compares its lists by reference.</summary>
    private static void ShouldBe(
        PushAttemptDecision decision, DeliveryStatus status, Guid[] invalidate, Guid[] retry, PlannedDelivery? emailFallback, SkipReason? skip = null)
    {
        decision.PushStatus.ShouldBe(status);
        decision.PushSkip.ShouldBe(skip);
        decision.TokensToInvalidate.ShouldBe(invalidate);
        decision.TokensToRetry.ShouldBe(retry);
        decision.EmailFallback.ShouldBe(emailFallback);
    }
}
