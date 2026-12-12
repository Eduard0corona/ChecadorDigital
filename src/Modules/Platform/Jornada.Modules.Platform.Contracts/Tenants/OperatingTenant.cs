using Jornada.SharedKernel;

namespace Jornada.Modules.Platform.Contracts.Tenants;

/// <summary>A tenant in operation with its default zone, for the jobs of the worker that run at an hour of the tenant (04 §2.7 step 6: 02:00).</summary>
/// <param name="Id">The tenant.</param>
/// <param name="DefaultTimeZone">Its default IANA zone (06 §10.1 <c>DefaultTimeZone</c>, a zone of Mexico; <c>America/Mexico_City</c> by default).</param>
public sealed record OperatingTenant(TenantId Id, string DefaultTimeZone);
