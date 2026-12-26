using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Devices;

/// <summary>The platform of a device (06 ENT-EmployeeDevice <c>Platform</c>).</summary>
internal enum DevicePlatform
{
    /// <summary>Android: Keystore, Key Attestation and Play Integrity.</summary>
    Android,

    /// <summary>iOS: Secure Enclave and App Attest.</summary>
    iOS,
}

/// <summary>Where the private key of a device lives (06 ENT-EmployeeDevice <c>KeyStorage</c>; 05 §6.1: StrongBox, then TEE, on Android; Secure Enclave on iOS).</summary>
internal enum DeviceKeyStorage
{
    /// <summary>A dedicated secure chip of Android.</summary>
    StrongBox,

    /// <summary>The trusted execution environment of Android.</summary>
    TEE,

    /// <summary>The Secure Enclave of iOS.</summary>
    SecureEnclave,

    /// <summary>No secure hardware: accepted with <c>WeakKeyStorage</c> and a shorter offline window (05 §6.1, 08 RR-12).</summary>
    Software,
}

/// <summary>The verdict of the attestation of a binding (06 ENT-EmployeeDevice <c>AttestationResult</c>).</summary>
internal enum AttestationResult
{
    /// <summary>Every check ran and passed.</summary>
    Verified,

    /// <summary>Some checks passed and the others could not run; none failed.</summary>
    Partial,

    /// <summary>At least one check failed (a repackaged app, an emulator, a chain that does not reach a root of Google, another challenge).</summary>
    Failed,

    /// <summary>No check could run (no Play services, no App Attest, the validators are off). Never a success (D60).</summary>
    NotAvailable,
}

/// <summary>The outcome of one check of the attestation, as a validator of BLK-F1-011 part 11c gives it (Key Attestation, Play Integrity, App Attest).</summary>
internal enum AttestationCheck
{
    /// <summary>The check ran and passed.</summary>
    Passed,

    /// <summary>The check ran and failed.</summary>
    Failed,

    /// <summary>The check could not run.</summary>
    NotAvailable,
}

/// <summary>
/// The rules of the attestation of a binding and of the key it proves (05 §6.1, §6.6; SEC-012, SEC-015; 08 RR-12), pure. The attestation is evidence of
/// the integrity of the app and of where its key lives, never of the place, the time or the activity of the worker (D60).
/// </summary>
internal static class DeviceAttestation
{
    /// <summary>The offline window of a key without secure hardware (05 §6.6, 08 RR-12, 07 API-Devices: 24 h).</summary>
    public static Duration SoftwareKeyOfflineWindow { get; } = Duration.FromHours(24);

    /// <summary>The greatest value of <c>Verification.offline_max_window_hours</c> (D25: 168 h, 7 days).</summary>
    public const int MaxOfflineWindowHours = 168;

    /// <summary>
    /// The verdict of a binding from its checks: <see cref="AttestationResult.Failed"/> when one failed, <see cref="AttestationResult.Verified"/> when all
    /// passed, <see cref="AttestationResult.NotAvailable"/> when none ran, <see cref="AttestationResult.Partial"/> otherwise.
    /// </summary>
    /// <param name="checks">The checks that apply to the platform; none at all is <see cref="AttestationResult.NotAvailable"/>, never a success (D60).</param>
    /// <remarks><c>SUPUESTO:</c> 06 names the four verdicts without defining them; this is the reading that never turns a missing check into a pass.</remarks>
    public static AttestationResult Combine(IReadOnlyCollection<AttestationCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        if (checks.Contains(AttestationCheck.Failed))
        {
            return AttestationResult.Failed;
        }

        // No check at all lands here too (All of nothing is true): it is never a success.
        if (checks.All(static check => check == AttestationCheck.NotAvailable))
        {
            return AttestationResult.NotAvailable;
        }

        return checks.All(static check => check == AttestationCheck.Passed) ? AttestationResult.Verified : AttestationResult.Partial;
    }

