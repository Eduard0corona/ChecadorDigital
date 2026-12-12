using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The method <c>Geofence</c> (RF-VER-002, RN-142, 05 §7.1 step 5 and §7.2): the reading of the location against the geofences of the work site of the
/// punch, in their versions in force at its trusted time, with <c>Verification.max_accuracy_m</c> and <c>margin_m</c> of its policy
/// (<see cref="IOrganizationQueries.EvaluateGeofencesAsync"/>). <c>Inside</c> is <c>Pass</c>; <c>Outside</c> is <c>Fail</c>; <c>Indeterminate</c> (a
/// reading too coarse to say, or no geofence in force) is <c>Indeterminate</c>; the last two record the punch "en revisión" (D18: never refused). Without a
/// reading there is nothing to place, so the method cannot tell: <c>Indeterminate</c> without a version, and no query. It runs only when the rule of the
/// day asks for the method.
/// </summary>
internal sealed class GeofenceEvaluator(IOrganizationQueries organization) : IMethodEvaluator
{
    /// <summary>What a punch without a reading gets: it cannot be placed, so no geofence is named.</summary>
    internal static GeofenceOutcome NoReading { get; } = new(GeofenceResults.Indeterminate, null, null, null, null);

    /// <inheritdoc />
    public VerificationMethod Method => VerificationMethod.Geofence;

    /// <inheritdoc />
    public async ValueTask<MethodEvaluation> EvaluateAsync(PunchFacts facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.Location is not { } location)
        {
            return Evaluation(NoReading);
        }

        var where = facts.Day.Where;
        var reading = new GeofenceReading((double)location.Latitude, (double)location.Longitude, location.AccuracyM);
        var outcome = await organization.EvaluateGeofencesAsync(
                where.WorkSiteId, facts.TrustedAt, reading, where.Policies.MaxAccuracyM, where.Policies.MarginM, cancellationToken)
            .ConfigureAwait(false);
        return Evaluation(outcome);
    }

    /// <summary>The result of the method <c>Geofence</c> for what the geofences said (RN-142).</summary>
    /// <exception cref="InvalidOperationException">A result that is not one of <see cref="GeofenceResults.All"/>.</exception>
    internal static MethodOutcome OutcomeOf(GeofenceOutcome outcome) => outcome.Result switch
    {
        GeofenceResults.Inside => MethodOutcome.Pass,
        GeofenceResults.Outside => MethodOutcome.Fail,
        GeofenceResults.Indeterminate => MethodOutcome.Indeterminate,
        _ => throw new InvalidOperationException("The result of a geofence is Inside, Outside or Indeterminate."),
    };

    private static MethodEvaluation Evaluation(GeofenceOutcome outcome) => new(OutcomeOf(outcome), Geofence: outcome);
}
