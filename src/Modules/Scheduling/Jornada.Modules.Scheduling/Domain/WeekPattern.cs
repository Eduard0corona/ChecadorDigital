using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>Where a hybrid worker works on a day of their pattern (06 ENT-HybridPattern, RF-MOD-002).</summary>
internal enum DayWorkMode
{
    /// <summary>At the work site.</summary>
    OnSite,

    /// <summary>Remote (art. 330-A).</summary>
    Remote,
}

/// <summary>
/// A hybrid calendar (RF-MOD-002): the mode of each day of the week, for one week or for a cycle of two (weeks A and B). A day left out is on site.
/// SUPUESTO: week A is the ISO week (from Monday) that holds the first day of the pattern, and the weeks alternate from there, whatever the start of the
/// week of the tenant: the cycle never moves when that start changes.
/// </summary>
/// <param name="Weeks">One week, or the two weeks of the cycle; each one with the days it names.</param>
internal sealed record WeekPattern(IReadOnlyList<IReadOnlyDictionary<IsoDayOfWeek, DayWorkMode>> Weeks)
{
    /// <summary>The mode of <paramref name="date"/> under a pattern in force from <paramref name="validFrom"/>.</summary>
    /// <param name="date">The day.</param>
    /// <param name="validFrom">The first day of the pattern: it fixes week A.</param>
    public DayWorkMode ModeOn(LocalDate date, LocalDate validFrom)
    {
        var anchor = validFrom.With(DateAdjusters.PreviousOrSame(IsoDayOfWeek.Monday));
        var days = Period.DaysBetween(anchor, date);

        // Whole weeks from the anchor, rounded down also before it, so the cycle goes on backwards with the same parity.
        var weeks = days >= 0 ? days / 7 : (days - 6) / 7;
        var index = (int)(((weeks % Weeks.Count) + Weeks.Count) % Weeks.Count);
        return Weeks[index].TryGetValue(date.DayOfWeek, out var mode) ? mode : DayWorkMode.OnSite;
    }
}
