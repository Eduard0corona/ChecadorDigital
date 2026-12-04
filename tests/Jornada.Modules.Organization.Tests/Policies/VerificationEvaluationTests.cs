using Jornada.Modules.Organization.Contracts.Verification;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>RN-141: <c>Required = AND de grupos; grupo = OR de métodos</c>, and the result of a rule from the result of each method.</summary>
public sealed class VerificationEvaluationTests
{
    /// <summary>"(QR o geocerca) y selfie".</summary>
    private static readonly MethodRequirement QrOrGeofenceAndSelfie = new(
    [
        [VerificationMethod.RotatingQr, VerificationMethod.Geofence],
        [VerificationMethod.SelfieEvidence],
    ]);

    [Fact]
    public void RN_141_example_an_expired_qr_with_the_geofence_inside_and_a_selfie_passes()
    {
        // The example of RN-141 and of the "Terminado cuando" of BLK-F1-005: QR caducado + geocerca Inside + selfie-evidencia → Pass.
        var results = Results(
            (VerificationMethod.RotatingQr, MethodOutcome.Fail),
            (VerificationMethod.Geofence, MethodOutcome.Pass),
            (VerificationMethod.SelfieEvidence, MethodOutcome.Pass));

        VerificationEvaluation.Evaluate(QrOrGeofenceAndSelfie, results).ShouldBe(VerificationOutcome.Pass);
    }

    [Fact]
    public void A_group_without_a_pass_fails_the_rule_even_when_the_other_groups_pass()
    {
        // The selfie is missing: its group has no pass (RN-142: SelfieMissing → Fail).
        var results = Results(
            (VerificationMethod.RotatingQr, MethodOutcome.Pass),
            (VerificationMethod.Geofence, MethodOutcome.Pass),
            (VerificationMethod.SelfieEvidence, MethodOutcome.Fail));

        VerificationEvaluation.Evaluate(QrOrGeofenceAndSelfie, results).ShouldBe(VerificationOutcome.Fail);
    }

    [Fact]
    public void A_group_with_only_pending_methods_leaves_the_rule_pending()
    {
        var results = Results(
            (VerificationMethod.RotatingQr, MethodOutcome.Pass),
            (VerificationMethod.SelfieEvidence, MethodOutcome.Pending));

        VerificationEvaluation.Evaluate(QrOrGeofenceAndSelfie, results).ShouldBe(VerificationOutcome.Pending);
    }

    [Fact]
    public void A_group_with_a_pending_method_and_a_failed_one_is_not_only_pending_and_fails()
    {
        // RN-141 literally: Pending if a group has only Pending; otherwise Fail.
        var results = Results(
            (VerificationMethod.RotatingQr, MethodOutcome.Pending),
            (VerificationMethod.Geofence, MethodOutcome.Fail),
            (VerificationMethod.SelfieEvidence, MethodOutcome.Pass));

        VerificationEvaluation.Evaluate(QrOrGeofenceAndSelfie, results).ShouldBe(VerificationOutcome.Fail);
    }

    [Fact]
    public void A_pending_group_wins_over_a_failed_one()
    {
        // Pending is checked before Fail: the face service is down for one group while another one failed.
        var results = Results(
            (VerificationMethod.RotatingQr, MethodOutcome.Fail),
            (VerificationMethod.Geofence, MethodOutcome.Indeterminate),
            (VerificationMethod.SelfieEvidence, MethodOutcome.Pending));

        VerificationEvaluation.Evaluate(QrOrGeofenceAndSelfie, results).ShouldBe(VerificationOutcome.Pending);
    }

    [Fact]
    public void An_indeterminate_method_never_passes_its_group()
    {
        var geofenceOnly = new MethodRequirement([[VerificationMethod.Geofence]]);

        VerificationEvaluation.Evaluate(geofenceOnly, Results((VerificationMethod.Geofence, MethodOutcome.Indeterminate))).ShouldBe(VerificationOutcome.Fail);
    }

    [Fact]
    public void A_method_without_a_result_counts_as_not_passed()
    {
        // Only the geofence was evaluated: the group of the selfie has no result at all.
        VerificationEvaluation.Evaluate(QrOrGeofenceAndSelfie, Results((VerificationMethod.Geofence, MethodOutcome.Pass))).ShouldBe(VerificationOutcome.Fail);
    }

    [Fact]
    public void A_requirement_without_groups_passes()
    {
        VerificationEvaluation.Evaluate(MethodRequirement.Nothing, Results()).ShouldBe(VerificationOutcome.Pass);
    }

    [Fact]
    public void The_location_a_requirement_asks_for_comes_from_its_methods()
    {
        QrOrGeofenceAndSelfie.Location.ShouldBe(LocationRequirement.Geofence);
        new MethodRequirement([[VerificationMethod.FreeLocation], [VerificationMethod.SelfieEvidence]]).Location.ShouldBe(LocationRequirement.Free);
        new MethodRequirement([[VerificationMethod.WebIp]]).Location.ShouldBe(LocationRequirement.None);
        MethodRequirement.Nothing.Location.ShouldBe(LocationRequirement.None);
    }

    private static Dictionary<VerificationMethod, MethodOutcome> Results(params (VerificationMethod Method, MethodOutcome Outcome)[] results) =>
        results.ToDictionary(static result => result.Method, static result => result.Outcome);
}
