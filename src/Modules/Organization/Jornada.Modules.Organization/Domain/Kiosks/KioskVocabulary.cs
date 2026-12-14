using System.Globalization;
using NodaTime;

namespace Jornada.Modules.Organization.Domain.Kiosks;

/// <summary>
/// The words of a kiosk as <c>org.Kiosk</c>, <c>org.KioskStatus</c> and <c>org.KioskPairingCode</c> store them (06 ENT-Kiosk, ENT-KioskPairingCode;
/// BLK-F1-024 part 24b). The CHECKs of the tables are built from these lists, so the code and the database never disagree on a word.
/// </summary>
internal static class KioskVocabulary
{
    /// <summary>Created and waiting for its pairing code to be redeemed: no key, no secret, no client yet.</summary>
    public const string Pending = "Pending";

    /// <summary>Paired: it has its key, its secret <c>K_kiosk</c> and its OpenIddict client.</summary>
    public const string Active = "Active";

    /// <summary>Revoked: its QR no longer checks a punch and its client no longer gets tokens (05 §7.4).</summary>
    public const string Revoked = "Revoked";

    /// <summary>The statuses of a kiosk (06 ENT-Kiosk <c>Status</c>).</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Pending, Active, Revoked];

    /// <summary>The modes of a kiosk (06 ENT-Kiosk <c>Mode</c>): it shows the rotating QR, it is a punch station (BLK-F2-002), or both.</summary>
    public static IReadOnlyList<string> Modes { get; } = ["RotatingQr", "PunchStation", "Both"];

    /// <summary>The ways a punch station identifies a worker (06 ENT-Kiosk <c>IdentificationMethods</c>), in their canonical order.</summary>
    public static IReadOnlyList<string> IdentificationMethods { get; } = ["Pin", "Card", "EmployeeQr"];

    /// <summary>What separates the methods in <c>IdentificationMethods</c>.</summary>
    public const char IdentificationMethodSeparator = ',';

    /// <summary>
    /// Every text <c>IdentificationMethods</c> may hold: each subset of <see cref="IdentificationMethods"/> in their canonical order, joined by
    /// <see cref="IdentificationMethodSeparator"/>, the empty one included (a kiosk that only shows the rotating QR identifies no one: the app of the worker
    /// does). One set of methods has one text, so two kiosks with the same methods store the same bytes.
    /// </summary>
    public static IReadOnlyList<string> IdentificationMethodSets { get; } =
        [.. Enumerable.Range(0, 1 << IdentificationMethods.Count).Select(static mask => Join(IdentificationMethods.Where((_, index) => (mask & (1 << index)) != 0)))];

    /// <summary>Where the private key of a kiosk lives (06 ENT-Kiosk <c>KeyStorage</c>), as its attestation says.</summary>
    public static IReadOnlyList<string> KeyStorages { get; } = ["StrongBox", "TEE", "SecureEnclave", "Software"];

    /// <summary>The step of the rotating QR of a new kiosk (06 ENT-Kiosk <c>QrStepSeconds</c>: default 30).</summary>
    public const int DefaultQrStepSeconds = 30;

    /// <summary>What the OpenIddict client of a kiosk is called before its id (06 ENT-Kiosk <c>OidcClientId</c>: <c>kiosk:{Id}</c>).</summary>
    public const string OidcClientIdPrefix = "kiosk:";

    /// <summary>The minutes a pairing code can be redeemed (06 ENT-KioskPairingCode, RF-ADM-016, UX-093: 10 minutes).</summary>
    public const int PairingCodeLifetimeMinutes = 10;

    /// <summary>How long a pairing code can be redeemed.</summary>
    public static Duration PairingCodeLifetime { get; } = Duration.FromMinutes(PairingCodeLifetimeMinutes);

    /// <summary>How long a pairing code is kept once it can no longer be redeemed (06 ENT-KioskPairingCode: R-OPS 7 days).</summary>
    public static Duration PairingCodeRetention { get; } = Duration.FromDays(7);

    /// <summary>The OpenIddict client of a kiosk: <c>kiosk:</c> and its id in lower case with hyphens, as 07 API-Kiosks shows it.</summary>
    public static string OidcClientId(Guid kioskId) => OidcClientIdPrefix + kioskId.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>The canonical text of a set of identification methods: each once, in the order of <see cref="IdentificationMethods"/>.</summary>
    /// <param name="methods">The methods, in any order, each at most once.</param>
    /// <exception cref="ArgumentException">A method that is not one of <see cref="IdentificationMethods"/>, or one named twice.</exception>
    public static string IdentificationMethodsText(IEnumerable<string> methods)
    {
        ArgumentNullException.ThrowIfNull(methods);
        var given = methods.ToList();
        if (given.Any(method => !IdentificationMethods.Contains(method, StringComparer.Ordinal)))
        {
            throw new ArgumentException("An identification method of a kiosk is Pin, Card or EmployeeQr.", nameof(methods));
        }

        if (given.Distinct(StringComparer.Ordinal).Count() != given.Count)
        {
            throw new ArgumentException("An identification method of a kiosk is named once.", nameof(methods));
        }

        return Join(IdentificationMethods.Where(method => given.Contains(method, StringComparer.Ordinal)));
    }

    private static string Join(IEnumerable<string> methods) => string.Join(IdentificationMethodSeparator, methods);
}
