using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Devices;

/// <summary>How a change of device is approved (RF-VER-013: "según la política se aprueba en automático … o requiere aprobación de RH").</summary>
internal enum DeviceChangeApproval
{
    /// <summary>The new device is active at once, with <c>NewDevice</c> on its punches for 24 h.</summary>
    Automatic,

    /// <summary>The new device is active (so no punch is lost, D18) but waits for HR; until then its punches carry <c>NewDevice</c>.</summary>
    HrApproval,
}

/// <summary>Why a binding is refused (07 API-Devices).</summary>
internal enum DeviceBindingRefusal
{
    /// <summary><c>replaceDeviceId</c> is not an active device of the worker (11c answers <c>ValidationFailed</c>).</summary>
    ReplacedDeviceNotActive,

    /// <summary>The worker is at the limit and did not say which device the new one replaces (07 <c>409 DeviceLimitReached</c>).</summary>
    DeviceLimitReached,

    /// <summary>The session carries no fresh OTP (07: the change "exige … reautenticación con OTP"; SEC-022).</summary>
    ReauthenticationRequired,
}

/// <summary>The device policy of a company for a worker.</summary>
/// <param name="ActiveDeviceLimit">How many devices may be active at once (RF-VER-013: 1 by default); at least 1.</param>
/// <param name="ChangeApproval">How a change of device is approved.</param>
/// <remarks>
/// <c>SUPUESTO:</c> 03 §12.3 has no key for either value (<c>PREGUNTA ABIERTA</c> 1 of the note), so the core takes them as arguments and the defaults
/// stay here until the catalog of Organization names them. The default approval is <see cref="DeviceChangeApproval.HrApproval"/>, the conservative one:
/// a person confirms that the factor changed, and the worker keeps registering, "en revisión" (09 UX-006).
/// </remarks>
internal sealed record DeviceBindingPolicy(int ActiveDeviceLimit, DeviceChangeApproval ChangeApproval)
{
    /// <summary>RF-VER-013: one active device by default.</summary>
    public const int DefaultActiveDeviceLimit = 1;

    /// <summary>The conservative default (see the remarks of the type).</summary>
    public const DeviceChangeApproval DefaultChangeApproval = DeviceChangeApproval.HrApproval;

    /// <summary>The defaults: one device, a change approved by HR.</summary>
    public static DeviceBindingPolicy Default { get; } = new(DefaultActiveDeviceLimit, DefaultChangeApproval);
}

/// <summary>A device the worker has or had, as <c>time.EmployeeDevice</c> keeps it.</summary>
/// <param name="DeviceId">Its id.</param>
/// <param name="Status">Its status.</param>
internal sealed record ExistingDevice(Guid DeviceId, DeviceStatus Status);

/// <summary>What a binding does, or why it is refused.</summary>
/// <param name="Refusal">Why it is refused; null when it binds.</param>
/// <param name="ReplacedDeviceId">The device that becomes <c>Replaced</c> (<see cref="DeviceRevokedReason.Replaced"/>), if any.</param>
/// <param name="IsChange">The worker has or had another device: the new one is a change (<c>NewDevice</c>), not the first binding of the activation.</param>
/// <param name="RequiresHrApproval">The change needs the approval of HR: it starts pending, apart from the status of the key, which is <c>Active</c>.</param>
internal sealed record DeviceBindingDecision(DeviceBindingRefusal? Refusal, Guid? ReplacedDeviceId, bool IsChange, bool RequiresHrApproval)
{
    /// <summary>Whether the device is bound.</summary>
    public bool Binds => Refusal is null;

    /// <summary>A refusal.</summary>
    public static DeviceBindingDecision Refuse(DeviceBindingRefusal refusal) => new(refusal, null, false, false);
}

/// <summary>What the server knows of a bound device when a punch captured on it arrives.</summary>
/// <param name="TrustedKeyStorage">The storage the server trusts (<see cref="DeviceAttestation.Trusted"/>).</param>
/// <param name="AttestationResult">The verdict of its binding.</param>
/// <param name="BoundAt">When it was bound (06 <c>BoundAtUtc</c>).</param>
/// <param name="IsChange">Its binding was a change of device.</param>
/// <param name="RequiresHrApproval">Its change needed the approval of HR.</param>
/// <param name="HrDecidedAt">When HR approved or rejected the change; null while it is pending, and always null when it needed no approval.</param>
internal sealed record BoundDeviceFacts(
    DeviceKeyStorage TrustedKeyStorage,
    AttestationResult AttestationResult,
    Instant BoundAt,
    bool IsChange,
    bool RequiresHrApproval,
    Instant? HrDecidedAt);

/// <summary>
/// The decision of a binding (RF-VER-013, SEC-022; 07 <c>POST /devices</c>) and the signals a bound device adds to its punches (06 §3.6.1), pure.
/// </summary>
internal static class DeviceBinding
{
    /// <summary>How long the punches of a new device carry <c>NewDevice</c> after an automatic change (06 §3.6.1 "Medium (24 h)", RF-VER-013).</summary>
    public static Duration NewDeviceWindow { get; } = Duration.FromHours(24);

