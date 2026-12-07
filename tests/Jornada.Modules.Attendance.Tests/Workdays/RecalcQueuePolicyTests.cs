using System.Reflection;
using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Attendance.Workdays;
using NodaTime;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The rules of <c>att.RecalcQueue</c> (06 ENT-RecalcQueue, 05 §11.2; BLK-F1-017 part 17c-2, <see cref="RecalcQueuePolicy"/>): the dates of a change, a
/// date queued again, the wait of a date that fails and the retries of the job that takes them.
/// </summary>
public sealed class RecalcQueuePolicyTests
{
    [Fact]
    public void RN_223_a_change_queues_each_date_of_its_range_both_ends_included_and_one_more_on_each_side()
    {
        RecalcQueuePolicy.Queued(new LocalDate(2027, 2, 27), new LocalDate(2027, 3, 1))
            .ShouldBe([new DateOnly(2027, 2, 26), new DateOnly(2027, 2, 27), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 2)]);
        RecalcQueuePolicy.Queued(new LocalDate(2027, 3, 10), new LocalDate(2027, 3, 10))
            .ShouldBe([new DateOnly(2027, 3, 9), new DateOnly(2027, 3, 10), new DateOnly(2027, 3, 11)], "a reassigned workday can be two days from its punch (RN-160)");
        RecalcQueuePolicy.Queued(new LocalDate(2028, 1, 1), new LocalDate(2028, 12, 31)).Count
            .ShouldBe(RecalcQueuePolicy.MaxDays + (2 * RecalcQueuePolicy.Reach), "a leap year is the longest change");
    }

    [Fact]
    public void A_change_whose_range_is_reversed_or_longer_than_a_year_is_malformed()
    {
        Should.Throw<ArgumentException>(() => RecalcQueuePolicy.Queued(new LocalDate(2027, 3, 10), new LocalDate(2027, 3, 9))).ParamName.ShouldBe("last");
        Should.Throw<ArgumentException>(() => RecalcQueuePolicy.Queued(new LocalDate(2027, 1, 1), new LocalDate(2028, 1, 2))).ParamName.ShouldBe("last");
    }

    [Fact]
    public void A_date_queued_again_is_always_later_than_it_was_even_within_the_same_millisecond()
    {
        var previous = new DateTime(2027, 3, 10, 15, 0, 0, 123, DateTimeKind.Utc);

        RecalcQueuePolicy.Requeued(previous, previous.AddSeconds(5)).ShouldBe(previous.AddSeconds(5));
        RecalcQueuePolicy.Requeued(previous, previous).ShouldBe(previous.AddMilliseconds(1), "the batch that holds it compares this instant to delete it");
        RecalcQueuePolicy.Requeued(previous, previous.AddMilliseconds(-3)).ShouldBe(previous.AddMilliseconds(1), "a clock behind does not move it back");
    }

    [Fact]
    public void A_date_that_fails_waits_one_minute_then_twice_as_long_each_time_up_to_an_hour()
    {
        Enumerable.Range(1, RecalcQueuePolicy.MaxAttempts).Select(static attempts => RecalcQueuePolicy.Backoff(attempts).TotalMinutes)
            .ShouldBe([1, 2, 4, 8, 16, 32, 60, 60, 60, 60]);
        RecalcQueuePolicy.Backoff(1000).ShouldBe(RecalcQueuePolicy.MaxBackoff);
        Should.Throw<ArgumentOutOfRangeException>(() => RecalcQueuePolicy.Backoff(0));
    }

    [Fact]
    public void A_date_that_used_all_its_attempts_waits_for_a_change_of_its_inputs()
    {
        RecalcQueuePolicy.Exhausted(0).ShouldBeFalse();
        RecalcQueuePolicy.Exhausted(RecalcQueuePolicy.MaxAttempts - 1).ShouldBeFalse();
        RecalcQueuePolicy.Exhausted(RecalcQueuePolicy.MaxAttempts).ShouldBeTrue();
    }

    [Fact]
    public void A_batch_holds_its_dates_for_a_few_minutes_at_most()
    {
        // Within the 5 minutes after which Hangfire gives the job of a worker that died to another one (SlidingInvisibilityTimeout).
        RecalcQueuePolicy.Lease.ShouldBeGreaterThan(Duration.Zero);
        RecalcQueuePolicy.Lease.ShouldBeLessThan(Duration.FromMinutes(5));
        RecalcQueuePolicy.BatchSize.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void A_job_that_failed_is_retried_only_once_the_dates_its_batch_held_are_free()
    {
        var retry = typeof(RecalculateWorkdaysJob).GetMethod(nameof(RecalculateWorkdaysJob.RunAsync))!.GetCustomAttribute<AutomaticRetryAttribute>().ShouldNotBeNull();

        // The global retries otherwise (JobsServiceCollectionExtensions): 10, none for a job without a tenant.
        retry.Attempts.ShouldBe(10);
        retry.ExceptOn.ShouldBe([typeof(JobWithoutTenantException)]);
        retry.DelaysInSeconds.ShouldAllBe(seconds => Duration.FromSeconds(seconds) > RecalcQueuePolicy.Lease);
        retry.DelaysInSeconds.ShouldBeInOrder(SortDirection.Ascending);
    }
}
