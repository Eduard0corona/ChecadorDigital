using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>
/// How long a selfie is kept (D27; 06 <c>PunchEvidence.RetainUntilUtc</c> and <c>ENT-RetentionPolicy</c>; 08 §8): <c>CapturedAtUtc</c> + R-SELFIE days, with
/// R-SELFIE 90 by default and 30 to 180 allowed, extended (never shortened) while a dispute, an open review or a legal hold needs it.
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
    /// The <c>RetainUntilUtc</c> after the holds that need the photo longer (the end of a dispute, of an open review, of a legal hold, D28): the latest of all.
    /// An earlier hold never shortens it.
    /// </summary>
    public static Instant Extend(Instant retainUntil, IEnumerable<Instant> holdsUntil)
    {
        ArgumentNullException.ThrowIfNull(holdsUntil);
        var latest = retainUntil;
        foreach (var until in holdsUntil)
        {
            if (until > latest)
            {
                latest = until;
            }
        }

        return latest;
    }

    /// <summary>Whether the selfie is still kept at <paramref name="now"/>: <c>RetainUntilUtc</c> is the first instant it is not (as in the reads of 10a).</summary>
    public static bool IsKept(Instant retainUntil, Instant now) => retainUntil > now;
}
