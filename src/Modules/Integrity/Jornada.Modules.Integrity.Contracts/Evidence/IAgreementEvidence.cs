using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Integrity.Contracts.Evidence;

/// <summary>
/// The acts on the agreement of registration as the chain of each worker records them (04 REP-028 <c>datos/convenios.csv</c>: "Aceptaciones (versión, hash
/// del documento, fecha, canal, <c>entryHash</c>)"; RN-168; BLK-F1-030 part 30f): the entries <c>AgreementAccepted</c> (06 §5.3), an acceptance or a
/// decline by the person or an acceptance on paper, CCT or regulation registered by HR, read from their canonical bytes. Reporting builds the file of the
/// package with it: 05 §3.4 lets Reporting read of Compliance only its part <c>Retention</c>, and the chain holds every field REP-028 names but the number of
/// the version.
/// </summary>
/// <remarks>
/// A contract apart from <see cref="IIntegrityEvidence"/>, in the same port (<c>Integrity.Contracts.Evidence</c>), so its doubles stay as they are. It reads
/// in the tenant of the scope (row-level security and the filter of the context), locks nothing and joins the <c>SNAPSHOT</c> read of the export when there
/// is one: one read for a page of workers, with the workers as one parameter, whatever their number. It gives nothing it cannot read back from the bytes
/// of the entry: an entry whose bytes do not say what its row says, whose stored hash is not the one its bytes and its <c>prevHash</c> give, or whose body
/// is not the one of an <c>AgreementAccepted</c> is an <see cref="EvidenceIntegrityException"/>. The read of the ledger of the package
/// (<see cref="IIntegrityEvidence.ReadLedgerAsync"/>) still links each of those entries to the rest of its chain.
/// </remarks>
public interface IAgreementEvidence
{
    /// <summary>The most workers of one call of <see cref="GetAgreementActsAsync"/>: a page of the population of the export (07 <c>Limit</c>, 200).</summary>
    public const int MaxEmployees = 200;

    /// <summary>
    /// Every entry <c>AgreementAccepted</c> of the chain of each worker of <paramref name="chains"/> chained with <paramref name="employer"/> (the employer of
    /// the agreement, 05 §5.4) and not after the cut of that chain, with its <c>seq</c>, its <c>recordedAt</c>, its stored <c>entryHash</c> and the fields
    /// of its body the package writes. Nothing of the device or the address (<c>deviceId</c>, <c>ipCommitment</c>) is given: REP-028 does not name them,
    /// and they stay in the lines of <c>ledger/</c> (PRV-035).
    /// </summary>
    /// <param name="employer">The employer of the export: the entries of the agreement of another employer of the same worker are not given.</param>
    /// <param name="chains">The workers, at most <see cref="MaxEmployees"/>, each with the cut of its chain (06 ENT-ExportJob <c>CutoffJson</c>).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The acts, by the canonical text of the worker id (the order of the manifest) and then by <c>seq</c>; none for a worker without one.</returns>
    /// <exception cref="ArgumentException">More than <see cref="MaxEmployees"/> workers, or a cut out of its form.</exception>
    /// <exception cref="EvidenceIntegrityException">An entry does not say what its row says, its stored hash is not the one of its bytes, or its body is not
    /// the one of an <c>AgreementAccepted</c>.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant scope.</exception>
    Task<IReadOnlyList<ChainedAgreementAct>> GetAgreementActsAsync(
        Guid employer, IReadOnlyDictionary<EmployeeId, ChainCut> chains, CancellationToken cancellationToken);
}

/// <summary>An act on the agreement as its entry <c>AgreementAccepted</c> of the chain records it (06 §5.3).</summary>
/// <param name="Employee">The worker who owns the chain.</param>
/// <param name="Seq">The position of the entry in the chain.</param>
/// <param name="RecordedAt">The <c>recordedAt</c> of the entry: when the server recorded the act, to the millisecond (RN-168: "fecha").</param>
/// <param name="EntryHash">The stored <c>entryHash</c> of the entry (32 bytes), which its bytes and its <c>prevHash</c> give.</param>
/// <param name="ActId">The <c>source</c> of the entry: the act (06 ENT-AgreementAcceptance <c>Id</c>).</param>
/// <param name="AgreementVersionId">The version of the agreement (<c>agreementVersionId</c>).</param>
/// <param name="Action">What was done (<c>action</c>): <c>Accepted</c> or <c>Declined</c>, as the body writes it.</param>
/// <param name="Channel">How (<c>channel</c>): <c>App</c>, <c>Web</c>, <c>Paper</c>, <c>Cct</c> or <c>InternalRegulation</c>, as the body writes it.</param>
/// <param name="ContentSha256">The SHA-256 of the text of the version (<c>contentSha256</c>, 32 bytes, in base64url in the body).</param>
public sealed record ChainedAgreementAct(
    EmployeeId Employee,
    long Seq,
    Instant RecordedAt,
    ReadOnlyMemory<byte> EntryHash,
    Guid ActId,
    Guid AgreementVersionId,
    string Action,
    string Channel,
    ReadOnlyMemory<byte> ContentSha256);
