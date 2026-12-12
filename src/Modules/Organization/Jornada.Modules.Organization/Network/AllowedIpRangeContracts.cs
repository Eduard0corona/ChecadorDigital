namespace Jornada.Modules.Organization.Network;

/// <summary>An allowed range of a web punch as the administrator writes it (RF-VER-009, 05 §7.6, 06 ENT-AllowedIpRange).</summary>
/// <param name="Cidr">
/// The network in CIDR notation, IPv4 (<c>201.150.10.0/24</c>, from /8) or IPv6 (<c>2001:db8:10::/48</c>, from /16), with no bits after its prefix. It is
/// kept and answered in its canonical text.
/// </param>
/// <param name="Label">What the network is, for people (<c>Oficina piso 3</c>), 1 to 100 characters.</param>
/// <param name="ScopeType"><c>Tenant</c> (the whole organization) or <c>WorkSite</c> (the workers of one work site on the day).</param>
/// <param name="ScopeId">The active work site for <c>WorkSite</c>; absent for <c>Tenant</c>.</param>
/// <param name="ValidFrom">The first day it counts, ISO (<c>yyyy-MM-dd</c>).</param>
/// <param name="ValidTo">The first day it no longer counts, ISO, after <paramref name="ValidFrom"/>; absent while it has no end.</param>
internal sealed record AllowedIpRangeDraft(string? Cidr, string? Label, string? ScopeType, Guid? ScopeId, string? ValidFrom, string? ValidTo = null);

/// <summary>An allowed range of a web punch.</summary>
/// <param name="Id">The range: a web punch that matched it keeps this id (06 ENT-Punch <c>AllowedIpRangeId</c>).</param>
/// <param name="ScopeType"><c>Tenant</c> or <c>WorkSite</c>.</param>
/// <param name="ScopeId">The work site; null for <c>Tenant</c>.</param>
/// <param name="Cidr">The network, in its canonical text.</param>
/// <param name="Family">4 or 6.</param>
/// <param name="Label">What the network is.</param>
/// <param name="ValidFrom">The first day it counts.</param>
/// <param name="ValidTo">The first day it no longer counts, or null.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
/// <param name="Etag">Its version, for the <c>If-Match</c> of its deactivation.</param>
internal sealed record AllowedIpRangeView(
    Guid Id, string ScopeType, Guid? ScopeId, string Cidr, int Family, string Label, string ValidFrom, string? ValidTo, string Status, string Etag);

/// <summary>A page of the allowed ranges, by label (07 §1.5).</summary>
/// <param name="Items">The ranges.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record AllowedIpRangePage(IReadOnlyList<AllowedIpRangeView> Items, string? NextCursor);
