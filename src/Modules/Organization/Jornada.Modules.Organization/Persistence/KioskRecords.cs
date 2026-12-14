using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.Kiosk</c> (06 ENT-Kiosk, RF-ADM-016, ADR-006; BLK-F1-024 part 24b): a tablet of a work site that shows the rotating QR. It is created
/// <c>Pending</c>, with its name, mode, short code and step; the pairing (part 24c) writes its public key, its secret <c>K_kiosk</c> and its OpenIddict
/// client all at once, and the revocation (part 24f) closes it. Its heartbeat lives apart, in <see cref="KioskStatus"/>, so that it never collides with
/// <see cref="RowVersion"/> (05 §7.4).
/// </summary>
internal sealed class Kiosk : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The work site it stands in, the only one its client may punch for (05 §7.4).</summary>
    public Guid WorkSiteId { get; set; }

    /// <summary>What the kiosk is, for people: "Entrada principal".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary><c>RotatingQr</c>, <c>PunchStation</c> or <c>Both</c>.</summary>
    public string Mode { get; set; } = string.Empty;

    /// <summary>Its short code, the <c>kioskShort</c> of its QR: 4 symbols of Crockford's base32, unique in the tenant.</summary>
    public string ShortCode { get; set; } = string.Empty;

    /// <summary>The ways it identifies a worker as a punch station, in their canonical order (<c>Pin,Card</c>); empty when it only shows the QR.</summary>
    public string IdentificationMethods { get; set; } = string.Empty;

    /// <summary>The public key of the kiosk as a JWK (ES256), from its pairing; null while <c>Pending</c>.</summary>
    public string? PublicKeyJwk { get; set; }

    /// <summary>The SHA-256 thumbprint of the key (RFC 7638); null while <c>Pending</c>.</summary>
    public byte[]? PublicKeyThumbprint { get; set; }

    /// <summary>Where its private key lives (<c>StrongBox</c>, <c>TEE</c>, <c>SecureEnclave</c>, <c>Software</c>); null while <c>Pending</c>.</summary>
    public string? KeyStorage { get; set; }

    /// <summary>Its secret <c>K_kiosk</c>, encrypted with the DEK of the tenant (<c>Kiosks.KioskSecrets</c>); null while <c>Pending</c>.</summary>
    public byte[]? QrSecretCipher { get; set; }

    /// <summary>The version of the secret, from 1, raised by each rotation; null while <c>Pending</c>.</summary>
    public int? QrSecretVersion { get; set; }

    /// <summary>When the secret in force was generated: the pairing or the last rotation; null while <c>Pending</c>.</summary>
    public DateTime? QrSecretRotatedAtUtc { get; set; }

    /// <summary>The step of its rotating QR, from 15 to 120 seconds.</summary>
    public short QrStepSeconds { get; set; }

    /// <summary>Its OpenIddict client, <c>kiosk:{Id}</c>; null while <c>Pending</c>.</summary>
    public string? OidcClientId { get; set; }

    /// <summary><c>Pending</c>, <c>Active</c> or <c>Revoked</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>When it was paired; null while <c>Pending</c>.</summary>
    public DateTime? PairedAtUtc { get; set; }

    /// <summary>When it was revoked; null until then.</summary>
    public DateTime? RevokedAtUtc { get; set; }

    /// <summary>Why it was revoked, when said.</summary>
    public string? RevokedReason { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.KioskStatus</c> (06 ENT-KioskStatus, RF-ADM-016 CA2): the last heartbeat of a kiosk, written in place every 60 s. One row per kiosk,
/// without <c>RowVersion</c> nor audit columns on purpose: a heartbeat never waits for nor breaks the <c>If-Match</c> of the configuration of the kiosk
/// (05 §7.4), and the last one wins.
/// </summary>
internal sealed class KioskStatus : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The kiosk.</summary>
    public Guid KioskId { get; set; }

    /// <summary>When the server received its last heartbeat.</summary>
    public DateTime LastHeartbeatAtUtc { get; set; }

    /// <summary>The punches waiting in its queue to be sent.</summary>
    public int QueueLength { get; set; }

    /// <summary>The charge of its battery, in percent, when the tablet tells it.</summary>
    public byte? BatteryPct { get; set; }

    /// <summary>The version of its app.</summary>
    public string AppVersion { get; set; } = string.Empty;

    /// <summary>Whether the tablet runs in dedicated (kiosk) mode.</summary>
    public bool DedicatedMode { get; set; }

    /// <summary>When it last emptied its queue, if ever.</summary>
    public DateTime? LastSyncAtUtc { get; set; }
}

/// <summary>
/// A row of <c>org.KioskPairingCode</c> (06 ENT-KioskPairingCode, RF-ADM-016 CA1, SEC-018): a code that pairs a kiosk, of one use and 10 minutes. Only its
/// keyed hash is kept, never the code; its redemption (part 24c) writes <see cref="UsedAtUtc"/> once, and the retention removes it 7 days after it can no
/// longer be redeemed (R-OPS).
/// </summary>
internal sealed class KioskPairingCode : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The kiosk it pairs.</summary>
    public Guid KioskId { get; set; }

    /// <summary>The keyed hash of the code (32 bytes); the code itself is shown once and never stored.</summary>
    public byte[] CodeHash { get; set; } = [];

    /// <summary>When it can no longer be redeemed: at most 10 minutes after it was created.</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>When it was redeemed; null while it was not.</summary>
    public DateTime? UsedAtUtc { get; set; }

    /// <summary>Who asked for it.</summary>
    public UserId CreatedByUserId { get; set; }

    /// <summary>When it was created, against which the database holds its 10 minutes.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
