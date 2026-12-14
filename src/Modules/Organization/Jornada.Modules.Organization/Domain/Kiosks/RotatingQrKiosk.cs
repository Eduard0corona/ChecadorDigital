using NodaTime;

namespace Jornada.Modules.Organization.Domain.Kiosks;

/// <summary>
/// What of a kiosk its rotating QR binds, besides its secret (05 §7.3, ADR-006, 06 ENT-Kiosk): the short code of its tenant (<c>tenantShort</c>, inside the
/// HMAC only), its own short code (<c>kioskShort</c>, in the QR and in the HMAC) and the step of its windows (<c>QrStepSeconds</c>). None of it is secret;
/// the secret <c>K_kiosk</c> never lives here, so no <see cref="ToString"/>, log or exception can show it.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> both short codes have 4 symbols of Crockford's base32 (digits and capitals without I, L, O and U). The tenant's already does (BLK-F1-002,
/// <c>TenantVocabulary.ShortCodeLength</c>); 06 lets the kiosk's take up to 6 (<c>vc(6)</c>), and its examples have 4 (<c>8H2M</c> in 07 API-Kiosks,
/// <c>K7Q3</c> in 05 §6.2). The alphabet also keeps the separator <c>|</c> of the HMAC message out of both fields, so two kiosks can never sign the same
/// message.
/// </remarks>
internal sealed record RotatingQrKiosk
{
    /// <summary>The symbols of a short code.</summary>
    public const int ShortCodeLength = 4;

    /// <summary>The shortest step (06 ENT-Kiosk <c>QrStepSeconds</c> CK 15–120; 05 §7.3; ADR-006).</summary>
    public const int MinStepSeconds = 15;

    /// <summary>The longest step.</summary>
    public const int MaxStepSeconds = 120;

    /// <summary>Crockford's base32, the alphabet of every short code of the product.</summary>
    internal const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>A kiosk as its QR binds it.</summary>
    /// <param name="tenantShortCode">The short code of its tenant (06 ENT-Tenant <c>ShortCode</c>).</param>
    /// <param name="kioskShortCode">Its short code (06 ENT-Kiosk <c>ShortCode</c>).</param>
    /// <param name="stepSeconds">The step of its windows, from <see cref="MinStepSeconds"/> to <see cref="MaxStepSeconds"/> seconds.</param>
    /// <exception cref="ArgumentException">A short code that is not 4 symbols of Crockford's base32 in capitals.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A step outside 15–120 s.</exception>
    public RotatingQrKiosk(string tenantShortCode, string kioskShortCode, int stepSeconds)
    {
        TenantShortCode = IsShortCode(tenantShortCode)
            ? tenantShortCode
            : throw new ArgumentException("The short code of the tenant has 4 symbols of Crockford's base32 in capitals.", nameof(tenantShortCode));
        KioskShortCode = IsShortCode(kioskShortCode)
            ? kioskShortCode
            : throw new ArgumentException("The short code of the kiosk has 4 symbols of Crockford's base32 in capitals.", nameof(kioskShortCode));
        StepSeconds = stepSeconds is >= MinStepSeconds and <= MaxStepSeconds
            ? stepSeconds
            : throw new ArgumentOutOfRangeException(nameof(stepSeconds), "The step of the rotating QR is from 15 to 120 seconds.");
    }

    /// <summary>The short code of the tenant.</summary>
    public string TenantShortCode { get; }

    /// <summary>The short code of the kiosk.</summary>
    public string KioskShortCode { get; }

    /// <summary>The step of its windows, in seconds.</summary>
    public int StepSeconds { get; }

    /// <summary>The step of its windows.</summary>
    public Duration Step => Duration.FromSeconds(StepSeconds);

    /// <summary>Whether <paramref name="text"/> is a short code: 4 symbols of Crockford's base32 in capitals, nothing else.</summary>
    public static bool IsShortCode(string? text) =>
        text is { Length: ShortCodeLength } && text.All(static symbol => Crockford.Contains(symbol, StringComparison.Ordinal));
}
