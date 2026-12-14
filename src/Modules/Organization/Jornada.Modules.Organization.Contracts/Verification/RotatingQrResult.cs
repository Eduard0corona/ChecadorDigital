namespace Jornada.Modules.Organization.Contracts.Verification;

/// <summary>
/// What a rotating QR scanned with the app says of a punch (RF-VER-004, RN-142 row "QR rotativo", 05 §7.3, ADR-006): the result of its form, of its
/// HMAC and of its window against the trusted time of the punch. The kiosk that owns its secret checks it (BLK-F1-024 part 24a); the punch path turns it
/// into the result of the method (<c>RotatingQrMethod</c> of TimeTracking). The checks that need the kiosk in the store (whether it exists, is active at
/// the trusted time and serves the work site of the worker) come with part 24d.
/// </summary>
public enum RotatingQrResult
{
    /// <summary>The HMAC is the one of the kiosk and the window is within one of the window of the trusted time (<c>|Δwindow| ≤ 1</c>).</summary>
    Valid,

    /// <summary>The HMAC is the one of the kiosk but the window is further: an old photo of the QR (RN-142 <c>QrTokenExpired</c>).</summary>
    Expired,

    /// <summary>
    /// The text has the form of a QR of the kiosk but its HMAC is not the one of its secret: a forged QR, or one whose window or kiosk was altered
    /// (RN-142 "firma falsa → Reject", 06 §3.6.1 <c>QrSignatureInvalid</c>).
    /// </summary>
    SignatureInvalid,

    /// <summary>
    /// The text is not a QR of a kiosk in its canonical form (another prefix, a field missing or extra, lowercase, padding, leading zeros...): there is no
    /// HMAC to check.
    /// </summary>
    Malformed,
}
