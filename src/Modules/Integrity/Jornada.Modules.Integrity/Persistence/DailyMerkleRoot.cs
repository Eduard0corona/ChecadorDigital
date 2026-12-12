using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Persistence;

/// <summary>
/// The RFC 6962 root of the leaves of an employer on a UTC day (06 ENT-DailyMerkleRoot, 05 §5.6), one of the <c>employers</c> of the
/// <see cref="DailyAnchor"/> of that day. Append-only: written with its anchor, never changed (<c>db/security/table-classes.json</c>).
/// </summary>
internal sealed class DailyMerkleRoot : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public DateOnly AnchorDate { get; set; }

    public Guid EmployerId { get; set; }

    /// <summary>The <c>leafCount</c> of the employer in the document: its workers with entries that day.</summary>
    public int LeafCount { get; set; }

    /// <summary>The <c>root</c> of the employer in the document.</summary>
    public byte[] MerkleRoot { get; set; } = [];

    /// <summary><c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/leaves/{employerId}.jsonl.gz</c> (05 §5.6); its check constraint ties it to the row.</summary>
    public string LeavesBlobPath { get; set; } = "";

    /// <summary>The SHA-256 of the leaves file before compression (<c>jornada-anchor/v1</c>).</summary>
    public byte[] LeavesSha256 { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }
}
