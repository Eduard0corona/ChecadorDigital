namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>
/// The state of the selfie of a punch (06 <c>PunchEvidence.Status</c>, <c>vc(16)</c>, <c>CK_PunchEvidence_Status</c>). The names are the stored values. Its
/// moves and the answer to an upload come with the table and the <c>PUT</c> (part 23c, block note).
/// </summary>
internal enum EvidenceStatus
{
    /// <summary>The punch declared a photo (<c>selfieSha256</c>) and it has not arrived.</summary>
    AwaitingUpload,

    /// <summary>The photo arrived and is stored as received.</summary>
    Stored,

    /// <summary>A photo arrived that is not the signed one; the signed one may still arrive.</summary>
    HashMismatch,

    /// <summary>The photo arrived and is stored without its metadata (<c>EvidenceReencoded</c>).</summary>
    Reencoded,

    /// <summary>The retention ended: the blob and its key are gone (06 §5.4). Final.</summary>
    Deleted,
}
