using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchNetwork</c> (06 ENT-PunchNetwork, 05 §7.6): the address and the <i>user-agent</i> of a web punch (RF-MAR-016 CA1), one per punch,
/// apart from it so the retention can delete them after a year (R-IP, 06 §8) while the punch keeps its <c>IpCommitment</c>. Suppressible (06 §5.1): the
/// application only inserts it; only <c>jornada_retention_role</c> deletes it. The commitment is <c>HMAC-SHA256(IpSalt, UTF-8(address))</c> (05 §5.3,
/// ADR-004), so while the address and its salt exist they prove the one of the punch, and once deleted the commitment stays irreversible.
/// </summary>
internal sealed class PunchNetwork : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The punch, 1:1.</summary>
    public Guid PunchId { get; set; }

    /// <summary>When the server received the punch (its <c>ReceivedAtUtc</c>): the order of the table and of its retention.</summary>
    public DateTime CapturedAtUtc { get; set; }

    /// <summary>The address of the client in clear (05 §7.6): 4 bytes for IPv4, 16 for IPv6, in network order. Personal data.</summary>
    public byte[] IpAddress { get; set; } = [];

    /// <summary>The random salt of the commitment, 32 bytes.</summary>
    public byte[] IpSalt { get; set; } = [];

    /// <summary>The <c>User-Agent</c> of the browser, up to 256 characters; empty when it sent none.</summary>
    public string UserAgent { get; set; } = string.Empty;

    /// <summary>
    /// Whether the address is of a cloud, hosting, VPN or relay provider (F12, signal <c>AnonymizerIp</c>), from the local base of BLK-F1-007 part 7d
    /// (<c>IAnonymizerNetworks</c>), whether or not the rule asked for <c>WebIp</c>.
    /// </summary>
    public bool IsAnonymizer { get; set; }

    /// <summary>When the retention deletes it by default (R-IP, one year); the job reads its period from <c>compl.RetentionPolicy</c> (06 §8).</summary>
    public DateTime RetainUntilUtc { get; set; }
}
