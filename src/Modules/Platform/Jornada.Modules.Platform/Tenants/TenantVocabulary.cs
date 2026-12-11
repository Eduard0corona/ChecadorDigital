using System.Security.Cryptography;
using Jornada.Modules.Platform.Persistence;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Platform.Tenants;

/// <summary>The closed values of a tenant (06 ENT-Tenant, its CHECK constraints in 06 §10.1), its short code and its view.</summary>
internal static class TenantVocabulary
{
    public const string Trial = "Trial";

    public const string Active = "Active";

    public const string Grace = "Grace";

    public const string Purged = "Purged";

    public const string KekActive = "Active";

    public const string MexicoCentral = "mexicocentral";

    public const string DefaultTimeZone = "America/Mexico_City";

    public const int DisplayNameMaxLength = 200;

    /// <summary>
    /// SUPUESTO: the short code has 4 characters. 06 gives it up to 8 (vc(8)) and shows the one of a tenant inside a pairing code of 06
    /// ENT-KioskPairingCode, <c>T4KQ-8H2M-PX</c>: its first group, 4 characters, of the alphabet of Crockford (it has an 8, which the base32 of RFC 4648
    /// does not). 32⁴ codes are over a million: enough for every tenant of the product, and short to dictate or type when a kiosk is paired.
    /// </summary>
    public const int ShortCodeLength = 4;

    /// <summary>The base32 alphabet of Crockford: digits and capitals without I, L, O and U, which read like 1, 0 or a word.</summary>
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>RFC 3339 instants in UTC with milliseconds, as the rest of the API.</summary>
    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>A random short code from a cryptographic source: who knows one code cannot guess the next one.</summary>
    public static string NewShortCode() => new(RandomNumberGenerator.GetItems<char>(Crockford, ShortCodeLength));

    /// <summary>Whether a text is a short code of this alphabet and length.</summary>
    public static bool IsShortCode(string? text) => text is { Length: ShortCodeLength } && text.All(static character => Crockford.Contains(character, StringComparison.Ordinal));

    public static TenantView View(TenantRecord tenant) => new(
        tenant.Id,
        tenant.ShortCode,
        tenant.DisplayName,
        tenant.Status,
        tenant.DefaultTimeZone,
        tenant.DataRegion,
        tenant.KekKeyName,
        tenant.KekStatus,
        tenant.TrialEndsAtUtc is { } trialEnd ? Format(trialEnd) : null,
        Format(tenant.CreatedAtUtc));

    private static string Format(DateTime utc) => InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));
}