    /// <summary>Decides a binding, in this order: the replaced device, the limit, the OTP.</summary>
    /// <param name="policy">The device policy for the worker.</param>
    /// <param name="devices">Every device the worker has or had, in any status.</param>
    /// <param name="replaceDeviceId">The <c>replaceDeviceId</c> of the request.</param>
    /// <param name="otpVerified">The session carries a fresh OTP (activation or reauthentication).</param>
    /// <remarks>
    /// <para>
    /// The limit counts active devices. The client learns that it is at the limit (<c>DeviceLimitReached</c>) before asking for the OTP, so it can show
    /// the variant "cambio de dispositivo" of UX-006 first.
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> every binding needs a fresh OTP, the first one too: 05 §8.4 uses the SMS "solo para activar o cambiar de dispositivo", and the
    /// activation already asks for it. A lowered limit revokes nobody, but a binding must leave the worker within it. A worker below the limit may still
    /// replace a device of their own. Any device the worker had before, in any status, makes the binding a change (<c>NewDevice</c> and, with
    /// <see cref="DeviceChangeApproval.HrApproval"/>, HR); only the first binding is not one.
    /// </para>
    /// </remarks>
    public static DeviceBindingDecision Decide(DeviceBindingPolicy policy, IReadOnlyCollection<ExistingDevice> devices, Guid? replaceDeviceId, bool otpVerified)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.ActiveDeviceLimit, 1);
        if (devices.Select(static device => device.DeviceId).Distinct().Count() != devices.Count)
        {
            throw new ArgumentException("A device is listed once.", nameof(devices));
        }

        var active = devices.Count(static device => device.Status == DeviceStatus.Active);
        if (replaceDeviceId is { } replaced && !devices.Any(device => device.DeviceId == replaced && device.Status == DeviceStatus.Active))
        {
            return DeviceBindingDecision.Refuse(DeviceBindingRefusal.ReplacedDeviceNotActive);
        }

        if (active - (replaceDeviceId is null ? 0 : 1) + 1 > policy.ActiveDeviceLimit)
        {
            return DeviceBindingDecision.Refuse(DeviceBindingRefusal.DeviceLimitReached);
        }

        if (!otpVerified)
        {
            return DeviceBindingDecision.Refuse(DeviceBindingRefusal.ReauthenticationRequired);
        }

        var isChange = devices.Count > 0;
        return new(null, replaceDeviceId, isChange, isChange && policy.ChangeApproval == DeviceChangeApproval.HrApproval);
    }

    /// <summary>
    /// The signals a bound device adds to a punch captured on it, in the order of 06 §3.6.1: <c>WeakKeyStorage</c> (software key), <c>DeviceIntegrityFailed</c>
    /// (failed attestation) and <c>NewDevice</c> (a change: for 24 h after the binding, and while the approval of HR was pending).
    /// </summary>
    /// <param name="device">What the server knows of the device.</param>
    /// <param name="trustedCapturedAt">The trusted instant of the capture (RN-007).</param>
    /// <exception cref="ArgumentException">A decision of HR on a change that needed none, or before the binding.</exception>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO:</c> the verdict of the binding is a fact of the device, not a cached verdict of each punch (SEC-015 "sin caché" is about the verdict of a
    /// request), so a device whose attestation failed adds <c>DeviceIntegrityFailed</c> to every punch. <c>Partial</c> and <c>NotAvailable</c> add nothing:
    /// a missing verdict is not evidence of tampering (D60) (<c>PREGUNTA ABIERTA</c> 4 of the note).
    /// </para>
    /// <para>
    /// The pending approval is judged by the instant of the capture, not by the state when the punch arrives: a capture inside
    /// <c>[BoundAt, HrDecidedAt)</c> keeps <c>NewDevice</c> even when it syncs after HR approved, so a punch made offline on a device not yet approved
    /// never skips review. An approval does not remove the signal from punches already captured, and a rejection ends the interval too (the device is then
    /// revoked, <see cref="DeviceStatusMachine.AtCapture"/>). The 24 h after the binding are a separate window. Both are half-open and start at the binding: a
    /// capture before it is not "a new device", it is <see cref="DeviceAtCapture.BeforeBinding"/>, which BLK-F1-013 judges apart.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<RiskSignal> Signals(BoundDeviceFacts device, Instant trustedCapturedAt)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.HrDecidedAt is { } decision && (!device.RequiresHrApproval || decision < device.BoundAt))
        {
            throw new ArgumentException("HR decides only a change that needed its approval, and not before the binding.", nameof(device));
        }

        var signals = new List<RiskSignal>();
        if (device.TrustedKeyStorage == DeviceKeyStorage.Software)
        {
            signals.Add(RiskSignals.Of(RiskSignalCode.WeakKeyStorage));
        }

        if (device.AttestationResult == AttestationResult.Failed)
        {
            signals.Add(RiskSignals.Of(RiskSignalCode.DeviceIntegrityFailed));
        }

        var withinFirstDay = trustedCapturedAt < device.BoundAt + NewDeviceWindow;
        var whileApprovalPending = device.RequiresHrApproval && (device.HrDecidedAt is not { } decidedAt || trustedCapturedAt < decidedAt);
        if (device.IsChange && trustedCapturedAt >= device.BoundAt && (withinFirstDay || whileApprovalPending))
        {
            signals.Add(RiskSignals.Of(RiskSignalCode.NewDevice));
        }

        return signals;
    }
}
