using NodaTime;

namespace Jornada.Modules.Organization.Domain.Geofences;

/// <summary>What a geofence says of a reading (RN-142, 05 §7.2, 06 ENT-Punch <c>GeofenceResult</c>).</summary>
internal enum GeofenceVerdict
{
    /// <summary>Inside: the method passes.</summary>
    Inside,

    /// <summary>Outside, with its distance to the edge: the method fails and the punch is recorded "en revisión" (RF-VER-002 CA2, D18).</summary>
    Outside,

    /// <summary>The reading is too coarse to tell, or there is no geofence to compare with: the punch is recorded "en revisión" too (RF-VER-001 CA2).</summary>
    Indeterminate,
}

/// <summary>
/// The values of the policies of the worker that RN-142 reads (03 §12.3): always from the policy that applies, never constants (AI-01 §4 inv. 7 keeps
/// these out of the code as it keeps the legal ones; their defaults, 100 and 0, live in <c>PolicyCatalog</c>).
/// </summary>
/// <param name="MaxAccuracyM"><c>P.Verification.max_accuracy_m</c>: the coarsest reading that still counts on its own, in metres (1 or more).</param>
/// <param name="MarginM"><c>P.Verification.margin_m</c>: the "beneficio de la duda" of RF-VER-002, in metres (0 or more).</param>
internal sealed record GeofenceThresholds(int MaxAccuracyM, int MarginM)
{
    /// <summary>The thresholds, checked.</summary>
    public int MaxAccuracyM { get; } = MaxAccuracyM >= 1 ? MaxAccuracyM : throw new ArgumentOutOfRangeException(nameof(MaxAccuracyM), "max_accuracy_m is 1 or more.");

    /// <summary>The margin, checked.</summary>
    public int MarginM { get; } = MarginM >= 0 ? MarginM : throw new ArgumentOutOfRangeException(nameof(MarginM), "margin_m is 0 or more.");
}

/// <summary>
/// RN-142 for one geofence, with <c>s</c> the signed distance to its edge (<see cref="EdgeDistance"/>), <c>a</c> the accuracy of the reading, <c>A</c>
/// <c>max_accuracy_m</c> and <c>M</c> <c>margin_m</c>:
/// <list type="bullet">
/// <item><c>Inside</c> when <c>a ≤ A</c> and <c>s ≤ a + M</c> (RF-VER-002: "dentro si la distancia al borde ≤ precisión", with the margin), or when the
/// whole circle of the reading fits, <c>s + a ≤ 0</c>, however coarse it is;</item>
/// <item>otherwise <c>Indeterminate</c> when <c>a &gt; A</c> ("no cabe el círculo completo");</item>
/// <item>otherwise <c>Outside</c>.</item>
/// </list>
/// Every limit counts as inside. A reading of 300 m 5 km away is <c>Indeterminate</c>, as RN-142 says, not <c>Outside</c>: both go to review.
/// </summary>
internal static class GeofenceRule
{
    /// <summary>The verdict of RN-142.</summary>
    public static GeofenceVerdict Evaluate(double signedDistanceM, int accuracyM, GeofenceThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        ArgumentOutOfRangeException.ThrowIfNegative(accuracyM);
        if (double.IsNaN(signedDistanceM))
        {
            throw new ArgumentOutOfRangeException(nameof(signedDistanceM), "A distance is a number.");
        }

        if (signedDistanceM + accuracyM <= 0)
        {
            return GeofenceVerdict.Inside;
        }

        if (accuracyM > thresholds.MaxAccuracyM)
        {
            return GeofenceVerdict.Indeterminate;
        }

        return signedDistanceM <= accuracyM + thresholds.MarginM ? GeofenceVerdict.Inside : GeofenceVerdict.Outside;
    }
}

/// <summary>
/// The two roundings of the distance to the edge (05 §7.2, D34): to 10 m for the reviewer (<c>time.PunchLocation.DistanceToGeofenceM</c>, suppressed with
/// the coordinates) and to 100 m for the record and the chain (<c>time.Punch.GeofenceDistanceM</c>, <c>distanceM</c>, kept forever). Both from the
/// distance as measured, never one from the other (263 m is 260 and 300; 300 from 260 would be the same, but 250 from 245 would not). A distance inside
/// counts as 0.
/// <c>SUPUESTO</c> (BLK-F1-010 part 10a, ADR-IMP-006): a half rounds away from zero, as a person rounds (250 m is 300 to the 100 m), not to the even.
/// </summary>
internal static class GeofenceDistances
{
    /// <summary>The step for the reviewer, in metres.</summary>
    public const int ReviewerStepM = 10;

    /// <summary>The step for the record and the chain, in metres.</summary>
    public const int RecordStepM = 100;

    /// <summary>The distance outside the edge, rounded to <paramref name="stepM"/>; 0 inside or on the edge.</summary>
    public static int Rounded(double signedDistanceM, int stepM)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stepM);
        var outside = Math.Max(0, signedDistanceM);
        return checked((int)(Math.Round(outside / stepM, MidpointRounding.AwayFromZero) * stepM));
    }
}

