using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Organization.Contracts.Verification;
using NodaTime;

namespace Jornada.Modules.Organization.Domain.Kiosks;

/// <summary>
/// What a rotating QR said of a punch (RN-142): its result and, when its HMAC was the kiosk's, the window it was issued for (06 ENT-Punch
/// <c>QrWindow</c>). A forged or malformed QR names no window: what it says is not the kiosk's.
/// </summary>
/// <param name="Result">The result.</param>
/// <param name="Window">The window of a <see cref="RotatingQrResult.Valid"/> or <see cref="RotatingQrResult.Expired"/> QR; null otherwise.</param>
internal sealed record RotatingQrCheck(RotatingQrResult Result, long? Window)
{
    /// <summary>What a text that is not a QR in its canonical form says (<see cref="RotatingQrToken.TryParse"/> false).</summary>
    public static RotatingQrCheck Malformed { get; } = new(RotatingQrResult.Malformed, null);
}

/// <summary>
/// The rotating QR of a kiosk (RF-VER-004, 05 §7.3, ADR-006; BLK-F1-024 part 24a), in the style of TOTP (RFC 6238) with the whole HMAC:
/// <c>window = floor(trustedUnixTime / step)</c>, <c>mac = trunc128(HMAC-SHA256(K_kiosk, "JQR1|" + tenantShort + "|" + kioskShort + "|" + window))</c>
/// and the text <c>JQR1.{kioskShort}.{window}.{base32(mac)}</c> (<see cref="RotatingQrToken"/>). The kiosk issues it offline from its trusted time
/// (ADR-005); the server verifies it against the trusted time of the punch that carries it (RN-142: <c>|window − window(TrustedTimestamp)| ≤ 1</c>).
/// Pure: no store, no clock, no secret of its own. The secret <c>K_kiosk</c> (256 bits, generated at pairing and kept encrypted with the DEK of the
/// tenant, part 24b) always comes from the caller and is never copied, printed or put in an exception.
/// </summary>
/// <remarks>
/// <para>The HMAC is checked before the window, and in constant time: a forged QR is <see cref="RotatingQrResult.SignatureInvalid"/>, never
/// <see cref="RotatingQrResult.Expired"/>, and the time of the comparison says nothing of how much of it matched.</para>
/// <para><c>SUPUESTO:</c> "trunc128" keeps the leftmost 16 bytes of the HMAC (RFC 2104 §5), not the dynamic truncation of HOTP (RFC 4226 §5.3), which
/// gives a few decimal digits; 05 §7.3 asks for "HMAC completo, truncado a 128 bits". The message is the ASCII bytes of the text above, with the window
/// in decimal as the QR writes it, so the kiosk and the server sign the same characters they show and read.</para>
/// </remarks>
internal static class RotatingQrCodes
{
    /// <summary>The bytes of <c>K_kiosk</c> (ADR-006 decision 2, 05 §7.3: 256 bits).</summary>
    public const int SecretLength = 32;

    /// <summary>How many windows away from the trusted time a QR still checks the punch (RN-142, RF-VER-004: "± 1 ventana").</summary>
    public const int WindowTolerance = 1;

    private const char MessageSeparator = '|';

    /// <summary>The window of <paramref name="at"/> for a step of <paramref name="stepSeconds"/>: <c>floor(unixSeconds / step)</c>, counted from the epoch.</summary>
    /// <param name="at">The instant (the trusted time of the kiosk when it issues, of the punch when the server verifies).</param>
    /// <param name="stepSeconds">The step, from 15 to 120 seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">A step outside 15–120 s.</exception>
    public static long Window(Instant at, int stepSeconds)
    {
        if (stepSeconds is < RotatingQrKiosk.MinStepSeconds or > RotatingQrKiosk.MaxStepSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(stepSeconds), "The step of the rotating QR is from 15 to 120 seconds.");
        }

