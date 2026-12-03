namespace Jornada.Modules.Platform.Tenants;

/// <summary>A new tenant of the assisted onboarding (RF-PLT-001): the commercial name of the client and the IANA zone it uses by default.</summary>
/// <param name="DisplayName">The commercial name, 1 to 200 characters.</param>
/// <param name="DefaultTimeZone">A zone of Mexico; <c>America/Mexico_City</c> when absent (06 §10.1, <c>DF_Tenant_DefaultTimeZone</c>).</param>
internal sealed record TenantDraft(string? DisplayName, string? DefaultTimeZone);

/// <summary>A tenant as the platform sees it (06 ENT-Tenant): no data of its workers (SEC-028).</summary>
/// <param name="Id">The id, the <c>TenantId</c> of all its data.</param>
/// <param name="ShortCode">The short code in Crockford base32 that the rotating QR and the pairing of kiosks carry (ADR-006, 06 ENT-KioskPairingCode).</param>
/// <param name="DisplayName">The commercial name.</param>
/// <param name="Status">Its state (RF-PLT-005): <c>Trial</c>, <c>Active</c>, <c>Grace</c>, <c>Suspended</c>, <c>Cancelled</c>, <c>Offboarding</c> or <c>Purged</c>.</param>
/// <param name="DefaultTimeZone">Its default IANA zone.</param>
/// <param name="DataRegion">Where its data lives: <c>mexicocentral</c> (D12).</param>
/// <param name="KekKeyName">The name of its KEK in Key Vault (ADR-004), the key that the onboarding runbook creates.</param>
/// <param name="KekStatus">The state of its KEK: <c>Active</c>, <c>PendingDestruction</c> or <c>Destroyed</c>.</param>
/// <param name="TrialEndsAt">The end of its trial (RF-PLT-001), RFC 3339 UTC; null outside a trial.</param>
/// <param name="CreatedAt">When it was created, RFC 3339 UTC.</param>
internal sealed record TenantView(
    Guid Id, string ShortCode, string DisplayName, string Status, string DefaultTimeZone, string DataRegion, string KekKeyName, string KekStatus, string? TrialEndsAt,
    string CreatedAt);

/// <summary>A page of tenants, by commercial name (07 §1.5).</summary>
/// <param name="Items">The tenants.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record TenantPage(IReadOnlyList<TenantView> Items, string? NextCursor);
