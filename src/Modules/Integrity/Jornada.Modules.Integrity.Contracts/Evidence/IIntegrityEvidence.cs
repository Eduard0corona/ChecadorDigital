using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Integrity.Contracts.Evidence;

/// <summary>
/// What Integrity owns of the evidence package of an authority export (05 §5.7, 04 REP-028, ADR-IMP-010; BLK-F1-030 part 30c): the part of the chain of
/// each worker that the package carries (<c>ledger/{employeeId}.jsonl</c> and the <c>ledger[].segments</c> of <c>jornada-manifest/v1</c>), the
/// <c>jornada-proof/v1</c> proof of each day it needs (<c>pruebas/{date}/{employeeId}.json</c>) and the <c>anchor.json</c> of each day of its range, read
/// from the WORM account (<c>anclajes/{date}.json</c>). Reporting builds the package with it (05 §3.4: "Reporting → Integrity (manifiestos)").
/// </summary>
/// <remarks>
/// <para>
/// The calls of one export: first <see cref="GetChainsAsync"/> for each page of the workers of its cut; then, with the chains it gave and in any order,
/// <see cref="ReadLedgerAsync"/> for each chain that has segments, <see cref="ReadProofsAsync"/> with every chain of the export and
/// <see cref="GetAnchorsAsync"/> with the same chains (the package of Reporting reads the proofs before the ledger: the leaf of the base day of a segment is
/// the hash its lines chain from, BLK-F1-030 part 30e). No call keeps state for the next one. Every call reads in the tenant of the scope (row-level
/// security), locks nothing and joins the <c>SNAPSHOT</c> read of the export when there is one. The same cut, days and referenced entries give the same
/// segments, the same bytes and the same order (TST-080).
/// </para>
/// <para>
/// Nothing is given that would not verify: an entry missing, a chain whose hashes do not link, a ledger that no longer gives the anchored roots or an
/// <c>anchor.json</c> in WORM that is not the one <c>integ.DailyAnchor</c> indexes is an <see cref="EvidenceIntegrityException"/>, never a package that a
/// verifier would reject. A wrong request (more workers than <see cref="MaxChains"/>, a worker twice, a referenced entry after the cut) is an
/// <see cref="ArgumentException"/>.
/// </para>
/// </remarks>
public interface IIntegrityEvidence
{
    /// <summary>The most chains <see cref="GetChainsAsync"/> plans at once: a page of the cut of the export (<see cref="IIntegrityLedger.MaxChainHeads"/>).</summary>
    public const int MaxChains = 200;

    /// <summary>
    /// The part of the chain of each worker that the package carries, as segments of whole UTC days up to its cut, and the days of each one with and
    /// without a proof. See <see cref="ChainEvidence"/> for the rules.
    /// </summary>
    /// <param name="days">The UTC days of the period of the export, with its margin.</param>
    /// <param name="chains">The chains, at most <see cref="MaxChains"/>, each worker once.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>One <see cref="ChainEvidence"/> per chain, ordered by the canonical text of the worker id (the order of the manifest).</returns>
    /// <exception cref="ArgumentException">More than <see cref="MaxChains"/> chains, a worker twice, a cut out of its form, a referenced <c>seq</c> below 1
    /// or after the cut, or <see cref="EvidenceDays.From"/> after <see cref="EvidenceDays.To"/>.</exception>
    /// <exception cref="EvidenceIntegrityException">An entry up to a cut is missing, or the index of the anchors skips a day.</exception>
    Task<IReadOnlyList<ChainEvidence>> GetChainsAsync(EvidenceDays days, IReadOnlyCollection<ChainEvidenceRequest> chains, CancellationToken cancellationToken);

    /// <summary>
    /// The lines of <c>ledger/{employeeId}.jsonl</c> of <paramref name="chain"/>: the canonical bytes of each entry of its segments (exactly the bytes whose
    /// hash chains), in order of <c>seq</c>, read in pages. Before a page is given, its entries are verified as <c>jornada-verify</c> does: continuous
    /// <c>seq</c>, each <c>prevHash</c> the hash before it (the entry before the segment, or the genesis), each <c>entryHash</c> recomputed, each entry
    /// of this tenant and worker; and the last one of a segment that ends at the cut has the hash of the cut.
    /// </summary>
    /// <param name="chain">A chain as <see cref="GetChainsAsync"/> gave it.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <exception cref="EvidenceIntegrityException">An entry is missing or the chain does not link.</exception>
    IAsyncEnumerable<ReadOnlyMemory<byte>> ReadLedgerAsync(ChainEvidence chain, CancellationToken cancellationToken);

