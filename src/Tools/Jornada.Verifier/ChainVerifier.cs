namespace Jornada.Verifier;

/// <summary>
/// An entry as it is stored (06 ENT-LedgerEntry, or ENT-AuditEntry for the audit log): its <c>seq</c>, the bytes that were hashed and the two hashes
/// stored next to them.
/// </summary>
/// <param name="Seq">The <c>Seq</c> column.</param>
/// <param name="CanonicalBytes">The <c>CanonicalBytes</c> column: the exact UTF-8 of <c>JCS(entry)</c>. The audit log keeps no copy of its bytes: they
/// are rebuilt from its columns (<see cref="AuditEntryV1.Canonicalize"/>).</param>
/// <param name="PrevHash">The <c>PrevHash</c> column.</param>
/// <param name="EntryHash">The <c>EntryHash</c> column.</param>
public sealed record StoredLedgerEntry(long Seq, ReadOnlyMemory<byte> CanonicalBytes, ReadOnlyMemory<byte> PrevHash, ReadOnlyMemory<byte> EntryHash);

/// <summary>The first thing that breaks a chain. The names are those of the vectors (<c>broken.json</c>) and of the reference verifier.</summary>
public enum ChainBreak
{
    /// <summary>The entry with the expected <c>seq</c> is missing: the chain skips it, or ends before its head.</summary>
    SeqGap,

    /// <summary>The stored <c>PrevHash</c> is not the <c>entryHash</c> of the previous entry (or the genesis).</summary>
    PrevHashMismatch,

    /// <summary><c>SHA-256(PrevHash ‖ CanonicalBytes)</c> is not the stored <c>EntryHash</c>: the bytes or the hash were changed.</summary>
    EntryHashMismatch,

    /// <summary>The bytes are not their own canonical form, so a third party recomputing them from the entry would get another hash.</summary>
    NotCanonical,

    /// <summary>The bytes are canonical JSON but not an entry of version 1.</summary>
    MalformedEntry,

    /// <summary>The entry names another tenant or another employee: it belongs to another chain.</summary>
    WrongChain,

    /// <summary>The <c>seq</c> inside the entry is not the <c>seq</c> it is stored under.</summary>
    SeqMismatch,

    /// <summary>The last entry is not the head the chain declares (<c>ChainHead.LastSeq</c> and <c>LastEntryHash</c>): entries were removed from its end.</summary>
    HeadMismatch,
}

/// <summary>What the verification of a chain found.</summary>
/// <param name="Count">How many entries were verified before the first break, or all of them.</param>
/// <param name="BrokenAtSeq">The <c>seq</c> of the first entry that breaks the chain, or null when it holds.</param>
/// <param name="Break">Why it breaks there, or null when it holds.</param>
/// <param name="LastEntryHash">The <c>entryHash</c> of the last entry verified (the genesis when there are none).</param>
public sealed record ChainVerification(long Count, long? BrokenAtSeq, ChainBreak? Break, ReadOnlyMemory<byte> LastEntryHash)
{
    /// <summary>Whether the chain holds.</summary>
    public bool IsValid => Break is null;
}

/// <summary>
/// Recomputes the chain of one (tenant, employee) and finds its first break (05 §5.7, SEC-006, RF-MAR-017 CA2): <c>seq</c> continuous from 1, each
/// <c>PrevHash</c> the <c>entryHash</c> before it (the genesis for the first), each <c>EntryHash</c> the SHA-256 of its <c>PrevHash</c> and its bytes,
/// the bytes canonical and an entry of version 1 of this chain under its own <c>seq</c>.
/// </summary>
public static class ChainVerifier
{
    /// <summary>Verifies the whole chain, from its genesis.</summary>
    /// <param name="tenantId">The tenant of the chain.</param>
    /// <param name="employeeId">The employee who owns the chain.</param>
    /// <param name="entries">Its entries in ascending <c>seq</c>.</param>
    /// <param name="head">The head the chain declares (<c>ChainHead.LastSeq</c> and <c>LastEntryHash</c>), or null to verify without it.</param>
    public static ChainVerification Verify(Guid tenantId, Guid employeeId, IEnumerable<StoredLedgerEntry> entries, ChainHeadDeclaration? head = null) =>
        Verify(tenantId, employeeId, entries, 1, LedgerV1.Genesis(tenantId, employeeId), head);

