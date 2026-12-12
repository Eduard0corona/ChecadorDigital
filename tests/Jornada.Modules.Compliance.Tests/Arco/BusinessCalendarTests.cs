using Jornada.Modules.Compliance.Domain.Arco;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Arco;

/// <summary>
/// The business days that count the deadlines of an ARCO request (PRV-018, PRV-021, D56). The holidays are the national days of mandatory rest of 2026
/// and 2027 as the regulatory catalogue gives them (01 §5.4); here they are test data, as <c>ILegalParameters.GetHolidaysAsync</c> would return them.
/// </summary>
public sealed class BusinessCalendarTests
{
    private static readonly LocalDate[] Holidays2026 =
    [
        new(2026, 1, 1), new(2026, 2, 2), new(2026, 3, 16), new(2026, 5, 1), new(2026, 9, 16), new(2026, 11, 16), new(2026, 12, 25),
    ];

    // 1 May and 25 December 2027 fall on a Saturday.
    private static readonly LocalDate[] Holidays2027 =
    [
        new(2027, 1, 1), new(2027, 2, 1), new(2027, 3, 15), new(2027, 5, 1), new(2027, 9, 16), new(2027, 11, 15), new(2027, 12, 25),
    ];

    private static readonly BusinessCalendar Calendar = new([2026, 2027], [.. Holidays2026, .. Holidays2027]);

    [Fact]
    public void PRV_018_day_1_is_the_first_business_day_after_the_receipt()
    {
        Calendar.BusinessDayAfter(new LocalDate(2027, 1, 4), 1).ShouldBe(new LocalDate(2027, 1, 5), "received on a Monday: day 1 is Tuesday");
        Calendar.BusinessDayAfter(new LocalDate(2027, 1, 8), 1).ShouldBe(new LocalDate(2027, 1, 11), "received on a Friday: day 1 is the next Monday");
    }

    [Fact]
    public void PRV_018_a_receipt_on_a_weekend_or_a_holiday_counts_from_the_next_business_day()
    {
        Calendar.BusinessDayAfter(new LocalDate(2027, 1, 9), 1).ShouldBe(new LocalDate(2027, 1, 11), "Saturday");
        Calendar.BusinessDayAfter(new LocalDate(2027, 1, 10), 1).ShouldBe(new LocalDate(2027, 1, 11), "Sunday");
        Calendar.BusinessDayAfter(new LocalDate(2027, 2, 1), 1).ShouldBe(new LocalDate(2027, 2, 2), "the first Monday of February is a holiday");
        Calendar.IsBusinessDay(new LocalDate(2027, 2, 1)).ShouldBeFalse();
        Calendar.IsBusinessDay(new LocalDate(2027, 2, 2)).ShouldBeTrue();
    }

    [Fact]
    public void D56_PRV_018_the_alert_falls_on_business_day_15_and_the_determination_on_day_20_skipping_the_holiday_in_between()
    {
        var received = new LocalDate(2027, 1, 4);

        Calendar.BusinessDayAfter(received, 15).ShouldBe(new LocalDate(2027, 1, 25));
        Calendar.BusinessDayAfter(received, 20).ShouldBe(new LocalDate(2027, 2, 2), "1 February 2027 is a holiday");
        new BusinessCalendar([2027], []).BusinessDayAfter(received, 20).ShouldBe(new LocalDate(2027, 2, 1), "the same count without that holiday");
    }

    [Fact]
    public void D56_the_execution_counts_its_business_days_after_the_determination()
    {
        Calendar.BusinessDayAfter(new LocalDate(2027, 2, 2), 15).ShouldBe(new LocalDate(2027, 2, 23));
    }

    [Fact]
    public void D56_PRV_021_the_forward_to_the_employer_skips_a_holiday_in_the_middle()
    {
        // Received by Jornada on Thursday 11 March 2027; Monday 15 March is a holiday.
        Calendar.BusinessDayAfter(new LocalDate(2027, 3, 11), 3).ShouldBe(new LocalDate(2027, 3, 17));
    }

