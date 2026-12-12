using Jornada.Modules.Platform.Contracts.Regulatory;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>
/// The value of a weekly parameter in hours for a week whose seven days may have different versions (RN-006). A day whose value is null has no cap
/// (<c>overtime_triple_weekly_cap_hours</c> before 2026-05-01).
/// </summary>
internal static class WeekCrossing
{
    /// <summary>The value of the week in minutes, or null when the week has no cap.</summary>
    /// <param name="hoursPerDay">The value in hours of each of the seven days, from the first day of the week.</param>
    /// <param name="rule">The rule of <c>week_crossing_rule</c>.</param>
    /// <param name="direction">Which values favor the worker (for <see cref="WeekCrossingRule.MostFavorable"/>).</param>
    /// <exception cref="ArgumentException">Not seven days.</exception>
    /// <exception cref="InvalidOperationException"><see cref="WeekCrossingRule.MostFavorable"/> for a parameter without a direction.</exception>
    public static long? Minutes(IReadOnlyList<decimal?> hoursPerDay, WeekCrossingRule rule, ImprovementDirection direction)
    {
        ArgumentNullException.ThrowIfNull(hoursPerDay);
        if (hoursPerDay.Count != 7)
        {
            throw new ArgumentException("A week has seven days.", nameof(hoursPerDay));
        }

        var minutes = hoursPerDay.Select(static hours => hours * 60m).ToList();
        return rule switch
        {
            WeekCrossingRule.WeekStart => Truncate(minutes[0]),
            // SUPUESTO: a week with a day without a cap has no average; it keeps no cap (only the week of 2026-05-01, for the triple cap).
            WeekCrossingRule.Prorate => minutes.Any(static value => value is null) ? null : Truncate(minutes.Sum(static value => value!.Value) / 7m),
            WeekCrossingRule.MostFavorable => direction switch
            {
                // No cap is the highest value: it never wins when lower is better, and always wins when higher is better.
                ImprovementDirection.Lower => minutes.All(static value => value is null) ? null : Truncate(minutes.Where(static value => value is not null).Min()),
                ImprovementDirection.Higher => minutes.Any(static value => value is null) ? null : Truncate(minutes.Max()),
                _ => throw new InvalidOperationException("most_favorable needs the direction of the parameter (ImprovementDirection)."),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, "Unknown week_crossing_rule."),
        };
    }

    private static long? Truncate(decimal? minutes) => minutes is { } value ? (long)decimal.Truncate(value) : null;
}
