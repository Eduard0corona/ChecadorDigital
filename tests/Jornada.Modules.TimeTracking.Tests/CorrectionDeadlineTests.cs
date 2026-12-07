using Jornada.Modules.TimeTracking.Domain.Corrections;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-163: the worker answers within <c>employee_response_days</c> natural days, to the end of the last one in their zone.</summary>
public sealed class CorrectionDeadlineTests
{
    private static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    [Fact]
    public void A_proposal_delivered_on_the_15th_may_be_answered_until_the_end_of_the_20th_as_the_example_of_07()
    {
        // 2027-01-15 18:10 in Mexico City.
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 16, 0, 10), MexicoCity, 5).ShouldBe(Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999));
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 15, 6, 0), MexicoCity, 5)
            .ShouldBe(Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999), "the first minute of the 15th gives the same day");
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 15, 5, 59), MexicoCity, 5)
            .ShouldBe(Instant.FromUtc(2027, 1, 20, 5, 59, 59) + Duration.FromMilliseconds(999), "the last minute of the 14th counts from the 14th");
    }

    [Fact]
    public void The_days_are_natural_days_in_the_zone_of_the_worker_also_across_a_change_of_hour()
    {
        var tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

        // 2027-03-12 10:00 in Tijuana (UTC-8); the clocks move forward on 2027-03-14, so the 15th ends at 07:00 UTC.
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 3, 12, 18, 0), tijuana, 3).ShouldBe(Instant.FromUtc(2027, 3, 16, 6, 59, 59) + Duration.FromMilliseconds(999));
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 16, 0, 10), MexicoCity, 1).ShouldBe(Instant.FromUtc(2027, 1, 17, 5, 59, 59) + Duration.FromMilliseconds(999), "the policy, not a constant");
    }

    [Fact]
    public void A_number_of_days_that_is_not_positive_is_a_mistake_of_the_caller()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 16, 0, 10), MexicoCity, 0));
    }
}
