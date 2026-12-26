using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>
/// How long a selfie is kept (D27; 06 <c>PunchEvidence.RetainUntilUtc</c> and <c>ENT-RetentionPolicy</c>; 08 §8): <c>CapturedAtUtc</c> + R-SELFIE days, with
/// R-SELFIE 90 by default and 30 to 180 allowed, extended (never shortened) while a dispute, an open review or a legal hold needs it, without end while a
/// hold has no end date.
/// </summary>
/// <remarks>
/// The days are the tenant's resolved policy value, passed in: <c>compl.RetentionPolicy</c> does not exist yet (BLK-F2-001), and until then the caller passes
/// <see cref="DefaultDays"/>. The bounds are the check of the policy (<c>CK Selfie 30–180</c>), so a value outside them is a bug, not a policy.
/// </remarks>
internal static class SelfieRetention
{
    /// <summary>R-SELFIE by default (D27).</summary>
    public const int DefaultDays = 90;

    /// <summary>The shortest R-SELFIE a tenant may choose (D27).</summary>
    public const int MinDays = 30;

    /// <summary>The longest R-SELFIE a tenant may choose (D27).</summary>
    public const int MaxDays = 180;

    /// <summary>The <c>RetainUntilUtc</c> of a selfie captured at <paramref name="capturedAt"/> under a policy of <paramref name="days"/>.</summary>
    public static Instant RetainUntil(Instant capturedAt, int days)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, MinDays);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(days, MaxDays);
        return capturedAt + Duration.FromDays(days);
    }

    /// <summary>
    /// Until when the selfie is kept after the holds that need it longer (a dispute, an open review, a legal hold, D28): the latest of all, never earlier than
    /// <paramref name="retainUntil"/>. A hold without an end date (null) keeps it <see cref="SelfieKeptUntil.WithoutEnd"/>: no end is ever invented for it.
    /// </summary>
    /// <param name="retainUntil">The <c>RetainUntilUtc</c> of the policy (<see cref="RetainUntil"/>).</param>
    /// <param name="holdsUntil">The end of each hold, or null for a hold that is open without an end date.</param>
    public static SelfieKeptUntil Extend(Instant retainUntil, IEnumerable<Instant?> holdsUntil)
    {
        ArgumentNullException.ThrowIfNull(holdsUntil);
        var latest = retainUntil;
        foreach (var until in holdsUntil)
        {
            if (until is not { } end)
            {
                return SelfieKeptUntil.WithoutEnd;
            }

            if (end > latest)
            {
                latest = end;
            }
        }

        return SelfieKeptUntil.At(latest);
    }

    /// <summary>Whether the selfie is still kept at <paramref name="now"/>: <c>RetainUntilUtc</c> is the first instant it is not (as in the reads of 10a).</summary>
    public static bool IsKept(Instant retainUntil, Instant now) => retainUntil > now;

    /// <summary>Whether the selfie is still kept at <paramref name="now"/> after its holds: always while held without end, otherwise as <see cref="IsKept(Instant, Instant)"/>.</summary>
    public static bool IsKept(SelfieKeptUntil keptUntil, Instant now) => keptUntil.Until is not { } until || IsKept(until, now);
}

/// <summary>
/// Until when a selfie is kept once its holds count (<see cref="SelfieRetention.Extend"/>): an instant, or <see cref="WithoutEnd"/> while a hold without an end
/// date needs it. Its default value is <see cref="WithoutEnd"/>, the one that deletes nothing.
/// </summary>
internal readonly record struct SelfieKeptUntil
{
    private SelfieKeptUntil(Instant? until) => Until = until;

    /// <summary>Kept while an open hold lasts: no deletion and no end date until the hold ends (D28).</summary>
    public static SelfieKeptUntil WithoutEnd => default;

    /// <summary>The first instant at which the selfie is no longer kept; null only <see cref="WithoutEnd"/>.</summary>
    public Instant? Until { get; }

    /// <summary>Whether an open hold keeps it without an end date.</summary>
    public bool IsWithoutEnd => Until is null;

    /// <summary>Kept until <paramref name="until"/> (excluded).</summary>
    public static SelfieKeptUntil At(Instant until) => new(until);
}
