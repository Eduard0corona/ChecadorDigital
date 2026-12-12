namespace Jornada.Verifier;

/// <summary>The first thing that breaks a chain of daily anchors. The names are those of the vectors (<c>anchor-v1/broken.json</c>) and of the reference verifier.</summary>
public enum AnchorBreak
{
    /// <summary>The bytes of the blob are not their own canonical form, so a third party would hash other bytes.</summary>
    NotCanonical,

    /// <summary>The bytes are canonical JSON but not a document of version 1.</summary>
    MalformedAnchor,

    /// <summary>The document names another tenant.</summary>
    WrongTenant,

    /// <summary>The document is not of the day that follows the previous one: a day is missing, repeated or out of order, or the chain ends before the last day expected.</summary>
    DayGap,

    /// <summary>The <c>prevAnchorSha256</c> is not the SHA-256 of the previous document (or the genesis): a document was rewritten.</summary>
    PrevAnchorMismatch,

    /// <summary>The <c>tenantRoot</c> is not the root of the employers and the audit head the document lists.</summary>
    TenantRootMismatch,

    /// <summary>A leaves file is not lines of canonical leaves sorted by employee.</summary>
    MalformedLeaves,

    /// <summary>The leaves of an employer do not give its <c>leafCount</c> and its root, or the leaves files are not exactly those of the employers of the document.</summary>
    EmployerRootMismatch,
}

/// <summary>A document as it is stored: the bytes of its blob and, when they are at hand, the bytes of the leaves file of each employer.</summary>
/// <param name="Bytes">The bytes of <c>anchor.json</c>.</param>
/// <param name="Leaves">The uncompressed bytes of <c>leaves/{employerId}.jsonl.gz</c> by employer, or null to verify the document without its leaves.</param>
public sealed record StoredAnchor(ReadOnlyMemory<byte> Bytes, IReadOnlyDictionary<Guid, ReadOnlyMemory<byte>>? Leaves = null);

/// <summary>What the verification of a chain of daily anchors found.</summary>
/// <param name="Count">How many documents were verified before the first break, or all of them.</param>
/// <param name="BrokenAt">The day at which the chain breaks: the one expected there (for a missing day, that day), or the day the document says when no
/// day was expected yet; null when the chain holds, or when its first document cannot be read.</param>
/// <param name="Break">Why it breaks there, or null when it holds.</param>
/// <param name="LastAnchorSha256">The <c>anchorSha256</c> of the last document verified (the trusted starting point when there are none).</param>
public sealed record AnchorVerification(int Count, DateOnly? BrokenAt, AnchorBreak? Break, ReadOnlyMemory<byte> LastAnchorSha256)
{
    /// <summary>Whether the chain holds.</summary>
    public bool IsValid => Break is null;
}

/// <summary>
/// Recomputes a chain of daily anchors of a tenant and finds its first break (05 §5.6–§5.7, SEC-007, TST-042, TST-043): one document per consecutive
/// day, each canonical, of version 1 and of the tenant, each <c>prevAnchorSha256</c> the SHA-256 of the one before (the genesis for the first of the
/// tenant), each <c>tenantRoot</c> the root of what it lists and, when the leaves are at hand, each employer root recomputed from them.
/// </summary>
/// <remarks>
/// The checks run in that order, so every verifier reports the same first break: the bytes, the document, its tenant, its day, its link, its root and its
/// leaves. A day missing is <see cref="AnchorBreak.DayGap"/> at that day, whatever follows. No day follows 9999-12-31, the last one a document can
/// carry: a document after it is <see cref="AnchorBreak.DayGap"/> at 9999-12-31, and it covers any <c>throughDate</c>.
/// </remarks>
public static class AnchorVerifier
{
    /// <summary>Verifies the chain of a tenant from its first document.</summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="anchors">Its documents in ascending day, starting with the first one of the tenant.</param>
    /// <param name="throughDate">The last day that must be anchored, or null to verify without it: a chain that ends before it breaks with <see cref="AnchorBreak.DayGap"/>.</param>
    public static AnchorVerification Verify(Guid tenantId, IEnumerable<StoredAnchor> anchors, DateOnly? throughDate = null) =>
        Verify(tenantId, anchors, null, AnchorV1.Genesis(tenantId), throughDate);