/// <summary>A version of a geofence, with its period and its shape, as the evaluation reads it (06 ENT-GeofenceVersion).</summary>
/// <param name="GeofenceId">The geofence.</param>
/// <param name="VersionId">The version (06 <c>GeofenceVersionId</c> of the punch).</param>
/// <param name="Shape">Its shape.</param>
/// <param name="ValidFrom">When it starts (06 <c>ValidFromUtc</c>), included.</param>
/// <param name="ValidTo">When the next version replaced it or the geofence was deactivated (06 <c>ValidToUtc</c>), excluded; null while in force.</param>
internal sealed record GeofenceVersionCandidate(Guid GeofenceId, Guid VersionId, GeofenceShape Shape, Instant ValidFrom, Instant? ValidTo)
{
    /// <summary>Whether the version is the one in force at <paramref name="at"/>: <c>ValidFrom ≤ at &lt; ValidTo</c>.</summary>
    public bool InForceAt(Instant at) => ValidFrom <= at && (ValidTo is not { } to || at < to);
}

/// <summary>What the geofences of a work site said of a reading (05 §7.2): the verdict, the version it names and the two roundings of its distance.</summary>
/// <param name="Verdict">The verdict.</param>
/// <param name="VersionId">The version evaluated; null when no geofence of the site was in force.</param>
/// <param name="ReviewerDistanceM">The distance outside its edge to 10 m; null without a version.</param>
/// <param name="RecordDistanceM">The distance outside its edge to 100 m, 0 when inside (D34); null without a version.</param>
internal sealed record GeofenceCheck(GeofenceVerdict Verdict, Guid? VersionId, int? ReviewerDistanceM, int? RecordDistanceM)
{
    /// <summary>No geofence of the site was in force at the time: nothing to compare with.</summary>
    public static GeofenceCheck NoGeofence { get; } = new(GeofenceVerdict.Indeterminate, null, null, null);
}

/// <summary>
/// The geofences of a work site against a reading (RF-VER-002, RF-ADM-004: "varias por centro, p. ej., edificio + estacionamiento"), with the version of
/// each one in force at the trusted time (RF-VER-002 CA3, RF-ADM-004 CA2).
/// <c>SUPUESTO</c> (BLK-F1-010 part 10a, ADR-IMP-006): the documents do not say how several geofences combine, so
/// <list type="bullet">
/// <item>inside one is inside the site, and the version named is the one the reading is deepest in (the most negative distance);</item>
/// <item>otherwise the verdict is the one RN-142 gives the nearest geofence (all of them give the same: <c>Indeterminate</c> when the reading is too
/// coarse, <c>Outside</c> otherwise), with its version and its distance;</item>
/// <item>a tie goes to the smallest version id, so the same punch always names the same version;</item>
/// <item>without any version in force, <c>Indeterminate</c> with no version (<see cref="GeofenceCheck.NoGeofence"/>), as the method of a rule that asks
/// for a geofence at a site without one cannot tell (RF-ADM-003 CA2 warns about it when the rule is saved).</item>
/// </list>
/// </summary>
internal static class GeofenceEvaluation
{
    /// <summary>The check of RN-142 for the versions of the geofences of a site.</summary>
    /// <param name="versions">Every version of the active geofences of the site; the ones not in force at <paramref name="at"/> are left out here.</param>
    /// <param name="at">The trusted time of the punch (RN-007), or the time of a simulation.</param>
    /// <param name="point">The reading.</param>
    /// <param name="accuracyM">Its accuracy, in metres.</param>
    /// <param name="thresholds">The values of the policies of the worker.</param>
    public static GeofenceCheck Evaluate(
        IEnumerable<GeofenceVersionCandidate> versions,
        Instant at,
        GeoCoordinate point,
        int accuracyM,
        GeofenceThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(thresholds);
        var measured = versions
            .Where(version => version.InForceAt(at))
            .Select(version => (version.VersionId, Distance: EdgeDistance.SignedM(version.Shape, point)))
            .Select(entry => (entry.VersionId, entry.Distance, Verdict: GeofenceRule.Evaluate(entry.Distance, accuracyM, thresholds)))
            .OrderBy(static entry => entry.Verdict == GeofenceVerdict.Inside ? 0 : 1)
            .ThenBy(static entry => entry.Distance)
            .ThenBy(static entry => entry.VersionId)
            .ToList();
        if (measured.Count == 0)
        {
            return GeofenceCheck.NoGeofence;
        }

        var best = measured[0];
        return new GeofenceCheck(
            best.Verdict,
            best.VersionId,
            GeofenceDistances.Rounded(best.Distance, GeofenceDistances.ReviewerStepM),
            best.Verdict == GeofenceVerdict.Inside ? 0 : GeofenceDistances.Rounded(best.Distance, GeofenceDistances.RecordStepM));
    }
}
