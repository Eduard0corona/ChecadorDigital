using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.AllowedIpRange</c> (06 ENT-AllowedIpRange, RF-VER-009, 05 §7.6): a network from which a web punch of the organization or of one work site
/// counts as coming from the office. It is not edited: a change is a new range and the old one deactivated (07 <c>/allowed-ip-ranges</c> has no
/// <c>PUT</c>), so the range a punch matched keeps its text.
/// </summary>
internal sealed class AllowedIpRange : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary><c>Tenant</c> or <c>WorkSite</c>.</summary>
    public string ScopeType { get; set; } = string.Empty;

    /// <summary>The work site; null for <c>Tenant</c>.</summary>
    public Guid? ScopeId { get; set; }

    /// <summary>The network in its canonical text (<c>IpRange.Cidr</c>).</summary>
    public string Cidr { get; set; } = string.Empty;

    /// <summary>4 or 6.</summary>
    public byte Family { get; set; }

    /// <summary>The first address, 4 or 16 bytes in network order.</summary>
    public byte[] RangeStart { get; set; } = [];

    /// <summary>The last address, of the same length.</summary>
    public byte[] RangeEnd { get; set; } = [];

    /// <summary>What the network is, for people: "Oficina piso 3".</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The first day it counts.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day it no longer counts (06 §1.4: <c>[ValidFrom, ValidTo)</c>), or null.</summary>
    public DateOnly? ValidTo { get; set; }

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