    /// <summary>Verifies a range of the chain that starts at <paramref name="fromSeq"/>, after an entry whose hash is already trusted.</summary>
    /// <param name="tenantId">The tenant of the chain.</param>
    /// <param name="employeeId">The employee who owns the chain.</param>
    /// <param name="entries">The entries of the range in ascending <c>seq</c>.</param>
    /// <param name="fromSeq">The <c>seq</c> of the first entry of the range.</param>
    /// <param name="previousEntryHash">The <c>entryHash</c> of entry <c>fromSeq − 1</c> (the genesis when <c>fromSeq</c> is 1).</param>
    /// <param name="head">The head the chain declares, or null to verify without it.</param>
    public static ChainVerification Verify(
        Guid tenantId,
        Guid employeeId,
        IEnumerable<StoredLedgerEntry> entries,
        long fromSeq,
        ReadOnlyMemory<byte> previousEntryHash,
        ChainHeadDeclaration? head = null) =>
        ChainWalk.Verify(entries, fromSeq, previousEntryHash, head, entry => Envelope(tenantId, employeeId, entry));

    private static ChainBreak? Envelope(Guid tenantId, Guid employeeId, StoredLedgerEntry entry)
    {
        LedgerEntryV1 envelope;
        try
        {
            envelope = LedgerEntryV1.Parse(entry.CanonicalBytes);
        }
        catch (LedgerFormatException)
        {
            return ChainBreak.MalformedEntry;
        }

        if (envelope.Tenant != tenantId || envelope.Employee != employeeId)
        {
            return ChainBreak.WrongChain;
        }

        return envelope.Seq != entry.Seq ? ChainBreak.SeqMismatch : null;
    }
}

/// <summary>
/// The walk both chains share (<c>jornada-ledger/v1</c> and <c>jornada-audit/v1</c>, "mismo algoritmo", 05 §5.2): <c>seq</c> continuous from the first
/// one, each <c>PrevHash</c> the hash before it, each <c>EntryHash</c> the SHA-256 of its <c>PrevHash</c> and its bytes, the bytes canonical, and the
/// head. What an envelope says (its version, its chain, its <c>seq</c>) is checked by the specification that walks it, in that order and only after
/// the hashes, so that every verifier reports the same first break.
/// </summary>
internal static class ChainWalk
{
    internal static ChainVerification Verify(
        IEnumerable<StoredLedgerEntry> entries,
        long fromSeq,
        ReadOnlyMemory<byte> previousEntryHash,
        ChainHeadDeclaration? head,
        Func<StoredLedgerEntry, ChainBreak?> envelope)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromSeq, 1);
        var expectedSeq = fromSeq;
        var previous = previousEntryHash;
        long count = 0;
        foreach (var entry in entries)
        {
            var broken = Check(entry, expectedSeq, previous.Span) ?? envelope(entry);
            if (broken is not null)
            {
                return new ChainVerification(count, expectedSeq, broken, previous);
            }

            previous = entry.EntryHash;
            expectedSeq++;
            count++;
        }

        if (head is not null)
        {
            if (head.LastSeq > expectedSeq - 1)
            {
                return new ChainVerification(count, expectedSeq, ChainBreak.SeqGap, previous);
            }

            if (head.LastSeq != expectedSeq - 1 || !head.LastEntryHash.Span.SequenceEqual(previous.Span))
            {
                return new ChainVerification(count, expectedSeq - 1, ChainBreak.HeadMismatch, previous);
            }
        }

        return new ChainVerification(count, null, null, previous);
    }

    private static ChainBreak? Check(StoredLedgerEntry entry, long expectedSeq, ReadOnlySpan<byte> previous)
    {
        if (entry.Seq != expectedSeq)
        {
            return ChainBreak.SeqGap;
        }

        if (!entry.PrevHash.Span.SequenceEqual(previous))
        {
            return ChainBreak.PrevHashMismatch;
        }

        if (!LedgerV1.EntryHash(entry.PrevHash.Span, entry.CanonicalBytes.Span).AsSpan().SequenceEqual(entry.EntryHash.Span))
        {
            return ChainBreak.EntryHashMismatch;
        }

        return Jcs.IsCanonical(entry.CanonicalBytes) ? null : ChainBreak.NotCanonical;
    }
}

