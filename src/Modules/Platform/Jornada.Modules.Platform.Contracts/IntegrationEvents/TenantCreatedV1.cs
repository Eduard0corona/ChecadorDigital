using Jornada.SharedKernel;

namespace Jornada.Modules.Platform.Contracts.IntegrationEvents;

/// <summary>
/// A tenant was created and its provisioning step ran in its own scope (06 §9.3, «Semillas por tenant»: the provisioning runs "en el alcance del tenant
/// nuevo"; BLK-F2-004 part 4h-2b-3a, resolution of the owner on <c>PA-F2-004-58</c>, option (b)). Platform writes it in the outbox in the same transaction
/// that marks the step done (<c>plat.TenantProvisioning</c>), in the scope of the new tenant, so its envelope carries that tenant; each module seeds what
/// is its own in its consumer (Requests: the default routes of approval, 06 ENT-ApprovalRoute «Rutas iniciales»).
/// </summary>
/// <remarks>
/// Only the id (PRV-002, rule 7 of 05 §3.4): the consumer reads whatever else it needs (the date of creation and the zone, <c>ITenantTimeZones</c>). The
/// commit of the event says that the seeds were asked for, not that they finished. A consumer checks that <paramref name="TenantId"/> is the tenant of the
/// envelope and writes nothing otherwise.
/// </remarks>
/// <param name="TenantId">The new tenant: the same as the tenant of the envelope.</param>
public sealed record TenantCreatedV1(TenantId TenantId);
