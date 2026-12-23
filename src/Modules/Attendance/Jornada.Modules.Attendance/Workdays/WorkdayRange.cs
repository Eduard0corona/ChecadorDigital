using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The range of dates of a read of calculated workdays (07 <c>?from=&amp;to=</c>, business dates <c>yyyy-MM-dd</c> in the reference zone of each workday,
/// 07 §1.8): both required, of 2000–2099, in order and 31 days at most.
/// </summary>
/// <remarks>
/// SUPUESTO: 07 gives no limit to the range. 31 days is the history the app keeps offline (05 §8.5, RF-MAR-013 CA2) and the limit of the weekly summary
/// (<c>GET /me/summary</c>): a week or a month of UX-020 and UX-055 fits, and the answer fits in one page without a cursor.
/// </remarks>
internal static class WorkdayRange
{
    /// <summary>The most days a range spans, both ends included.</summary>
    public const int MaxDays = 31;

    /// <summary>The first date a range may name.</summary>
    public static readonly LocalDate MinDate = new(2000, 1, 1);

    /// <summary>The last date a range may name.</summary>
    public static readonly LocalDate MaxDate = new(2099, 12, 31);

    private const string OutOfCalendar = "Las jornadas se consultan del 1 de enero de 2000 al 31 de diciembre de 2099.";

    /// <summary>What is wrong with <paramref name="from"/> and <paramref name="to"/>, each message without repeating what was sent; empty when nothing.</summary>
    public static IReadOnlyList<Error> Check(string? from, string? to)
    {
        List<Error> errors = [];
        var hasFrom = TryParse(from, out var first);
        if (!hasFrom)
        {
            errors.Add(Invalid("from", "La fecha inicial es obligatoria y va en formato aaaa-mm-dd."));
        }
        else if (!InCalendar(first))
        {
            errors.Add(Invalid("from", OutOfCalendar));
            hasFrom = false;
        }

        if (!TryParse(to, out var last))
        {
            errors.Add(Invalid("to", "La fecha final es obligatoria y va en formato aaaa-mm-dd."));
        }
        else if (!InCalendar(last))
        {
            errors.Add(Invalid("to", OutOfCalendar));
        }
        else if (hasFrom && last < first)
        {
            errors.Add(Invalid("to", "La fecha final no puede ser anterior a la inicial."));
        }
        else if (hasFrom && Period.DaysBetween(first, last) >= MaxDays)
        {
            errors.Add(Invalid("to", "Las jornadas se consultan por 31 días a lo más; acorta el periodo."));
        }

        return errors;
    }

    /// <summary>
    /// What is wrong with the date of the detail of a day (07 <c>/{workdayDate}</c>, BLK-F1-022 part 22a-2): <c>yyyy-MM-dd</c> of 2000–2099, as a range;
    /// empty when nothing.
    /// </summary>
    public static IReadOnlyList<Error> CheckDate(string? workdayDate) =>
        !TryParse(workdayDate, out var date) ? [Invalid("workdayDate", "La fecha de la jornada va en formato aaaa-mm-dd.")]
        : !InCalendar(date) ? [Invalid("workdayDate", OutOfCalendar)]
        : [];

    /// <summary>The date of a request <see cref="CheckDate"/> found right.</summary>
    /// <exception cref="InvalidOperationException">The date does not parse: the validator did not run.</exception>
    public static LocalDate DateOf(string? workdayDate) =>
        TryParse(workdayDate, out var date) ? date : throw new InvalidOperationException("A read of a workday ran without its validator.");

    /// <summary>The range of a request <see cref="Check"/> found right.</summary>
    /// <exception cref="InvalidOperationException">A date does not parse: the validator did not run.</exception>
    public static DateInterval Of(string? from, string? to) =>
        TryParse(from, out var first) && TryParse(to, out var last) && first <= last
            ? new DateInterval(first, last)
            : throw new InvalidOperationException("A read of workdays ran without its validator.");

    private static bool TryParse(string? text, out LocalDate date)
    {
        var result = text is null ? null : LocalDatePattern.Iso.Parse(text);
        date = result is { Success: true } ? result.Value : default;
        return result is { Success: true };
    }

    private static bool InCalendar(LocalDate date) => date >= MinDate && date <= MaxDate;

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}