    [Fact]
    public void PRV_018_a_count_crosses_the_year_with_the_holidays_of_both_years_and_fails_closed_without_them()
    {
        var received = new LocalDate(2026, 12, 14);

        Calendar.BusinessDayAfter(received, 15).ShouldBe(new LocalDate(2027, 1, 6), "25 December 2026 and 1 January 2027 are holidays");
        Calendar.BusinessDayAfter(received, 20).ShouldBe(new LocalDate(2027, 1, 13));
        Should.Throw<InvalidOperationException>(() => new BusinessCalendar([2026], Holidays2026).BusinessDayAfter(received, 20))
            .Message.ShouldContain("2027");
    }

    [Fact]
    public void A_holiday_on_a_weekend_changes_nothing()
    {
        // 1 May 2027 is a Saturday.
        var withIt = Calendar.BusinessDayAfter(new LocalDate(2027, 4, 29), 2);
        var withoutIt = new BusinessCalendar([2027], Holidays2027.Where(static day => day != new LocalDate(2027, 5, 1))).BusinessDayAfter(new LocalDate(2027, 4, 29), 2);

        withIt.ShouldBe(new LocalDate(2027, 5, 3));
        withoutIt.ShouldBe(withIt);
    }

    [Fact]
    public void PRV_018_the_business_days_elapsed_give_the_day_of_the_deadline_a_date_is()
    {
        var received = new LocalDate(2027, 1, 4);

        Calendar.BusinessDaysElapsed(received, received).ShouldBe(0, "the day of receipt never counts");
        Calendar.BusinessDaysElapsed(received, new LocalDate(2027, 1, 1)).ShouldBe(0, "before the receipt");
        Calendar.BusinessDaysElapsed(received, new LocalDate(2027, 1, 25)).ShouldBe(15, "the day of the alert");
        Calendar.BusinessDaysElapsed(received, new LocalDate(2027, 1, 30)).ShouldBe(19, "a Saturday keeps the number of the Friday before");
        Calendar.BusinessDaysElapsed(received, new LocalDate(2027, 2, 1)).ShouldBe(19, "a holiday too");
        Calendar.BusinessDaysElapsed(received, new LocalDate(2027, 2, 2)).ShouldBe(20, "the last day to answer");
        for (var n = 1; n <= 40; n++)
        {
            Calendar.BusinessDaysElapsed(received, Calendar.BusinessDayAfter(received, n)).ShouldBe(n);
        }
    }

    [Fact]
    public void PRV_018_the_date_of_receipt_is_the_date_in_the_IANA_zone_of_the_tenant()
    {
        var lateNight = Instant.FromUtc(2027, 1, 5, 4, 30);
        BusinessCalendar.DateOf(lateNight, DateTimeZoneProviders.Tzdb["America/Mexico_City"]).ShouldBe(new LocalDate(2027, 1, 4), "22:30 of the 4th");
        BusinessCalendar.DateOf(lateNight, DateTimeZoneProviders.Tzdb["America/Cancun"]).ShouldBe(new LocalDate(2027, 1, 4), "23:30 of the 4th");
        BusinessCalendar.DateOf(lateNight, DateTimeZone.Utc).ShouldBe(new LocalDate(2027, 1, 5));

        // Tijuana keeps daylight saving time; Mexico City has not since 2022.
        var summer = Instant.FromUtc(2027, 7, 1, 6, 30);
        BusinessCalendar.DateOf(summer, DateTimeZoneProviders.Tzdb["America/Tijuana"]).ShouldBe(new LocalDate(2027, 6, 30), "23:30 PDT");
        BusinessCalendar.DateOf(summer, DateTimeZoneProviders.Tzdb["America/Mexico_City"]).ShouldBe(new LocalDate(2027, 7, 1), "00:30 CST");
    }

    [Fact]
    public void The_calendar_knows_only_its_years_and_refuses_what_it_cannot_count()
    {
        Calendar.Years.ShouldBe([2026, 2027]);
        Should.Throw<InvalidOperationException>(() => Calendar.IsBusinessDay(new LocalDate(2028, 1, 3)));
        Should.Throw<ArgumentOutOfRangeException>(() => Calendar.BusinessDayAfter(new LocalDate(2027, 1, 4), 0));
        Should.Throw<ArgumentException>(() => new BusinessCalendar([], []));
        Should.Throw<ArgumentException>(() => new BusinessCalendar([2027], Holidays2026), "a holiday of a year the calendar does not declare");
    }
}
