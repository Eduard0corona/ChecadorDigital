using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Devices;

/// <summary>The status of a device of a worker (06 ENT-EmployeeDevice <c>Status</c>).</summary>
internal enum DeviceStatus
{
    /// <summary>Bound: its key verifies the punches of the worker.</summary>
    Active,

    /// <summary>Unlinked by the worker, by HR or at the end of the employment.</summary>
    Revoked,

    /// <summary>Another device of the worker took its place.</summary>
    Replaced,
}

/// <summary>Why a device stopped being active (06 ENT-EmployeeDevice <c>RevokedReason</c>).</summary>
internal enum DeviceRevokedReason
{
    /// <summary>A new binding replaced it (<c>replaceDeviceId</c> of <c>POST /devices</c>).</summary>
    Replaced,

    /// <summary>Lost or stolen.</summary>
    Lost,

    /// <summary>HR or an administrator revoked it for another reason.</summary>
    AdminRevoked,

    /// <summary>The employment of the worker ended.</summary>
    Termination,
}

/// <summary>Who ends the life of a device.</summary>
internal enum DeviceRevoker
{
    /// <summary>The worker who owns it (<c>POST /me/devices/{deviceId}/revoke</c>).</summary>
    Worker,

    /// <summary>HR or an administrator in scope (<c>POST /employees/{employeeId}/devices/{deviceId}/revoke</c>, SEC-018).</summary>
    HumanResources,

    /// <summary>The system: a new binding, or the end of the employment.</summary>
    System,
}

/// <summary>Why the worker cannot unlink their own device now.</summary>
internal enum SelfRevokeRefusal
{
    /// <summary>The device is not active.</summary>
    NotActive,

    /// <summary>The app declared punches it has not sent yet (06 <c>PendingQueueCount</c>; RF-MAR-006 CA3: pending punches are never lost unsent).</summary>
    PendingPunches,
}

/// <summary>Where a device stood when a punch was captured on it (05 §7.1 step 1; SEC-018; RF-VER-013 CA2).</summary>
internal enum DeviceAtCapture
{
    /// <summary>Active: nothing to add.</summary>
    Active,

    /// <summary>Revoked or replaced after the capture: the punch is accepted with <c>DeviceRevokedAfterCapture</c>.</summary>
    RevokedAfterCapture,

    /// <summary>Revoked or replaced at or before the capture: a <c>PunchAttempt</c> with <c>DeviceRevokedBeforeCapture</c>, never a punch.</summary>
    RevokedBeforeCapture,

    /// <summary>
    /// The capture is before the binding: the key was not bound to the worker yet. A genuine signature proves possession of the key, not that it was
    /// authorized then. The core does not decide the outcome (<c>PREGUNTA ABIERTA</c> 10 of the note): BLK-F1-013 tells a capture the server proves was
    /// outside the binding from one whose estimated instant alone is before it (RN-007), and never ignores the punch (D18).
    /// </summary>
    BeforeBinding,
}

/// <summary>One transition of a device: from a status, for a reason, to another status.</summary>
/// <param name="From">The status in force.</param>
/// <param name="Reason">The reason.</param>
/// <param name="To">The status it leaves.</param>
internal sealed record DeviceTransition(DeviceStatus From, DeviceRevokedReason Reason, DeviceStatus To);

/// <summary>
/// The machine of the status of a device of a worker (06 ENT-EmployeeDevice: "Mutable solo en estado"), pure: <c>Active</c> → <c>Replaced</c> or
/// <c>Revoked</c>, both terminal. A device is never bound again: a new installation enrolls as a new device (ADR-021 §14, proposed).
/// </summary>
internal static class DeviceStatusMachine
{
    /// <summary>The transitions, one per reason of 06.</summary>
    public static IReadOnlyList<DeviceTransition> Transitions { get; } =
    [
        new(DeviceStatus.Active, DeviceRevokedReason.Replaced, DeviceStatus.Replaced),
        new(DeviceStatus.Active, DeviceRevokedReason.Lost, DeviceStatus.Revoked),
        new(DeviceStatus.Active, DeviceRevokedReason.AdminRevoked, DeviceStatus.Revoked),
        new(DeviceStatus.Active, DeviceRevokedReason.Termination, DeviceStatus.Revoked),
    ];

