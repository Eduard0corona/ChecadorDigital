namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A publishable version of the regulatory catalogue (06 ENT-RegulatoryParameterSet, RF-PLT-008, RN-222, RN-243): its parameters only take effect
/// once it is <c>Published</c>, after two approvals by different people (the workflow arrives with BLK-F1-001 part 1b).
/// </summary>
internal sealed class RegulatoryParameterSetRecord
{
    /// <summary>The id.</summary>
    public Guid Id { get; set; }

    /// <summary>The unique code (<c>LFT-2026-05</c>, <c>STPS-2027-01</c>); the seeds are identified by it (06 §9.1).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>What the set is.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Where it comes from (DOF, article).</summary>
    public string SourceRef { get; set; } = string.Empty;

    /// <summary><c>Draft</c>, <c>PendingSecondApproval</c>, <c>Published</c> or <c>Withdrawn</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Who created the version, never one of its approvers (UX-121: "quien edita no puede aprobar"). Null only in the sets of the seeds of the
    /// normative package (db/seed/plat), approved in the review of their PR; every other set has one (the workflow trigger of 060_platform.sql).
    /// </summary>
    public Guid? CreatedByUserId { get; set; }

    /// <summary>The first approver.</summary>
    public Guid? FirstApprovedByUserId { get; set; }

    /// <summary>The second approver, never the first one.</summary>
    public Guid? SecondApprovedByUserId { get; set; }

    /// <summary>When it was published (UTC).</summary>
    public DateTime? PublishedAtUtc { get; set; }

    /// <summary>The optimistic concurrency token.</summary>
    public byte[] RowVersion { get; set; } = [];
}
