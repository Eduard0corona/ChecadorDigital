using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Devices;

/// <summary>A challenge of <c>POST /devices/challenges</c>, as the server keeps it.</summary>
/// <param name="ChallengeId">Its id (the <c>challengeId</c> of <c>POST /devices</c>).</param>
/// <param name="TenantId">The tenant of the session that asked for it.</param>
/// <param name="UserId">The user of the session that asked for it.</param>
/// <param name="IssuedAt">When it was issued.</param>
/// <param name="RedeemedAt">When a binding used it, or null.</param>
internal sealed record DeviceChallenge(Guid ChallengeId, Guid TenantId, Guid UserId, Instant IssuedAt, Instant? RedeemedAt);

/// <summary>Why a challenge cannot be used. 11c answers all of them with the same <c>ValidationFailed</c> (07: "reto vencido"), so none tells another user's from a missing one.</summary>
internal enum DeviceChallengeRefusal
{
    /// <summary>No such challenge, or it was issued to another tenant or user.</summary>
    NotIssuedToCaller,

    /// <summary>A binding already used it.</summary>
    AlreadyRedeemed,

    /// <summary>Outside its 5 minutes.</summary>
    Expired,
}

/// <summary>
/// The rules of the challenge of a binding (07 API-Devices: "Reto de un solo uso (5 min) para atestación"; SEC-015; 05 §6.1), pure: single use, five
/// minutes, bound to the tenant and the user that asked for it. The attestation of the binding (Key Attestation, App Attest) carries it, so an attestation
/// made for another binding, another user or another tenant does not verify (ADR-021 §11, proposed).
/// </summary>
internal static class DeviceChallenges
{
    /// <summary>How long a challenge can be used (07: 5 minutes).</summary>
    public static Duration Lifetime { get; } = Duration.FromMinutes(5);

    /// <summary>
    /// The random bytes of a challenge. <c>SUPUESTO:</c> 32 (256 bits): enough against guessing, below the 128 bytes Key Attestation accepts as
    /// <c>attestationChallenge</c>; 11b and 11c draw them with a cryptographic generator.
    /// </summary>
    public const int NonceBytes = 32;

    /// <summary>The first instant a challenge can no longer be used.</summary>
    public static Instant ExpiresAt(DeviceChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        return challenge.IssuedAt + Lifetime;
    }

    /// <summary>Why the caller cannot use the challenge now, in this order: whose it is, whether it was used, whether it is in time; null when it can.</summary>
    /// <param name="challenge">The challenge found by its id, or null when there is none.</param>
    /// <param name="tenantId">The tenant of the session that binds.</param>
    /// <param name="userId">The user of the session that binds.</param>
    /// <param name="now">The trusted instant of the server.</param>
    /// <remarks>
    /// <c>SUPUESTO:</c> it can be used from its issue up to, not including, <see cref="ExpiresAt"/>; an instant before its issue is outside its lifetime too.
    /// Redeeming it is the same write as the binding (11c), so two bindings never use one challenge.
    /// </remarks>
    public static DeviceChallengeRefusal? CanRedeem(DeviceChallenge? challenge, Guid tenantId, Guid userId, Instant now)
    {
        if (challenge is null || challenge.TenantId != tenantId || challenge.UserId != userId)
        {
            return DeviceChallengeRefusal.NotIssuedToCaller;
        }

        if (challenge.RedeemedAt is not null)
        {
            return DeviceChallengeRefusal.AlreadyRedeemed;
        }

        return now < challenge.IssuedAt || now >= ExpiresAt(challenge) ? DeviceChallengeRefusal.Expired : null;
    }
}
