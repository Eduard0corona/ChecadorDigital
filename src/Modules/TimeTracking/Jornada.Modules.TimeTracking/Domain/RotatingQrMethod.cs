using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>What the method <c>RotatingQr</c> gives a punch (RN-142): its result, the signal it adds and the attributable <c>Reject</c> it makes.</summary>
/// <param name="Outcome">The result of the method (RN-141 folds it into the rule).</param>
/// <param name="Signal">The signal of the punch path it adds (<c>QrTokenExpired</c>); null for the others.</param>
/// <param name="Reject">The attributable <c>Reject</c> (<c>QrSignatureInvalid</c>): the punch is kept as an attempt (RN-144); null for the others.</param>
internal sealed record RotatingQrMethodResult(MethodOutcome Outcome, RiskSignal? Signal, AttemptReason? Reject);

/// <summary>
/// The row "QR rotativo" of RN-142 (RF-VER-004, 05 §7.3; BLK-F1-024 part 24a): what the QR scanned with the app said (<see cref="RotatingQrResult"/>, from
/// the kiosk that owns its secret) as the result of the method. Its evaluator in the punch path comes with part 24d.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><see cref="RotatingQrResult.Valid"/>: <c>Pass</c>.</item>
/// <item><see cref="RotatingQrResult.Expired"/>: <c>Fail</c> with <c>QrTokenExpired</c> (Medium, 06 §3.6.1); the punch is recorded "en revisión" unless
/// another method of its group passes and nothing else sends it to review (RF-VER-004 CA2, RN-141, RN-144). Never refused (D18).</item>
/// <item><see cref="RotatingQrResult.SignatureInvalid"/>: the attributable <c>Reject</c> <c>QrSignatureInvalid</c> (RN-142 "firma falsa → Reject",
/// RN-143, 06 §3.6.1): no punch, a chained <c>PunchAttempt</c> (05 §7.1 step 1). The result of the method is <c>Fail</c>, which RN-144 never reaches.</item>
/// <item><see cref="RotatingQrResult.Malformed"/>: <c>Fail</c>, no signal and no <c>Reject</c>. <c>SUPUESTO:</c> RN-142 refuses only a false
/// signature; a text that is not a QR has no HMAC to be false, so it counts as no QR at all and D18 keeps the punch "en revisión"
/// (<c>PREGUNTA ABIERTA</c> in the note of BLK-F1-024).</item>
/// <item>No QR (the app sent none while the rule asks for it): <c>Fail</c>. <c>SUPUESTO:</c> the worker did not scan, so the method did not check the
/// punch, as a selfie that is missing (RN-142 <c>SelfieMissing</c>) or a location that was never read for <c>FreeLocation</c>.</item>
/// </list>
/// </remarks>
internal static class RotatingQrMethod
{
    private static readonly RotatingQrMethodResult Passed = new(MethodOutcome.Pass, null, null);

    private static readonly RotatingQrMethodResult Failed = new(MethodOutcome.Fail, null, null);

    private static readonly RotatingQrMethodResult Expired = new(MethodOutcome.Fail, RiskSignals.Of(RiskSignalCode.QrTokenExpired), null);

    private static readonly RotatingQrMethodResult Forged = new(MethodOutcome.Fail, null, AttemptReason.QrSignatureInvalid);

    /// <summary>The result of the method for what the QR said; null when the punch brought no QR.</summary>
    /// <exception cref="InvalidOperationException">A value that is not one of <see cref="RotatingQrResult"/>.</exception>
    public static RotatingQrMethodResult Of(RotatingQrResult? result) => result switch
    {
        null => Failed,
        RotatingQrResult.Valid => Passed,
        RotatingQrResult.Expired => Expired,
        RotatingQrResult.SignatureInvalid => Forged,
        RotatingQrResult.Malformed => Failed,
        _ => throw new InvalidOperationException("The result of a rotating QR is Valid, Expired, SignatureInvalid or Malformed."),
    };
}
