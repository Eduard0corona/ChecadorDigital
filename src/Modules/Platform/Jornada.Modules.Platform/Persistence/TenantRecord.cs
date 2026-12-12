namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A row of <c>plat.Tenant</c> (06 ENT-Tenant, DDL of 06 §10.1): the organization of a client, the frontier of isolation and of billing (RF-PLT-001,
/// RF-PLT-005). Its id is the <c>TenantId</c> of the whole model. No personal data of workers, and no row-level security (06 §4.2): the platform owns it.
/// </summary>
internal sealed class TenantRecord
{
    public Guid Id { get; set; }

    public string ShortCode { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string DefaultTimeZone { get; set; } = string.Empty;

    public string DataRegion { get; set; } = string.Empty;

    public string KekKeyName { get; set; } = string.Empty;

    public string KekStatus { get; set; } = string.Empty;

    public DateTime? TrialEndsAtUtc { get; set; }

    public DateTime? OffboardingStartedAtUtc { get; set; }

    public DateTime? PurgedAtUtc { get; set; }

    public string? DatabaseRef { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
