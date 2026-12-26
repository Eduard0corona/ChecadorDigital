namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A row of <c>plat.TenantProvisioning</c> (BLK-F2-004 part 4h-2b-3a, resolution of the owner on <c>PA-F2-004-58</c>): the durable state of the
/// provisioning of one tenant (06 §9.3). The creation of the tenant writes it, pending, in its own transaction; the provisioning step, in the scope of the
/// tenant, marks it done in the transaction that writes <c>TenantCreatedV1</c> to the outbox. No personal data and no row-level security (06 §4.2): the
/// platform owns it, as <c>plat.Tenant</c>.
/// </summary>
internal sealed class TenantProvisioningRecord
{
    /// <summary>The tenant (<c>plat.Tenant.Id</c>).</summary>
    public Guid Id { get; set; }

    /// <summary>When the creation of the tenant asked for it.</summary>
    public DateTime RequestedAtUtc { get; set; }

    /// <summary>When the provisioning step wrote its event, or null while it is pending.</summary>
    public DateTime? CompletedAtUtc { get; set; }
}
