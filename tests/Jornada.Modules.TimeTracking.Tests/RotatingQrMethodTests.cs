using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The row "QR rotativo" of RN-142 (RF-VER-004, 05 §7.3; BLK-F1-024 part 24a): what the QR said as the result of the method, its signal and its attributable
/// <c>Reject</c>, and what RN-141 and RN-144 then do with it. Without the punch path (part 24d), so no test here completes a CA of RF-VER-004.
/// </summary>
public sealed class RotatingQrMethodTests
{
    private static readonly ReviewThresholds Defaults = new(Severity.Medium, 50, JustificationOnHigh: false);

    // RN-141, example of 03: "(QR o geocerca) y selfie".
    private static readonly MethodRequirement QrOrGeofenceAndSelfie =
        new([[VerificationMethod.RotatingQr, VerificationMethod.Geofence], [VerificationMethod.SelfieEvidence]]);

    [Fact]
    public void RN_142_a_valid_QR_passes_without_a_signal_or_a_reject()
    {
        RotatingQrMethod.Of(RotatingQrResult.Valid).ShouldBe(new RotatingQrMethodResult(MethodOutcome.Pass, null, null));
    }

    [Fact]
    public void RN_142_an_expired_QR_fails_with_the_medium_synchronous_signal_QrTokenExpired_of_the_catalogue()
    {
        var result = RotatingQrMethod.Of(RotatingQrResult.Expired);

        result.ShouldBe(new RotatingQrMethodResult(MethodOutcome.Fail, new RiskSignal(RiskSignalCode.QrTokenExpired, Severity.Medium), null));
        RiskSignals.Definition(RiskSignalCode.QrTokenExpired).Detection.ShouldBe(SignalDetection.Sync, "06 §3.6.1: the punch path detects it");
    }

    [Fact]
    public void RN_142_a_false_signature_is_the_attributable_reject_QrSignatureInvalid_and_never_a_signal()
    {
        RotatingQrMethod.Of(RotatingQrResult.SignatureInvalid)
            .ShouldBe(new RotatingQrMethodResult(MethodOutcome.Fail, null, AttemptReason.QrSignatureInvalid));
    }

    [Fact]
    public void A_text_that_is_not_a_QR_or_no_QR_at_all_fails_the_method_without_a_signal_or_a_reject()
    {
        // SUPUESTO of the note: only a false HMAC is refused (RN-142); a text without one, like a punch without a QR, keeps the punch (D18).
        RotatingQrMethod.Of(RotatingQrResult.Malformed).ShouldBe(new RotatingQrMethodResult(MethodOutcome.Fail, null, null));
        RotatingQrMethod.Of(null).ShouldBe(new RotatingQrMethodResult(MethodOutcome.Fail, null, null));
    }

    [Fact]
    public void Only_a_false_signature_keeps_the_punch_as_an_attempt_every_other_result_records_it()
    {
        foreach (var value in Enum.GetValues<RotatingQrResult>().Cast<RotatingQrResult?>().Append(null))
        {
            var result = RotatingQrMethod.Of(value);
            var decision = InitialStatus.Decide(result.Reject, true, VerificationOutcome.Fail, false, result.Signal is { } signal ? [signal] : [], Defaults);

            if (value == RotatingQrResult.SignatureInvalid)
            {
                decision.ShouldBe(new PunchDecision.Attempt(AttemptReason.QrSignatureInvalid));
            }
            else
            {
                decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview, $"{value}: D18, recorded and never discarded");
            }
        }
    }

    [Fact]
    public void RN_141_an_expired_QR_whose_group_passes_by_the_geofence_passes_the_rule_but_its_medium_signal_still_sends_the_punch_to_review()
    {
        // RN-141's example: QR caducado + geocerca Inside + selfie → Pass. RN-144 then reviews any Medium signal by default (review_min_severity), so the
        // "salvo que otro método del mismo grupo dé Pass" of RF-VER-004 CA2 holds only for a tenant that raises the threshold (PREGUNTA ABIERTA of the note).
        var expired = RotatingQrMethod.Of(RotatingQrResult.Expired);
        var verification = PunchVerification.Of(
            QrOrGeofenceAndSelfie,
            new Dictionary<VerificationMethod, MethodOutcome>
            {
                [VerificationMethod.RotatingQr] = expired.Outcome,
                [VerificationMethod.Geofence] = MethodOutcome.Pass,
                [VerificationMethod.SelfieEvidence] = MethodOutcome.Pass,
            });
        verification.Outcome.ShouldBe(VerificationOutcome.Pass);

        InitialStatus.Decide(null, true, verification.Outcome, false, [expired.Signal!], Defaults)
            .ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 30, Severity.Medium));
        InitialStatus.Decide(null, true, verification.Outcome, false, [expired.Signal!], Defaults with { ReviewMinSeverity = Severity.High })
            .ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 30, Severity.Medium));
    }

    [Fact]
    public void A_value_outside_the_results_is_a_mistake_of_the_caller_not_a_result()
    {
        Should.Throw<InvalidOperationException>(() => RotatingQrMethod.Of((RotatingQrResult)42));
    }
}
