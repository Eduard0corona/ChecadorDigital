using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>The period of a certificate of the record of a worker that passed its rules (RF-MAR-014, 04 REP-002): its first and last day.</summary>
/// <param name="From">The first workday date of the period.</param>
/// <param name="To">The last workday date of the period, at most <see cref="EmployeeCertificateRequests.MaxMonths"/> months after the first.</param>
internal sealed record EmployeeCertificatePeriod(LocalDate From, LocalDate To)
{
    /// <summary>The workday dates of the period, both ends included.</summary>
    public DateInterval Dates => new(From, To);
}

/// <summary>
/// The rules of the period of a certificate of the record of a worker (RF-MAR-014, 04 REP-002, UX-042; BLK-F1-027 part 27a), pure: the dates in order, a
/// period that ends today at the latest and lasts at most <see cref="MaxMonths"/> months. What needs the database (who asks for whom, the labour relations
/// the period touches) is checked by the command of the request, not here; the same period bounds the CSV of the records of the worker (PRV-017).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-027 part 27a): the <see cref="MaxMonths"/> months are a limit of the product that RF-MAR-014 and UX-042 fix ("máximo 12 meses";
/// REP-002: "≤ 12 meses por solicitud"), not a legal parameter, so they do not come from <c>RegulatoryParameterSet</c>. They count by the calendar from the
/// first day: the last day allowed is the day before the same day 12 months later (<see cref="LastDayFor"/>), so 1 January to 31 December passes and 1
/// January to 1 January of the next year does not. When that day does not exist, NodaTime takes the last day of the month, so from 29 February the period
/// ends on 27 February at the latest; whoever shows the limit (the form of UX-042) has to compute it the same way.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a longer period is answered with <see cref="ErrorCodes.ValidationFailed"/> on <c>to</c> and the message of UX-042, which asks to split
/// it (RF-MAR-014 CA2: "se le pide dividirlo"); 07 has no code of its own for it. The other rules answer on the same field, and the reversed dates answer
/// alone, because with them neither the end nor the length mean anything.
/// </para>
/// </remarks>
internal static class EmployeeCertificateRequests
{
    /// <summary>The longest period of a certificate, in months (RF-MAR-014: "máximo 12 meses").</summary>
    public const int MaxMonths = 12;

    /// <summary>The message of a period longer than <see cref="MaxMonths"/> months (UX-042, the validation of "Constancia de mi registro de jornada").</summary>
    public const string PeriodTooLongMessage = "Elige un periodo de máximo 12 meses. Puedes generar varios.";

    /// <summary>
    /// The last day of a period that starts on <paramref name="from"/>: the day before the same day <see cref="MaxMonths"/> months later, or
    /// <see cref="LocalDate.MaxIsoValue"/> when that day falls after the end of the calendar (a first day in 9999), where no end the calendar holds is
    /// too long. It never throws for a date of the ISO calendar (MINOR 4901480169 of the review of #377).
    /// </summary>
    /// <param name="from">The first day of the period.</param>
    public static LocalDate LastDayFor(LocalDate from)
    {
        // The months from the month of the first day to the last month of the calendar: fewer than MaxMonths, and PlusMonths would leave it.
        var last = LocalDate.MaxIsoValue;
        var monthsLeft = ((last.Year - from.Year) * 12) + last.Month - from.Month;
        return monthsLeft < MaxMonths ? last : from.PlusMonths(MaxMonths).PlusDays(-1);
    }

    /// <summary>
    /// The period, or why it does not pass, each problem with its field and its message in Spanish for UX-042; <paramref name="today"/> is the date of
    /// today in the zone of reference the command decides.
    /// </summary>
    /// <param name="from">The first day asked for.</param>
    /// <param name="to">The last day asked for.</param>
    /// <param name="today">The date of today.</param>
    /// <param name="problems">Why it does not pass; empty when it passes.</param>
    public static EmployeeCertificatePeriod? Check(LocalDate from, LocalDate to, LocalDate today, out IReadOnlyList<ExportRequestProblem> problems)
    {
        var found = new List<ExportRequestProblem>();
        problems = found;

        if (from > to)
        {
            found.Add(Invalid("La fecha final no puede ser anterior a la inicial."));
            return null;
        }

        if (to > today)
        {
            found.Add(Invalid("El periodo termina hoy a más tardar."));
        }

        if (to > LastDayFor(from))
        {
            found.Add(Invalid(PeriodTooLongMessage));
        }

        return found.Count > 0 ? null : new EmployeeCertificatePeriod(from, to);
    }

    private static ExportRequestProblem Invalid(string message) => new(ErrorCodes.ValidationFailed, "to", message);
}