    /// <summary>Whether a platform can hold a key in that storage: StrongBox, TEE or Software on Android; Secure Enclave or Software on iOS.</summary>
    /// <param name="platform">The platform of the device.</param>
    /// <param name="storage">The storage the app declares or the attestation proves.</param>
    public static bool Fits(DevicePlatform platform, DeviceKeyStorage storage) => storage == DeviceKeyStorage.Software || platform switch
    {
        DevicePlatform.Android => storage is DeviceKeyStorage.StrongBox or DeviceKeyStorage.TEE,
        DevicePlatform.iOS => storage == DeviceKeyStorage.SecureEnclave,
        _ => false,
    };

    /// <summary>
    /// The storage the server trusts: the weaker of what the app declares and what the attestation proves; <see cref="DeviceKeyStorage.Software"/> when the
    /// attestation proves none.
    /// </summary>
    /// <param name="platform">The platform of the device.</param>
    /// <param name="declared">The <c>keyStorage</c> of <c>POST /devices</c>.</param>
    /// <param name="proven">
    /// The storage a validator proved for this very key, or null: on Android, the security level Key Attestation gives for the key of the leaf certificate.
    /// </param>
    /// <exception cref="ArgumentException">A storage the platform cannot hold (11c answers <c>ValidationFailed</c>).</exception>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO:</c> a hardware storage the attestation does not prove counts as software: it gets the 24 h window and <c>WeakKeyStorage</c>. This says
    /// that there is no proof of hardware, not that the key is in software. While the validators are off (no accounts, D60) every binding is therefore
    /// treated as a software key. <c>PREGUNTA ABIERTA</c> 3 of the note.
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> on iOS, App Attest proves the integrity of the app and of its own key, not where the P-256 key of the punches lives, so a verified
    /// App Attest is not a proof of <see cref="DeviceKeyStorage.SecureEnclave"/>: 11c passes null for iOS until an ADR approves an equivalent proof.
    /// </para>
    /// </remarks>
    public static DeviceKeyStorage Trusted(DevicePlatform platform, DeviceKeyStorage declared, DeviceKeyStorage? proven)
    {
        if (!Fits(platform, declared) || (proven is { } attested && !Fits(platform, attested)))
        {
            throw new ArgumentException("The key storage does not fit the platform of the device.", nameof(declared));
        }

        return proven is not { } p ? DeviceKeyStorage.Software : Strength(p) < Strength(declared) ? p : declared;
    }

    /// <summary>
    /// How long a punch captured offline on this device may take to arrive before <c>OfflineDelayExceeded</c> (RN-008): the value of
    /// <c>Verification.offline_max_window_hours</c> for a hardware key, and 24 h (or less, when the company chose less) for a software key.
    /// </summary>
    /// <param name="trusted">The storage the server trusts (<see cref="Trusted"/>).</param>
    /// <param name="offlineMaxWindowHours">The value of <c>Verification.offline_max_window_hours</c> for the worker (72 by default; 1 to 168, D25).</param>
    /// <remarks>
    /// <c>SUPUESTO:</c> the software window never exceeds the window of the company: a key without hardware is never trusted for longer than one with it.
    /// Past the window the punch is accepted "en revisión", never discarded (05 §6.6, D18).
    /// </remarks>
    public static Duration OfflineWindow(DeviceKeyStorage trusted, int offlineMaxWindowHours)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(offlineMaxWindowHours, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offlineMaxWindowHours, MaxOfflineWindowHours);
        var window = Duration.FromHours(offlineMaxWindowHours);
        return trusted == DeviceKeyStorage.Software && SoftwareKeyOfflineWindow < window ? SoftwareKeyOfflineWindow : window;
    }

    private static int Strength(DeviceKeyStorage storage) => storage switch
    {
        DeviceKeyStorage.StrongBox => 2,
        DeviceKeyStorage.TEE or DeviceKeyStorage.SecureEnclave => 1,
        _ => 0,
    };
}