        // ToUnixTimeSeconds already rounds towards the start of time; the division rounds the same way, also before the epoch.
        var quotient = Math.DivRem(at.ToUnixTimeSeconds(), stepSeconds, out var remainder);
        return remainder < 0 ? quotient - 1 : quotient;
    }

    /// <summary>The QR that <paramref name="kiosk"/> shows at its trusted time <paramref name="trustedTime"/>.</summary>
    /// <param name="secret">Its <c>K_kiosk</c>, <see cref="SecretLength"/> bytes.</param>
    /// <param name="kiosk">The kiosk.</param>
    /// <param name="trustedTime">Its trusted time, not before the epoch (a window is never negative).</param>
    /// <exception cref="ArgumentException">A secret that does not have 32 bytes.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An instant before 1970-01-01T00:00:00Z.</exception>
    public static RotatingQrToken Issue(ReadOnlySpan<byte> secret, RotatingQrKiosk kiosk, Instant trustedTime)
    {
        ArgumentNullException.ThrowIfNull(kiosk);
        if (trustedTime < NodaConstants.UnixEpoch)
        {
            throw new ArgumentOutOfRangeException(nameof(trustedTime), "A rotating QR is issued from the Unix epoch on.");
        }

        return Issue(secret, kiosk, Window(trustedTime, kiosk.StepSeconds));
    }

    /// <summary>The QR of <paramref name="kiosk"/> for <paramref name="window"/>.</summary>
    /// <param name="secret">Its <c>K_kiosk</c>, <see cref="SecretLength"/> bytes.</param>
    /// <param name="kiosk">The kiosk.</param>
    /// <param name="window">The window, 0 or more.</param>
    /// <exception cref="ArgumentException">A secret that does not have 32 bytes.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A negative window.</exception>
    public static RotatingQrToken Issue(ReadOnlySpan<byte> secret, RotatingQrKiosk kiosk, long window)
    {
        CheckSecret(secret);
        ArgumentNullException.ThrowIfNull(kiosk);
        ArgumentOutOfRangeException.ThrowIfNegative(window);
        Span<byte> mac = stackalloc byte[RotatingQrToken.MacLength];
        Mac(secret, kiosk, window, mac);
        return RotatingQrToken.Create(kiosk.KioskShortCode, window, mac);
    }

    /// <summary>
    /// What <paramref name="token"/> says of a punch whose trusted time is <paramref name="trustedAt"/> (RN-142): <see cref="RotatingQrResult.SignatureInvalid"/>
    /// when its HMAC is not the one of <paramref name="secret"/> for the tenant, the kiosk and the window it names; else <see cref="RotatingQrResult.Valid"/>
    /// within one window of the trusted time and <see cref="RotatingQrResult.Expired"/> further.
    /// </summary>
    /// <param name="secret">The <c>K_kiosk</c> of the kiosk the QR names, <see cref="SecretLength"/> bytes.</param>
    /// <param name="kiosk">That kiosk: the caller looks it up by <see cref="RotatingQrToken.KioskShortCode"/> in the tenant of the punch.</param>
    /// <param name="token">The QR, already read (<see cref="RotatingQrToken.TryParse"/>; a text that does not read is <see cref="RotatingQrCheck.Malformed"/>).</param>
    /// <param name="trustedAt">The trusted time of the punch (RN-007).</param>
    /// <exception cref="ArgumentException">
    /// A secret that does not have 32 bytes, or a kiosk other than the one the QR names: a caller's mistake, never a verdict on the QR.
    /// </exception>
    public static RotatingQrCheck Verify(ReadOnlySpan<byte> secret, RotatingQrKiosk kiosk, RotatingQrToken token, Instant trustedAt)
    {
        CheckSecret(secret);
        ArgumentNullException.ThrowIfNull(kiosk);
        ArgumentNullException.ThrowIfNull(token);
        if (!string.Equals(token.KioskShortCode, kiosk.KioskShortCode, StringComparison.Ordinal))
        {
            throw new ArgumentException("The QR names another kiosk: verify it with the kiosk of its short code.", nameof(kiosk));
        }

        Span<byte> expected = stackalloc byte[RotatingQrToken.MacLength];
        Mac(secret, kiosk, token.Window, expected);
        if (!CryptographicOperations.FixedTimeEquals(expected, token.Mac))
        {
            return new RotatingQrCheck(RotatingQrResult.SignatureInvalid, null);
        }

        // A window of the QR can be as large as a long and the one of the trusted time negative: the difference is taken without overflow.
        var distance = Int128.Abs((Int128)token.Window - Window(trustedAt, kiosk.StepSeconds));
        return new RotatingQrCheck(distance <= WindowTolerance ? RotatingQrResult.Valid : RotatingQrResult.Expired, token.Window);
    }

    /// <summary>The leftmost 16 bytes of <c>HMAC-SHA256(K_kiosk, "JQR1|tenantShort|kioskShort|window")</c>.</summary>
    internal static void Mac(ReadOnlySpan<byte> secret, RotatingQrKiosk kiosk, long window, Span<byte> destination)
    {
        var message = Encoding.ASCII.GetBytes(string.Join(
            MessageSeparator, RotatingQrToken.Prefix, kiosk.TenantShortCode, kiosk.KioskShortCode, window.ToString(CultureInfo.InvariantCulture)));
        Span<byte> hash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(secret, message, hash);
        hash[..RotatingQrToken.MacLength].CopyTo(destination);
    }

    private static void CheckSecret(ReadOnlySpan<byte> secret)
    {
        if (secret.Length != SecretLength)
        {
            throw new ArgumentException("The secret of a kiosk has 32 bytes (256 bits, ADR-006).", nameof(secret));
        }
    }
}