    /// <summary>
    /// The <c>jornada-proof/v1</c> proof of every <see cref="ChainEvidence.ProvenDays"/> of <paramref name="chains"/>, built as <c>GET /integrity/proofs</c>
    /// builds it (BLK-F1-015 part 15f-2): the leaf of the worker in the anchor of the day is its last entry of that day, under the employer of that entry.
    /// Each anchored day is read once, whatever the number of workers.
    /// </summary>
    /// <param name="chains">Every chain of the export, as <see cref="GetChainsAsync"/> gave them, each worker once.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The proofs by day and then by the canonical text of the worker id.</returns>
    /// <exception cref="ArgumentException">A worker twice.</exception>
    /// <exception cref="EvidenceIntegrityException">A day is no longer anchored, the index of a day no longer gives its <c>tenantRoot</c>, the ledger no
    /// longer gives the anchored root of an employer, or the leaf of a worker is not the one of the plan.</exception>
    IAsyncEnumerable<EvidenceProof> ReadProofsAsync(IReadOnlyCollection<ChainEvidence> chains, CancellationToken cancellationToken);

    /// <summary>
    /// The <c>anchor.json</c> of every anchored day of the package, read from the WORM account: the contiguous range of the anchored days between the first
    /// and the last day of the package, which are the first and the last of <paramref name="days"/>, of every day with entries in a segment and of every
    /// base day of a segment. Each blob is read once, and given only when its SHA-256 is the <c>AnchorSha256</c> of its row in <c>integ.DailyAnchor</c>,
    /// it is the canonical document of this tenant and day chained to the day before, and it says what the index says (the checks of
    /// <c>VerifyIntegrityJob</c>); so every proof of <see cref="ReadProofsAsync"/> verifies against these bytes.
    /// </summary>
    /// <param name="days">The UTC days of the period of the export, with its margin (the same as for <see cref="GetChainsAsync"/>).</param>
    /// <param name="chains">Every chain of the export, as <see cref="GetChainsAsync"/> gave them.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The anchors of the package, or null when none of its days is anchored yet.</returns>
    /// <exception cref="ArgumentException"><see cref="EvidenceDays.From"/> after <see cref="EvidenceDays.To"/>.</exception>
    /// <exception cref="EvidenceIntegrityException">The index of the anchors skips a day, or the blob of a day is missing or is not the one its row indexes.</exception>
    Task<EvidenceAnchors?> GetAnchorsAsync(EvidenceDays days, IReadOnlyCollection<ChainEvidence> chains, CancellationToken cancellationToken);
}

/// <summary>
/// The UTC days of the period of an export with one day of margin on each side, which the caller adds: a punch of the first or the last local day of the
/// period can be recorded on the UTC day before or after it (the SUPUESTO "Qué parte de la cadena va en el paquete" of the BLK-F1-030 note).
/// </summary>
/// <param name="From">The first UTC day.</param>
/// <param name="To">The last UTC day, included.</param>
public sealed record EvidenceDays(LocalDate From, LocalDate To);

/// <summary>A chain of the export: its worker, its cut and the entries outside <see cref="EvidenceDays"/> that rows of the package reference.</summary>
/// <param name="Employee">The worker.</param>
/// <param name="Cut">The head of the chain when the export read (06 ENT-ExportJob <c>CutoffJson</c>): nothing after it goes in the package.</param>
/// <param name="ReferencedSeqs">The <c>seq</c> of the entries the rows of the package reference, from 1 up to the cut (a correction accepted after the
/// period, the acceptance of the agreement); the whole UTC day of each one goes in the package. Those inside the days of the period add nothing.</param>
public sealed record ChainEvidenceRequest(EmployeeId Employee, ChainCut Cut, IReadOnlyCollection<long> ReferencedSeqs);

