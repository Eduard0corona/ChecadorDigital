using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// What a report and the summary of the worker read of the catalogue and of the structure to split and close their dates: the first day of the week
/// (<c>week_start_day</c>, RN-006) and the closing of the evaluation (<c>CERR</c>), never a constant.
/// </summary>
internal static class ReportCalendar
{
    /// <summary>The <c>week_start_day</c> of the catalogue in force on <paramref name="from"/> (RN-006; Monday, the ISO week, by default).</summary>
    /// <exception cref="InvalidOperationException">The catalogue has none in force on that date, or it is not the name of a day of the week.</exception>
    public static async Task<IsoDayOfWeek> WeekStartAsync(ILegalParameters legal, LocalDate from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(legal);
        var value = await legal.GetAsync(LegalParameterKeys.WeekStartDay, from, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The catalogue has no week_start_day in force on the first date of the report.");
        var name = value.Value.ValueKind == JsonValueKind.String ? value.Value.GetString() : null;
        return Enum.TryParse<IsoDayOfWeek>(name, ignoreCase: false, out var day) && day != IsoDayOfWeek.None && Enum.IsDefined(day)
            ? day
            : throw new InvalidOperationException("The legal parameter week_start_day is not the name of a day of the week: the catalogue is wrong.");
    }

    /// <summary>When the evaluation of a date of <paramref name="dates"/> closes: the largest policies in force in the range (S5).</summary>
    public static async Task<EvaluationClosing> ClosingAsync(IReportStructure structure, DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(structure);
        var policies = await structure.GetLargestEvaluationClosingAsync(dates, cancellationToken).ConfigureAwait(false);
        return new EvaluationClosing(policies.OpenWorkdayMax, policies.AbsenceDetectionDelay);
    }
}
