using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The period of a certificate of the record of a worker (RF-MAR-014, 04 REP-002, UX-042; BLK-F1-027 part 27a): the dates in order, ending today at the
/// latest and lasting at most 12 months by the calendar. RF-MAR-014 CA2 end to end (the request answered with the message) arrives with the endpoint.
/// </summary>
public sealed class EmployeeCertificateRequestsTests
{
    private static readonly LocalDate Today = new(2027, 7, 15);

    private static ExportRequestProblem To(string message) => new(ErrorCodes.ValidationFailed, "to", message);

    private static LocalDate Date(string text) => LocalDatePattern.Iso.Parse(text).Value;

    [Fact]
    public void A_quarter_of_the_past_passes_as_it_was_asked()
    {
        // RF-MAR-014 CA1 asks for "el rango del 1-ene al 31-mar".
        var period = EmployeeCertificateRequests.Check(new LocalDate(2027, 1, 1), new LocalDate(2027, 3, 31), Today, out var problems);

        problems.ShouldBeEmpty();
        period.ShouldBe(new EmployeeCertificatePeriod(new LocalDate(2027, 1, 1), new LocalDate(2027, 3, 31)));
        period!.Dates.ShouldBe(new DateInterval(new LocalDate(2027, 1, 1), new LocalDate(2027, 3, 31)));
    }

    [Fact]
    public void One_day_and_a_period_that_ends_today_pass()
    {
        EmployeeCertificateRequests.Check(Today, Today, Today, out var one)!.Dates.Length.ShouldBe(1);
        one.ShouldBeEmpty();
        EmployeeCertificateRequests.Check(new LocalDate(2027, 7, 1), Today, Today, out var untilToday).ShouldNotBeNull();
        untilToday.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2026-01-01", "2026-12-31")]
    [InlineData("2026-07-16", "2027-07-15")]
    [InlineData("2026-03-31", "2027-03-30")]
    [InlineData("2026-02-28", "2027-02-27")]
    public void Twelve_whole_months_by_the_calendar_pass(string from, string to)
    {
        var first = Date(from);
        var last = Date(to);

        EmployeeCertificateRequests.LastDayFor(first).ShouldBe(last);
        EmployeeCertificateRequests.Check(first, last, Today, out var problems).ShouldNotBeNull();
        problems.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2026-01-01", "2027-01-01")]
    [InlineData("2026-07-15", "2027-07-15")]
    [InlineData("2026-03-31", "2027-03-31")]
    [InlineData("2025-01-01", "2026-12-31")]
    public void A_period_longer_than_12_months_asks_to_be_split(string from, string to)
    {
        var first = Date(from);
        var last = Date(to);

        EmployeeCertificateRequests.Check(first, last, Today, out var problems).ShouldBeNull();

        problems.ShouldBe([To("Elige un periodo de máximo 12 meses. Puedes generar varios.")]);
        EmployeeCertificateRequests.PeriodTooLongMessage.ShouldBe("Elige un periodo de máximo 12 meses. Puedes generar varios.");
    }

    [Fact]
    public void From_29_February_the_calendar_takes_the_last_day_of_February_and_the_period_ends_the_day_before()
    {
        var leap = new LocalDate(2028, 2, 29);
        var later = new LocalDate(2029, 12, 31);

        EmployeeCertificateRequests.LastDayFor(leap).ShouldBe(new LocalDate(2029, 2, 27));
        EmployeeCertificateRequests.Check(leap, new LocalDate(2029, 2, 27), later, out var passes).ShouldNotBeNull();
        passes.ShouldBeEmpty();
        EmployeeCertificateRequests.Check(leap, new LocalDate(2029, 2, 28), later, out var tooLong).ShouldBeNull();
        tooLong.ShouldBe([To(EmployeeCertificateRequests.PeriodTooLongMessage)]);
    }

    [Fact]
    public void A_period_that_ends_after_today_is_refused_on_its_end()
    {
        EmployeeCertificateRequests.Check(new LocalDate(2027, 7, 1), Today.PlusDays(1), Today, out var problems).ShouldBeNull();

        problems.ShouldBe([To("El periodo termina hoy a más tardar.")]);
    }

    [Fact]
    public void Reversed_dates_answer_alone()
    {
        // Reversed and in the future and, read from the end, longer than a year: only the order is said, because with it the rest means nothing.
        EmployeeCertificateRequests.Check(Today.PlusYears(2), Today.PlusDays(1), Today, out var problems).ShouldBeNull();

        problems.ShouldBe([To("La fecha final no puede ser anterior a la inicial.")]);
    }

    [Fact]
    public void A_period_both_in_the_future_and_too_long_says_both_on_its_end()
    {
        EmployeeCertificateRequests.Check(new LocalDate(2026, 1, 1), Today.PlusDays(10), Today, out var problems).ShouldBeNull();

        problems.ShouldBe([To("El periodo termina hoy a más tardar."), To(EmployeeCertificateRequests.PeriodTooLongMessage)]);
    }

    [Fact]
    public void The_limit_is_12_months()
    {
        EmployeeCertificateRequests.MaxMonths.ShouldBe(12);
        EmployeeCertificateRequests.LastDayFor(new LocalDate(2027, 1, 1)).ShouldBe(new LocalDate(2027, 12, 31));
    }

    [Fact]
    public void A_period_near_the_end_of_the_calendar_is_answered_and_never_throws()
    {
        // MINOR 4901480169 of #377: 12 months after a day of 9999 leave the calendar of NodaTime, and the rule threw instead of answering. The last day of
        // a period that would end after 9999-12-31 is that day: no end the calendar holds is too long, and the end after today still answers.
        var max = LocalDate.MaxIsoValue;

        EmployeeCertificateRequests.Check(new LocalDate(9999, 6, 1), max, Today, out var future).ShouldBeNull();
        future.ShouldBe([To("El periodo termina hoy a más tardar.")]);
        EmployeeCertificateRequests.LastDayFor(new LocalDate(9999, 6, 1)).ShouldBe(max);
        EmployeeCertificateRequests.LastDayFor(new LocalDate(9999, 1, 1)).ShouldBe(max, "the rule itself gives 31 December");
        EmployeeCertificateRequests.LastDayFor(new LocalDate(9998, 12, 31)).ShouldBe(new LocalDate(9999, 12, 30), "the rule, a year before the end");
        EmployeeCertificateRequests.LastDayFor(new LocalDate(9998, 2, 28)).ShouldBe(new LocalDate(9999, 2, 27));
        EmployeeCertificateRequests.LastDayFor(max).ShouldBe(max);

        EmployeeCertificateRequests.Check(max, max, Today, out var last).ShouldBeNull();
        last.ShouldBe([To("El periodo termina hoy a más tardar.")]);
        EmployeeCertificateRequests.Check(new LocalDate(9999, 6, 1), max, max, out var passes).ShouldBe(new EmployeeCertificatePeriod(new LocalDate(9999, 6, 1), max));
        passes.ShouldBeEmpty();
        EmployeeCertificateRequests.Check(new LocalDate(9998, 6, 1), max, max, out var tooLong).ShouldBeNull();
        tooLong.ShouldBe([To(EmployeeCertificateRequests.PeriodTooLongMessage)], "the rule still holds where the calendar can count it");
        EmployeeCertificateRequests.Check(LocalDate.MinIsoValue, LocalDate.MinIsoValue.PlusMonths(12).PlusDays(-1), Today, out var first).ShouldNotBeNull();
        first.ShouldBeEmpty();
    }
}