    /// <summary>Verifies a range of the chain that follows a document whose SHA-256 is already trusted.</summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="anchors">The documents of the range in ascending day.</param>
    /// <param name="fromDate">The day of the first document of the range, or null to take it from that document (a range that starts at the first document of the tenant).</param>
    /// <param name="previousAnchorSha256">The <c>anchorSha256</c> of the document of the day before <paramref name="fromDate"/> (the genesis for the first of the tenant).</param>
    /// <param name="throughDate">The last day that must be anchored, or null to verify without it.</param>
    public static AnchorVerification Verify(
        Guid tenantId,
        IEnumerable<StoredAnchor> anchors,
        DateOnly? fromDate,
        ReadOnlyMemory<byte> previousAnchorSha256,
        DateOnly? throughDate = null)
    {
        ArgumentNullException.ThrowIfNull(anchors);
        var expected = fromDate;
        var previous = previousAnchorSha256;
        var count = 0;
        var lastDay = false;
        foreach (var anchor in anchors)
        {
            ArgumentNullException.ThrowIfNull(anchor);
            if (lastDay)
            {
                return new AnchorVerification(count, DateOnly.MaxValue, AnchorBreak.DayGap, previous);
            }

            var (broken, document) = Check(tenantId, anchor, expected, previous.Span);
            if (broken is not null)
            {
                return new AnchorVerification(count, expected ?? document?.Date, broken, previous);
            }

            previous = AnchorDocumentV1.Sha256(anchor.Bytes.Span);
            lastDay = document!.Date == DateOnly.MaxValue;
            expected = lastDay ? null : document.Date.AddDays(1);
            count++;
        }

        if (throughDate is { } through && !lastDay && (expected is null || expected <= through))
        {
            return new AnchorVerification(count, expected ?? through, AnchorBreak.DayGap, previous);
        }

        return new AnchorVerification(count, null, null, previous);
    }

    private static (AnchorBreak? Break, AnchorDocumentV1? Document) Check(Guid tenantId, StoredAnchor anchor, DateOnly? expected, ReadOnlySpan<byte> previous)
    {
        if (!Jcs.IsCanonical(anchor.Bytes))
        {
            return (AnchorBreak.NotCanonical, null);
        }

        AnchorDocumentV1 document;
        try
        {
            document = AnchorDocumentV1.Parse(anchor.Bytes);
        }
        catch (AnchorFormatException)
        {
            return (AnchorBreak.MalformedAnchor, null);
        }

        if (document.Tenant != tenantId)
        {
            return (AnchorBreak.WrongTenant, document);
        }

        if (expected is { } day && document.Date != day)
        {
            return (AnchorBreak.DayGap, document);
        }

        if (!document.PrevAnchorSha256.Span.SequenceEqual(previous))
        {
            return (AnchorBreak.PrevAnchorMismatch, document);
        }

        if (!AnchorV1.TenantRoot(document.Employers, document.Audit).AsSpan().SequenceEqual(document.TenantRoot.Span))
        {
            return (AnchorBreak.TenantRootMismatch, document);
        }

        return (anchor.Leaves is null ? null : Leaves(document, anchor.Leaves), document);
    }

    private static AnchorBreak? Leaves(AnchorDocumentV1 document, IReadOnlyDictionary<Guid, ReadOnlyMemory<byte>> files)
    {
        if (files.Count != document.Employers.Count)
        {
            return AnchorBreak.EmployerRootMismatch;
        }

        foreach (var employer in document.Employers)
        {
            if (!files.TryGetValue(employer.Employer, out var file))
            {
                return AnchorBreak.EmployerRootMismatch;
            }

            IReadOnlyList<AnchorLeafV1> leaves;
            try
            {
                leaves = AnchorV1.ParseLeavesFile(file);
            }
            catch (AnchorFormatException)
            {
                return AnchorBreak.MalformedLeaves;
            }

            if (leaves.Count != employer.LeafCount
                || !MerkleTree.Root(leaves.Select(static leaf => leaf.Hash()).ToList()).AsSpan().SequenceEqual(employer.Root.Span))
            {
                return AnchorBreak.EmployerRootMismatch;
            }
        }

        return null;
    }
}
