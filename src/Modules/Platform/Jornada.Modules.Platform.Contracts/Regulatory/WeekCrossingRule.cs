namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>
/// How a weekly parameter is chosen when its value changes inside a week (RN-006, <c>week_crossing_rule</c>, level <c>M</c> with
/// <see cref="MostFavorable"/> by default).
/// </summary>
public enum WeekCrossingRule
{
    /// <summary><c>most_favorable</c>: the value of the week most favorable to the worker, by the direction of the parameter.</summary>
    MostFavorable,

    /// <summary><c>week_start</c>: the value in force on the first day of the week.</summary>
    WeekStart,

    /// <summary><c>prorate</c>: the sum of the value of the seven days divided by seven, in minutes, truncated.</summary>
    Prorate,
}
