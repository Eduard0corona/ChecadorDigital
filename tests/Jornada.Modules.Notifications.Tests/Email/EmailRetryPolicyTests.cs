using Jornada.Modules.Notifications.Domain.Delivery;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Email;

/// <summary>The retries of an e-mail (05 §10.2 step 5; BLK-F1-021 part 21f): only what proves the provider did not take it is retried, never an unknown.</summary>
public sealed class EmailRetryPolicyTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void An_email_the_provider_accepted_is_sent_without_a_failure(int attempt)
    {
        EmailRetryPolicy.After(EmailOutcome.Accepted, attempt).ShouldBe(new EmailAttemptDecision(DeliveryStatus.Sent, Failure: null));
    }

    [Theory]
    [InlineData(nameof(EmailOutcome.Throttled), nameof(EmailFailure.ProviderThrottled))]
    [InlineData(nameof(EmailOutcome.Unavailable), nameof(EmailFailure.ProviderUnavailable))]
    public void A_refusal_that_proves_the_provider_did_not_take_it_is_retried_until_the_last_attempt_and_then_fails_with_its_code(string answer, string code)
    {
        var (outcome, failure) = (Enum.Parse<EmailOutcome>(answer), Enum.Parse<EmailFailure>(code));
        for (var attempt = 1; attempt < EmailRetryPolicy.MaxAttempts; attempt++)
        {
            EmailRetryPolicy.After(outcome, attempt).ShouldBe(new EmailAttemptDecision(DeliveryStatus.Pending, failure), $"attempt {attempt}");
        }

        EmailRetryPolicy.After(outcome, EmailRetryPolicy.MaxAttempts).ShouldBe(new EmailAttemptDecision(DeliveryStatus.Failed, failure));
    }

    [Theory]
    [InlineData(nameof(EmailOutcome.Rejected), nameof(EmailFailure.ProviderRejected))]
    [InlineData(nameof(EmailOutcome.Unknown), nameof(EmailFailure.OutcomeUnknown))]
    public void A_rejection_or_an_unknown_outcome_fails_at_once_so_an_email_the_provider_may_have_taken_is_never_sent_twice(string answer, string code)
    {
        var (outcome, failure) = (Enum.Parse<EmailOutcome>(answer), Enum.Parse<EmailFailure>(code));
        EmailRetryPolicy.After(outcome, 1).ShouldBe(new EmailAttemptDecision(DeliveryStatus.Failed, failure));
    }

    [Fact]
    public void The_waits_are_counted_from_the_delivery_of_the_notification_and_grow_with_each_attempt()
    {
        Enumerable.Range(0, EmailRetryPolicy.MaxAttempts).Select(EmailRetryPolicy.DueAfter)
            .ShouldBe([Duration.Zero, Duration.FromMinutes(1), Duration.FromMinutes(6), Duration.FromMinutes(21)]);
        Should.Throw<ArgumentOutOfRangeException>(() => EmailRetryPolicy.DueAfter(EmailRetryPolicy.MaxAttempts));
        Should.Throw<ArgumentOutOfRangeException>(() => EmailRetryPolicy.DueAfter(-1));
    }

    [Fact]
    public void The_read_of_the_due_emails_names_one_wait_per_attempt_before_the_last()
    {
        // EmailDeliveryJob.ReadDueAsync writes the retry levels 1, 2 and 3 by hand (one per attempt before the last): a change of MaxAttempts changes it too.
        EmailRetryPolicy.MaxAttempts.ShouldBe(4);
    }

    [Fact]
    public void The_codes_it_stores_are_letters_and_digits_and_never_a_reason_to_skip()
    {
        foreach (var code in Enum.GetNames<EmailFailure>())
        {
            code.ShouldMatch("^[A-Za-z0-9]+$", "CK_NotificationDelivery_LastErrorCode");
            Enum.GetNames<SkipReason>().ShouldNotContain(code, "CK_NotificationDelivery_Skipped: a reason to skip is never the error of a delivery that was not skipped");
        }

        EmailRetryPolicy.Retryable.ShouldBe([EmailFailure.ProviderThrottled, EmailFailure.ProviderUnavailable]);
    }

    [Fact]
    public void An_attempt_out_of_range_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => EmailRetryPolicy.After(EmailOutcome.Accepted, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => EmailRetryPolicy.After(EmailOutcome.Accepted, EmailRetryPolicy.MaxAttempts + 1));
    }
}
