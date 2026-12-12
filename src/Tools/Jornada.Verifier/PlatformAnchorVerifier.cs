namespace Jornada.Verifier;

/// <summary>The first thing that breaks a chain of platform documents. The names are those of the vectors (<c>platform-anchor-v1/broken.json</c>) and of the reference verifier.</summary>
public enum PlatformAnchorBreak
{
    /// <summary>The bytes of the blob are not their own canonical form, so a third party would hash other bytes.</summary>
    NotCanonical,

    /// <summary>The bytes are canonical JSON but not a <c>platform.json</c> of version 1.</summary>
    MalformedPlatform,

    /// <summary>The document is not of the day that follows the previous one: a day is missing, repeated or out of order, or the chain ends before the last day expected.</summary>
    DayGap,

    /// <summary>The <c>prevPlatformSha256</c> is not the SHA-256 of the previous document (or the genesis): a document was rewritten.</summary>
    PrevPlatformMismatch,

    /// <summary>The leaves file is not lines of canonical leaves sorted by tenant without repeating any.</summary>
    MalformedLeaves,

    /// <summary>The leaves of the day do not give the <c>root</c> of the document.</summary>
    RootMismatch,
}

/// <summary>A platform document as it is stored: the bytes of its blob and, when they are at hand, the uncompressed bytes of its leaves file.</summary>
/// <param name="Bytes">The bytes of <c>platform.json</c>.</param>
/// <param name="Leaves">The uncompressed bytes of <c>leaves.jsonl.gz</c>, or null to verify the document without its leaves (as anyone outside the platform
/// does). An array and not a <see cref="ReadOnlyMemory{T}"/>: a null array would turn into an empty memory, which is the leaves file of a day without
/// tenants.</param>
public sealed record StoredPlatformAnchor(ReadOnlyMemory<byte> Bytes, byte[]? Leaves = null);

/// <summary>What the verification of a chain of platform documents found.</summary>
/// <param name="Count">How many documents were verified before the first break, or all of them.</param>
/// <param name="BrokenAt">The day at which the chain breaks: the one expected there (for a missing day, that day), or the day the document says when no
/// day was expected yet; null when the chain holds, or when its first document cannot be read.</param>
/// <param name="Break">Why it breaks there, or null when it holds.</param>
/// <param name="LastPlatformSha256">The <c>platformSha256</c> of the last document verified (the trusted starting point when there are none).</param>
public sealed record PlatformAnchorVerification(int Count, DateOnly? BrokenAt, PlatformAnchorBreak? Break, ReadOnlyMemory<byte> LastPlatformSha256)
{
    /// <summary>Whether the chain holds.</summary>
    public bool IsValid => Break is null;
}

/// <summary>
/// Recomputes a chain of <c>platform.json</c> documents (<c>jornada-platform-anchor/v1</c>, 05 §5.6; ADR-IMP-013) and finds its first break, as
/// <see cref="AnchorVerifier"/> does for the anchors of a tenant: one document per consecutive day, each canonical and of version 1, each
/// <c>prevPlatformSha256</c> the SHA-256 of the one before (the genesis for the first of the platform) and, when the leaves are at hand, each
/// <c>root</c> recomputed from them.
/// </summary>
/// <remarks>
/// The checks run in that order, so every verifier reports the same first break: the bytes, the document, its day, its link and its leaves. Without the
/// leaves, which are not published, the <c>root</c> of a document is only bound by the link of the next day (and by the proofs that reach it): a
/// <c>root</c> altered in the last document of a chain is seen only with its leaves or with a proof. No day follows 9999-12-31: a document after it is
/// <see cref="PlatformAnchorBreak.DayGap"/> at 9999-12-31, and it covers any <c>throughDate</c>.
/// </remarks>
public static class PlatformAnchorVerifier
{
    /// <summary>Verifies the chain of the platform from its first document.</summary>
    /// <param name="documents">The documents in ascending day, starting with the first one of the platform.</param>
    /// <param name="throughDate">The last day that must be there, or null to verify without it: a chain that ends before it breaks with <see cref="PlatformAnchorBreak.DayGap"/>.</param>
    public static PlatformAnchorVerification Verify(IEnumerable<StoredPlatformAnchor> documents, DateOnly? throughDate = null) =>
        Verify(documents, null, PlatformAnchorV1.Genesis(), throughDate);

    /// <summary>Verifies a range of the chain that follows a document whose SHA-256 is already trusted.</summary>
    /// <param name="documents">The documents of the range in ascending day.</param>
    /// <param name="fromDate">The day of the first document of the range, or null to take it from that document (a range that starts at the first document of the platform).</param>
    /// <param name="previousPlatformSha256">The <c>platformSha256</c> of the document of the day before <paramref name="fromDate"/> (the genesis for the first of the platform).</param>
    /// <param name="throughDate">The last day that must be there, or null to verify without it.</param>
    public static PlatformAnchorVerification Verify(
        IEnumerable<StoredPlatformAnchor> documents,
        DateOnly? fromDate,
        ReadOnlyMemory<byte> previousPlatformSha256,
        DateOnly? throughDate = null)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var expected = fromDate;
        var previous = previousPlatformSha256;
        var count = 0;
        var lastDay = false;
        foreach (var stored in documents)
        {
            ArgumentNullException.ThrowIfNull(stored);
            if (lastDay)
            {
                return new PlatformAnchorVerification(count, DateOnly.MaxValue, PlatformAnchorBreak.DayGap, previous);
            }

            var (broken, document) = Check(stored, expected, previous.Span);
            if (broken is not null)
            {
                return new PlatformAnchorVerification(count, expected ?? document?.Date, broken, previous);
            }

            previous = PlatformDocumentV1.Sha256(stored.Bytes.Span);
            lastDay = document!.Date == DateOnly.MaxValue;
            expected = lastDay ? null : document.Date.AddDays(1);
            count++;
        }

        if (throughDate is { } through && !lastDay && (expected is null || expected <= through))
        {
            return new PlatformAnchorVerification(count, expected ?? through, PlatformAnchorBreak.DayGap, previous);
        }

        return new PlatformAnchorVerification(count, null, null, previous);
    }

    private static (PlatformAnchorBreak? Break, PlatformDocumentV1? Document) Check(StoredPlatformAnchor stored, DateOnly? expected, ReadOnlySpan<byte> previous)
    {
        if (!Jcs.IsCanonical(stored.Bytes))
        {
            return (PlatformAnchorBreak.NotCanonical, null);
        }

        PlatformDocumentV1 document;
        try
        {
            document = PlatformDocumentV1.Parse(stored.Bytes);
        }
        catch (PlatformAnchorFormatException)
        {
            return (PlatformAnchorBreak.MalformedPlatform, null);
        }

        if (expected is { } day && document.Date != day)
        {
            return (PlatformAnchorBreak.DayGap, document);
        }

        if (!document.PrevPlatformSha256.Span.SequenceEqual(previous))
        {
            return (PlatformAnchorBreak.PrevPlatformMismatch, document);
        }

        if (stored.Leaves is not { } file)
        {
            return (null, document);
        }

        IReadOnlyList<PlatformLeafV1> leaves;
        try
        {
            leaves = PlatformAnchorV1.ParseLeavesFile(file);
        }
        catch (PlatformAnchorFormatException)
        {
            return (PlatformAnchorBreak.MalformedLeaves, document);
        }

        return MerkleTree.Root(PlatformAnchorV1.LeafHashes(leaves)).AsSpan().SequenceEqual(document.Root.Span)
            ? (null, document)
            : (PlatformAnchorBreak.RootMismatch, document);
    }
}
