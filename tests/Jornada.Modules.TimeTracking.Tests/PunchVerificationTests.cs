using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>The verification of a punch (05 §7.1 step 5, RN-141, RN-142) and its <c>MethodResultsJson</c> (06 ENT-Punch).</summary>
public sealed class PunchVerificationTests
{
    [Fact]
    public void A_rule_without_methods_passes_and_has_no_results()
    {
        var verification = PunchVerification.Of(MethodRequirement.Nothing, new Dictionary<VerificationMethod, MethodOutcome>());

        verification.Outcome.ShouldBe(VerificationOutcome.Pass);
        verification.Results.ShouldBeEmpty();
        verification.Json().ShouldBe("[]");
    }

    [Fact]
    public void A_method_without_an_evaluator_is_indeterminate_and_the_rule_fails_so_the_punch_goes_to_review()
    {
        var verification = PunchVerification.Of(new MethodRequirement([[VerificationMethod.WebIp]]), new Dictionary<VerificationMethod, MethodOutcome>());

        verification.Outcome.ShouldBe(VerificationOutcome.Fail, "D18: recorded en revisión, never discarded");
        verification.Results.ShouldBe([new MethodResult(VerificationMethod.WebIp, MethodOutcome.Indeterminate)]);
        verification.Json().ShouldBe("""[{"m":"WebIp","r":"Indeterminate"}]""");
    }

    [Fact]
    public void The_results_of_the_evaluators_decide_the_rule_and_each_method_appears_once_in_its_order()
    {
        var required = new MethodRequirement([[VerificationMethod.SelfieEvidence], [VerificationMethod.Geofence, VerificationMethod.RotatingQr]]);
        var evaluated = new Dictionary<VerificationMethod, MethodOutcome>
        {
            [VerificationMethod.Geofence] = MethodOutcome.Fail,
            [VerificationMethod.RotatingQr] = MethodOutcome.Pass,
            [VerificationMethod.SelfieEvidence] = MethodOutcome.Pass,
            [VerificationMethod.WebIp] = MethodOutcome.Fail,
        };

        var verification = PunchVerification.Of(required, evaluated);

        verification.Outcome.ShouldBe(VerificationOutcome.Pass, "one method of each group passes");
        verification.MethodNames.ShouldBe(["RotatingQr", "Geofence", "SelfieEvidence"], "the methods of the rule only, in the order of the enumeration");
        verification.Json().ShouldBe("""[{"m":"RotatingQr","r":"Pass"},{"m":"Geofence","r":"Fail"},{"m":"SelfieEvidence","r":"Pass"}]""");
    }

    [Fact]
    public void A_group_whose_methods_are_all_pending_leaves_the_rule_pending()
    {
        var verification = PunchVerification.Of(
            new MethodRequirement([[VerificationMethod.FaceVerification]]),
            new Dictionary<VerificationMethod, MethodOutcome> { [VerificationMethod.FaceVerification] = MethodOutcome.Pending });

        verification.Outcome.ShouldBe(VerificationOutcome.Pending);
    }
}
