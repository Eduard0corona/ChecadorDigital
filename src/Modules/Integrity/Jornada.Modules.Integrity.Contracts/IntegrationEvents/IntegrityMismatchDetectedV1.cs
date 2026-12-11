using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Integrity.Contracts.IntegrationEvents;

/// <summary>
/// <c>VerifyIntegrityJob</c> found something that the ledger, its index and the WORM account do not agree on (07 §5.2, 05 §5.7, RNF-026; BLK-F1-015 part 15e):
/// the alert P1 of the platform and AL-22 for the <c>TenantAdmin</c> (04 §9). One event per finding, with the worker and the <c>seq</c> of the first break
/// when there is one (07 §5.2: <c>employeeId</c>, <c>seq</c>); never a hash nor the content of an entry: the consumer reads what it needs.
/// </summary>
/// <param name="Kind">What does not agree.</param>
/// <param name="AnchorDate">The UTC day of the anchor where it was found: the day verified, or the day whose anchored head an entry no longer links to.</param>
/// <param name="EmployeeId">The worker whose chain breaks, or null when the finding is of the anchor itself.</param>
/// <param name="Seq">The <c>seq</c> of the first entry that breaks the chain of <paramref name="EmployeeId"/>, or null.</param>
public sealed record IntegrityMismatchDetectedV1(IntegrityMismatchKind Kind, LocalDate AnchorDate, EmployeeId? EmployeeId, long? Seq);

/// <summary>What a finding of <see cref="IntegrityMismatchDetectedV1"/> is. The numbers are the wire format of the event: none is renumbered.</summary>
public enum IntegrityMismatchKind
{
    /// <summary>
    /// The chain of a worker breaks in the entries of the day: a <c>seq</c> skipped, a <c>PrevHash</c> or an <c>EntryHash</c> that does not recompute, bytes that
    /// are not a canonical entry of that chain, or columns that do not say what the bytes say (SEC-006).
    /// </summary>
    Chain = 1,

    /// <summary>
    /// The first entry of the day of a worker no longer links to the head anchored in WORM for that worker (05 §5.7): the entry before it is not the leaf of
    /// the anchor of its day, so the history before the day was rewritten.
    /// </summary>
    AnchoredHead = 2,

    /// <summary>
    /// The anchor of the day in <c>integ.DailyAnchor</c> and <c>integ.DailyMerkleRoot</c> is not the document in WORM (05 §5.7, SQL vs WORM): the blob is missing
    /// or has another hash, or the document does not say what the rows say, or it does not chain to the anchor of the day before.
    /// </summary>
    Anchor = 3,

    /// <summary>
    /// The leaves that <c>integ.LedgerEntry</c> gives for the day are not the ones anchored in WORM (SEC-007, TST-042): an entry was inserted, removed or
    /// rewritten after the anchor. The worker is the first whose leaf differs, when the leaves file tells it.
    /// </summary>
    LedgerRoot = 4,
}
