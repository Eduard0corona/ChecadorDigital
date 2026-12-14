using System.Collections.Frozen;
using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>
/// The business days that count the deadlines of an ARCO request (PRV-018, PRV-021, D56: forward in ≤ 3 business days, alert on business day 15,
/// determination in 20 and execution in 15 more): Monday to Friday, minus the holidays it is given. Pure: whoever builds it reads the holidays of the
/// regulatory catalogue (<c>ILegalParameters.GetHolidaysAsync</c>, never constants, invariant 7) for every year it declares. How many days each deadline
/// has is not here either: it is an argument.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> a business day is a day from Monday to Friday that is not a national day of mandatory rest of the catalogue (art. 74 LFT, the
/// holidays without a state, 01 §5.4); days of local elections do not count as holidays, and federal election days fall on a Sunday. The catalogue has
/// no calendar of the data protection authority (LFPA art. 28 adds 5 May and the days its offices close): counting those days as business days makes
/// every deadline earlier, never later, which protects the person (D56: deadlines subject to a legal opinion).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> day 1 is the first business day after the date of receipt, whatever that date is: a request received on a Saturday, a Sunday or a
/// holiday counts from the next business day, which is its day 1; one received on a Friday has the next Monday as day 1. The date of receipt is the
/// date of the instant in the zone of the tenant (<see cref="DateOf"/>), with no cut-off hour: a later cut-off would postpone every deadline.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the calendar knows only the years it is given and fails closed outside them (<see cref="InvalidOperationException"/>): a deadline
/// that crosses into a year whose holidays were not read is never computed with a guess. The deadlines of a request (20 + 15 business days, with one
/// extension) span at most two calendar years, so its year of receipt and the next one suffice.
/// </para>
/// </remarks>
internal sealed class BusinessCalendar
{
    private readonly FrozenSet<int> years;
    private readonly FrozenSet<LocalDate> holidays;

    /// <summary>A calendar of <paramref name="years"/> with <paramref name="holidays"/>, every one of them inside those years.</summary>
    /// <param name="years">The calendar years whose holidays were read; at least one.</param>
    /// <param name="holidays">The dates that are not business days besides Saturdays and Sundays (a holiday on a weekend changes nothing).</param>
    /// <exception cref="ArgumentException">No year, or a holiday outside the years: the caller read the holidays of a year it did not declare.</exception>
    public BusinessCalendar(IEnumerable<int> years, IEnumerable<LocalDate> holidays)
    {
        ArgumentNullException.ThrowIfNull(years);
        ArgumentNullException.ThrowIfNull(holidays);
        this.years = years.ToFrozenSet();
        if (this.years.Count == 0)
        {
            throw new ArgumentException("A business calendar needs at least one year.", nameof(years));
        }

        this.holidays = holidays.ToFrozenSet();
        if (this.holidays.Any(day => !this.years.Contains(day.Year)))
        {
            throw new ArgumentException("A holiday falls outside the years of the calendar.", nameof(holidays));
        }
    }

    /// <summary>The calendar years it knows, in ascending order.</summary>
    public IReadOnlyList<int> Years => [.. years.Order()];

    /// <summary>The date of <paramref name="instant"/> in <paramref name="zone"/> (the IANA zone of the tenant): the date of receipt of a request.</summary>
    /// <param name="instant">The instant of receipt, by the trusted time.</param>
    /// <param name="zone">The zone.</param>
    public static LocalDate DateOf(Instant instant, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return instant.InZone(zone).Date;
    }

    /// <summary>Whether <paramref name="date"/> is a business day: Monday to Friday and not a holiday.</summary>
    /// <param name="date">The date.</param>
    /// <exception cref="InvalidOperationException">The calendar does not know the year of the date.</exception>
    public bool IsBusinessDay(LocalDate date)
    {
        if (!years.Contains(date.Year))
        {
            throw new InvalidOperationException($"The holidays of {date.Year} were not read: the business calendar cannot tell.");
        }

        return date.DayOfWeek is not (IsoDayOfWeek.Saturday or IsoDayOfWeek.Sunday) && !holidays.Contains(date);
    }

    /// <summary>
    /// Business day <paramref name="n"/> counted after <paramref name="date"/>: the date on which a deadline of <paramref name="n"/> business days that
    /// starts on <paramref name="date"/> (a receipt, a determination) ends, inclusive.
    /// </summary>
    /// <param name="date">The date the deadline starts from; it never counts, business day or not.</param>
    /// <param name="n">The number of business days, at least 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="n"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">The count reaches a year the calendar does not know.</exception>
    public LocalDate BusinessDayAfter(LocalDate date, int n)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 1);
        var day = date;
        var counted = 0;
        while (counted < n)
        {
            day = day.PlusDays(1);
            if (IsBusinessDay(day))
            {
                counted++;
            }
        }

        return day;
    }

    /// <summary>
    /// How many business days have passed from <paramref name="date"/> (excluded) to <paramref name="on"/> (included): the number of the business day
    /// <paramref name="on"/> is, or of the last one before it when it is not a business day; 0 on or before <paramref name="date"/>.
    /// </summary>
    /// <param name="date">The date the deadline starts from (a receipt, a determination).</param>
    /// <param name="on">The date of today, in the zone of the tenant.</param>
    /// <exception cref="InvalidOperationException">The count reaches a year the calendar does not know.</exception>
    public int BusinessDaysElapsed(LocalDate date, LocalDate on)
    {
        var elapsed = 0;
        for (var day = date.PlusDays(1); day <= on; day = day.PlusDays(1))
        {
            if (IsBusinessDay(day))
            {
                elapsed++;
            }
        }

        return elapsed;
    }
}
