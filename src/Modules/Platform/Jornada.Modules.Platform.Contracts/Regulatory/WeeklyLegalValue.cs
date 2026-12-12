using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>
/// A weekly parameter in hours for one week (RN-006): the value in minutes after <see cref="WeekCrossingRule"/>, and every version used on its seven
/// days, which the weekly result keeps (NRM-025 CA).
/// </summary>
/// <param name="Key">The key (<c>weekly_max_ordinary_hours</c>, <c>overtime_double_weekly_cap_hours</c>…).</param>
/// <param name="WeekStart">The first day of the week.</param>
/// <param name="Rule">The rule applied.</param>
/// <param name="Minutes">The value in minutes; null when the week has no cap (a parameter whose value is <c>null</c>).</param>
/// <param name="VersionsUsed">The distinct versions in force on the seven days, in the order of their validity.</param>
public sealed record WeeklyLegalValue(string Key, LocalDate WeekStart, WeekCrossingRule Rule, long? Minutes, IReadOnlyList<LegalParameterValue> VersionsUsed);
