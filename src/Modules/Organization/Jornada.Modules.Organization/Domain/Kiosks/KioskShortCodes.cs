using System.Security.Cryptography;

namespace Jornada.Modules.Organization.Domain.Kiosks;

/// <summary>
/// The short code of a kiosk (06 ENT-Kiosk <c>ShortCode</c>, the <c>kioskShort</c> of its QR; BLK-F1-024 part 24b): 4 symbols of Crockford's base32
/// (<see cref="RotatingQrKiosk.ShortCodeLength"/>, <see cref="RotatingQrKiosk.Crockford"/>), drawn from a cryptographic source, as the short code of a
/// tenant (<c>TenantVocabulary.NewShortCode</c>). Unique in its tenant (<c>UQ_Kiosk_TenantId_ShortCode</c>), not across tenants: the QR is always read in
/// the tenant of the worker who scans it.
/// </summary>
/// <remarks>
/// The code is public: every QR of the kiosk shows it, and it says only which kiosk to check the QR against. It is never a secret nor part of one, and
/// it adds no entropy to anything (the pairing code included, PREGUNTA ABIERTA 5 of the block). It is random only so that the codes of a tenant do not
/// tell how many kiosks it has nor in which order they were created.
/// </remarks>
internal static class KioskShortCodes
{
    /// <summary>A new candidate, free in its tenant or not: <c>32⁴ = 1 048 576</c> codes.</summary>
    public static string New() => RandomNumberGenerator.GetString(RotatingQrKiosk.Crockford, RotatingQrKiosk.ShortCodeLength);
}