/// <summary>
/// What the package carries of the chain of a worker (ADR-IMP-010 point 5, the manifest rules of the BLK-F1-030 note §1):
/// <list type="bullet">
/// <item>the UTC days of <see cref="EvidenceDays"/> with entries of the worker up to the cut, and the whole UTC day of each referenced entry;</item>
/// <item>each <see cref="Segments">segment</see> covers whole UTC days of the chain: it starts at the first <c>seq</c> of a day, ends at the last one or at
/// the cut, and days whose entries meet or touch merge into one segment;</item>
/// <item>the base of a segment is the entry <c>fromSeq − 1</c>, the leaf of its <see cref="LedgerSegment.BaseDate"/> in the anchor of that day, whose
/// proof goes in the package; a segment whose entry before is not the anchored leaf of its day (that day is not anchored yet, or a clock put a later
/// entry on it) takes that whole day too, until its base is an anchored leaf or the genesis;</item>
/// <item><see cref="ProvenDays"/> are the base days and the anchored days of the segments whose leaf is in a segment; <see cref="UnprovenDays"/> are the
/// days of the segments without a proof of their own: not anchored yet, or with entries after the cut.</item>
/// </list>
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="Cut">The cut of the chain, as it was asked.</param>
/// <param name="Segments">The segments, by <c>fromSeq</c>, without overlapping; none when the worker has no entry in the days of the package.</param>
/// <param name="ProvenDays">The days whose proof goes in the package, by date, each once.</param>
/// <param name="UnprovenDays">The days of the segments without a proof, by date: their entries are linked to the base of their segment through the chain
/// and, when the segment ends at the cut, to the hash of the cut, but no anchor proves when they existed.</param>
public sealed record ChainEvidence(
    EmployeeId Employee,
    ChainCut Cut,
    IReadOnlyList<LedgerSegment> Segments,
    IReadOnlyList<ProvenDay> ProvenDays,
    IReadOnlyList<LocalDate> UnprovenDays);

/// <summary>A segment of the chain in the package (<c>jornada-manifest/v1</c> <c>ledger[].segments[]</c>).</summary>
/// <param name="FromSeq">Its first <c>seq</c>: the first entry of a UTC day.</param>
/// <param name="ToSeq">Its last <c>seq</c>, never after the cut.</param>
/// <param name="BaseDate">The UTC day whose leaf is the entry <c>FromSeq − 1</c>, whose proof goes in the package; null only when <c>FromSeq</c> is 1 (the
/// genesis).</param>
public sealed record LedgerSegment(long FromSeq, long ToSeq, LocalDate? BaseDate);

/// <summary>A UTC day whose proof goes in the package.</summary>
/// <param name="Date">The day.</param>
/// <param name="LeafSeq">The <c>seq</c> of the leaf of the worker that day: its last entry of the day.</param>
public sealed record ProvenDay(LocalDate Date, long LeafSeq);

/// <summary>A proof of the package: the canonical bytes of <c>pruebas/{date}/{employeeId}.json</c> (<c>jornada-proof/v1</c>).</summary>
/// <param name="Date">The UTC day.</param>
/// <param name="Employee">The worker.</param>
/// <param name="CanonicalBytes">The bytes of the file.</param>
public sealed record EvidenceProof(LocalDate Date, EmployeeId Employee, ReadOnlyMemory<byte> CanonicalBytes);

/// <summary>The anchors of the package (<c>jornada-manifest/v1</c> <c>anchors</c>, <c>anclajes/{date}.json</c>).</summary>
/// <param name="From">The first anchored day of the package.</param>
/// <param name="To">The last anchored day of the package.</param>
/// <param name="Days">The <c>anchor.json</c> of each day from <paramref name="From"/> to <paramref name="To"/>, in order, none missing.</param>
public sealed record EvidenceAnchors(LocalDate From, LocalDate To, IReadOnlyList<EvidenceAnchor> Days);

/// <summary>The <c>anchor.json</c> of a day, as the WORM account keeps it.</summary>
/// <param name="Date">The UTC day.</param>
/// <param name="CanonicalBytes">The bytes of the blob: its canonical form, whose SHA-256 is its <c>anchorSha256</c>.</param>
public sealed record EvidenceAnchor(LocalDate Date, ReadOnlyMemory<byte> CanonicalBytes);