    /// <summary>The status a device leaves for <paramref name="reason"/>; null when there is no such transition from <paramref name="from"/>.</summary>
    public static DeviceStatus? Next(DeviceStatus from, DeviceRevokedReason reason) =>
        Transitions.Where(transition => transition.From == from && transition.Reason == reason).Select(static transition => (DeviceStatus?)transition.To)
            .SingleOrDefault();

    /// <summary>Whether <paramref name="actor"/> may end a device for <paramref name="reason"/>.</summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> the worker unlinks their own device as <c>Lost</c>, the only reason of 06 that is theirs (<c>PREGUNTA ABIERTA</c> 5 of the note);
    /// HR gives <c>Lost</c> (loss, theft, 07) or <c>AdminRevoked</c>; the system gives <c>Replaced</c> with a new binding and <c>Termination</c> at the end
    /// of the employment.
    /// </remarks>
    public static bool MayGive(DeviceRevoker actor, DeviceRevokedReason reason) => actor switch
    {
        DeviceRevoker.Worker => reason == DeviceRevokedReason.Lost,
        DeviceRevoker.HumanResources => reason is DeviceRevokedReason.Lost or DeviceRevokedReason.AdminRevoked,
        DeviceRevoker.System => reason is DeviceRevokedReason.Replaced or DeviceRevokedReason.Termination,
        _ => false,
    };

    /// <summary>Why the worker cannot unlink their own device now, or null when they can (07 <c>POST /me/devices/{deviceId}/revoke</c>).</summary>
    /// <param name="status">The status of the device.</param>
    /// <param name="declaredPendingPunches">The punches the app says it has not sent (06 <c>PendingQueueCount</c>).</param>
    public static SelfRevokeRefusal? SelfRevoke(DeviceStatus status, int declaredPendingPunches)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(declaredPendingPunches);
        if (status != DeviceStatus.Active)
        {
            return SelfRevokeRefusal.NotActive;
        }

        return declaredPendingPunches > 0 ? SelfRevokeRefusal.PendingPunches : null;
    }

    /// <summary>Where a device stood when a punch was captured on it: the binding holds over <c>[BoundAtUtc, RevokedAtUtc)</c>, open while it is active.</summary>
    /// <param name="status">The status of the device now.</param>
    /// <param name="boundAt">When it was bound (06 <c>BoundAtUtc</c>).</param>
    /// <param name="revokedAt">When it stopped being active (06 <c>RevokedAtUtc</c>); required unless it is active.</param>
    /// <param name="trustedCapturedAt">The trusted instant of the capture (RN-007).</param>
    /// <exception cref="ArgumentException">A device that is not active without the instant it stopped being active, or one that stopped before it was bound.</exception>
    /// <remarks>
    /// <c>SUPUESTO:</c> a capture at the very instant of the revocation is after it (the key was no longer valid). A replaced device counts as revoked
    /// (07 §4.6 "revocado o reemplazado"). The reason does not change the answer: unlike a compromised kiosk (same section), 07 does not exclude a lost phone
    /// (<c>PREGUNTA ABIERTA</c> 6 of the note); its punches go to review anyway, because the signal is <c>Medium</c>.
    /// </remarks>
    public static DeviceAtCapture AtCapture(DeviceStatus status, Instant boundAt, Instant? revokedAt, Instant trustedCapturedAt)
    {
        if (status != DeviceStatus.Active && revokedAt is null)
        {
            throw new ArgumentException("A device that is not active has the instant it stopped being active.", nameof(revokedAt));
        }

        if (revokedAt is { } ended && ended < boundAt)
        {
            throw new ArgumentException("A device stops being active after it was bound.", nameof(revokedAt));
        }

        if (trustedCapturedAt < boundAt)
        {
            return DeviceAtCapture.BeforeBinding;
        }

        if (status == DeviceStatus.Active)
        {
            return DeviceAtCapture.Active;
        }

        return trustedCapturedAt < revokedAt!.Value ? DeviceAtCapture.RevokedAfterCapture : DeviceAtCapture.RevokedBeforeCapture;
    }
}
