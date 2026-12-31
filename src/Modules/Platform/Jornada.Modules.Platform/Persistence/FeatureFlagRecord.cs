namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A row of <c>plat.FeatureFlag</c> (06 ENT-FeatureFlag; the table is of BLK-F3-007, brought forward without its API by BLK-F2-004 part 4i-3b-1, decision
/// of the owner of 31 December 2026, option (a)): a flag by plan, tenant or ring (05 §18.5). No row of a tenant's data and no row-level security (06 §4.2):
/// the platform owns it. Nothing in the code writes it; today only <see cref="Features.ApprovalsCutover"/> reads the global row of the cutover of 19h to 4i.
/// </summary>
internal sealed class FeatureFlagRecord
{
    /// <summary>The row.</summary>
    public Guid Id { get; set; }

    /// <summary>The key of the flag (<c>Approvals.v2_cutover_completed</c>).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Where it applies: <c>Global</c>, <c>Ring</c>, <c>Plan</c> or <c>Tenant</c>.</summary>
    public string ScopeType { get; set; } = string.Empty;

    /// <summary>The ring, plan or tenant it applies to; null for <c>Global</c>.</summary>
    public string? ScopeId { get; set; }

    /// <summary>Whether it is on.</summary>
    public bool Enabled { get; set; }

    /// <summary>Its value, a JSON value; null without one.</summary>
    public string? ValueJson { get; set; }

    /// <summary>When it last changed.</summary>
    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>The version of the row.</summary>
    public byte[] RowVersion { get; set; } = [];
}
