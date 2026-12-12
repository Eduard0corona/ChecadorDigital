namespace Jornada.Modules.Integrity.Anchors;

/// <summary>Which WORM blob of a day does not match the ledger, as <see cref="AnchorDailyRootsJob"/> logs it (an enumeration, never a value of the blob).</summary>
internal enum AnchorBlobKind
{
    /// <summary>The leaves file of an employer.</summary>
    Leaves,

    /// <summary>The document <c>anchor.json</c>.</summary>
    Anchor,
}