/// <summary>The head a chain declares (06 ENT-ChainHead, or ENT-AuditChainHead for the audit log): its last <c>seq</c> and the <c>entryHash</c> of that entry.</summary>
/// <param name="LastSeq">The <c>LastSeq</c> column (0 for a chain without entries).</param>
/// <param name="LastEntryHash">The <c>LastEntryHash</c> column (the genesis for a chain without entries).</param>
public sealed record ChainHeadDeclaration(long LastSeq, ReadOnlyMemory<byte> LastEntryHash);

/// <summary>
/// Recomputes the audit log of a tenant (<c>jornada-audit/v1</c>, SEC-045) and finds its first break, with the walk and the breaks of
/// <see cref="ChainVerifier"/>: an entry of another tenant is <see cref="ChainBreak.WrongChain"/>, an entry of <c>jornada-ledger/v1</c> spliced into it is
/// <see cref="ChainBreak.MalformedEntry"/> (and its hash never matches, since the genesis is another one). The bytes of each entry are rebuilt from the
/// columns of <c>compl.AuditEntry</c> with <see cref="AuditEntryV1.Canonicalize"/>.
/// </summary>
public static class AuditChainVerifier
{
    /// <summary>Verifies the whole audit log of a tenant, from its genesis.</summary>
    /// <param name="tenantId">The tenant, owner of the chain.</param>
    /// <param name="entries">Its entries in ascending <c>seq</c>.</param>
    /// <param name="head">The head the chain declares (<c>AuditChainHead.LastSeq</c> and <c>LastEntryHash</c>), or null to verify without it.</param>
    public static ChainVerification Verify(Guid tenantId, IEnumerable<StoredLedgerEntry> entries, ChainHeadDeclaration? head = null) =>
        Verify(tenantId, entries, 1, AuditV1.Genesis(tenantId), head);

    /// <summary>
    /// Verifies a range of the audit log that starts at <paramref name="fromSeq"/>, after an entry whose hash is already trusted: the anchored head that
    /// <c>retention.usp_PurgeAuditOlderThan</c> keeps when it deletes what is older than five years (06 ENT-AuditEntry), or the one of a daily anchor.
    /// </summary>
    /// <param name="tenantId">The tenant, owner of the chain.</param>
    /// <param name="entries">The entries of the range in ascending <c>seq</c>.</param>
    /// <param name="fromSeq">The <c>seq</c> of the first entry of the range.</param>
    /// <param name="previousEntryHash">The <c>entryHash</c> of entry <c>fromSeq − 1</c> (the genesis when <c>fromSeq</c> is 1).</param>
    /// <param name="head">The head the chain declares, or null to verify without it.</param>
    public static ChainVerification Verify(
        Guid tenantId,
        IEnumerable<StoredLedgerEntry> entries,
        long fromSeq,
        ReadOnlyMemory<byte> previousEntryHash,
        ChainHeadDeclaration? head = null) =>
        ChainWalk.Verify(entries, fromSeq, previousEntryHash, head, entry => Envelope(tenantId, entry));

    private static ChainBreak? Envelope(Guid tenantId, StoredLedgerEntry entry)
    {
        AuditEntryV1 envelope;
        try
        {
            envelope = AuditEntryV1.Parse(entry.CanonicalBytes);
        }
        catch (AuditFormatException)
        {
            return ChainBreak.MalformedEntry;
        }

        if (envelope.Tenant != tenantId)
        {
            return ChainBreak.WrongChain;
        }

        return envelope.Seq != entry.Seq ? ChainBreak.SeqMismatch : null;
    }
}
