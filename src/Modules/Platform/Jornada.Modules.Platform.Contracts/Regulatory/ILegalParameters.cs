using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>
/// The versioned regulatory catalogue (01 §5, RF-PLT-008, RN-222): the legal parameters and the days of mandatory rest in force on a date, never
/// constants (AI-01 §4, invariant 7). Only the versions of a published set count, and a set published with a future validity takes effect on its date
/// without a deployment, within the refresh of the cache (RNF-027).
/// </summary>
public interface ILegalParameters
{
    /// <summary>The version of <paramref name="key"/> in force on <paramref name="day"/>, or null when the catalogue has none for that day.</summary>
    Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken);

    /// <summary>
    /// The first day after <paramref name="day"/> on which the version of <paramref name="key"/> in force is not the one in force on
    /// <paramref name="day"/> (another one, the first one or none), or null when it never changes. Not only the <c>ValidTo</c> of the version in force:
    /// a set published later with a version that starts inside it wins from its first day (RN-222), so whoever splits a period by the values in force
    /// asks here where the next one begins.
    /// </summary>
    Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken);

    /// <summary>Every key with a version in force on <paramref name="day"/>, in the order of their keys (<c>GET /legal-parameters</c>).</summary>
    Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken);

    /// <summary>
    /// A weekly parameter in hours for the week that starts on <paramref name="weekStart"/>, in minutes, with <paramref name="rule"/> when its value
    /// changes inside the week (RN-006).
    /// </summary>
    /// <exception cref="InvalidOperationException">A day of the week has no version of the key, or its value is not a number.</exception>
    Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken);

    /// <summary>The days of mandatory rest of <paramref name="year"/> (national and of local elections), in the order of their dates.</summary>
    Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken);
}
