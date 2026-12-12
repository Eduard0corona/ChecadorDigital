using System.Security.Cryptography;

namespace Jornada.Verifier;

/// <summary>
/// The Merkle tree of RFC 6962 §2.1 (Certificate Transparency) that the daily anchor uses (05 §5.6, ADR-003): a leaf is
/// <c>SHA-256(0x00 ‖ data)</c>, a node <c>SHA-256(0x01 ‖ left ‖ right)</c>, a tree of <c>n</c> leaves splits at the largest power of 2 below
/// <c>n</c>, and the tree without leaves is <c>SHA-256("")</c>. The inclusion proof is the audit path of RFC 6962 §2.1.1, checked with the algorithm of
/// RFC 9162 §2.1.3.2.
/// </summary>
/// <remarks>
/// The prefixes keep a leaf from passing for a node (a second-preimage attack on the tree). The functions take the hashes of the leaves, not their data:
/// whoever builds the tree hashes each leaf once with <see cref="LeafHash"/>, in the order the specification fixes.
/// </remarks>
public static class MerkleTree
{
    private const byte LeafPrefix = 0x00;
    private const byte NodePrefix = 0x01;

    /// <summary>The root of the tree without leaves: <c>SHA-256("")</c>.</summary>
    public static byte[] EmptyRoot() => SHA256.HashData([]);

    /// <summary>The hash of a leaf: <c>SHA-256(0x00 ‖ data)</c>.</summary>
    public static byte[] LeafHash(ReadOnlySpan<byte> data)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData([LeafPrefix]);
        hash.AppendData(data);
        return hash.GetHashAndReset();
    }

    /// <summary>The hash of a node: <c>SHA-256(0x01 ‖ left ‖ right)</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="left"/> or <paramref name="right"/> is not 32 bytes long.</exception>
    public static byte[] NodeHash(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        RequireHash(left, nameof(left));
        RequireHash(right, nameof(right));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData([NodePrefix]);
        hash.AppendData(left);
        hash.AppendData(right);
        return hash.GetHashAndReset();
    }

    /// <summary>The root (MTH of RFC 6962 §2.1) of the tree whose leaves have these hashes, in this order.</summary>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long.</exception>
    public static byte[] Root(IReadOnlyList<byte[]> leafHashes)
    {
        ArgumentNullException.ThrowIfNull(leafHashes);
        foreach (var leaf in leafHashes)
        {
            RequireHash(leaf, nameof(leafHashes));
        }

        return leafHashes.Count == 0 ? EmptyRoot() : Subtree(leafHashes, 0, leafHashes.Count);
    }

    /// <summary>
    /// The audit path (PATH of RFC 6962 §2.1.1) of leaf <paramref name="index"/> in the tree of these leaves: the hashes of the siblings from the leaf up
    /// to the root, which together with the leaf give the root.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not a leaf of the tree.</exception>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long.</exception>
    public static IReadOnlyList<byte[]> AuditPath(int index, IReadOnlyList<byte[]> leafHashes)
    {
        ArgumentNullException.ThrowIfNull(leafHashes);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, leafHashes.Count);
        foreach (var leaf in leafHashes)
        {
            RequireHash(leaf, nameof(leafHashes));
        }

        var path = new List<byte[]>();
        Path(index, leafHashes, 0, leafHashes.Count, path);
        return path;
    }

    /// <summary>
    /// Whether <paramref name="auditPath"/> proves that a leaf with hash <paramref name="leafHash"/> is leaf <paramref name="index"/> of a tree of
    /// <paramref name="treeSize"/> leaves with root <paramref name="root"/> (RFC 9162 §2.1.3.2). A malformed proof (a hash that is not 32 bytes, an index
    /// outside the tree, a path too long or too short) does not prove anything: the answer is false, never an exception.
    /// </summary>
    public static bool VerifyInclusion(ReadOnlySpan<byte> leafHash, long index, long treeSize, IReadOnlyList<byte[]> auditPath, ReadOnlySpan<byte> root)
    {
        ArgumentNullException.ThrowIfNull(auditPath);
        if (index < 0 || index >= treeSize || leafHash.Length != LedgerV1.HashLength || root.Length != LedgerV1.HashLength)
        {
            return false;
        }

        var fn = index;
        var sn = treeSize - 1;
        var r = leafHash.ToArray();
        foreach (var p in auditPath)
        {
            if (sn == 0 || p is null || p.Length != LedgerV1.HashLength)
            {
                return false;
            }

            if ((fn & 1) == 1 || fn == sn)
            {
                r = NodeHash(p, r);
                while ((fn & 1) == 0 && fn != 0)
                {
                    fn >>= 1;
                    sn >>= 1;
                }
            }
            else
            {
                r = NodeHash(r, p);
            }

            fn >>= 1;
            sn >>= 1;
        }

        return sn == 0 && r.AsSpan().SequenceEqual(root);
    }

    private static byte[] Subtree(IReadOnlyList<byte[]> leaves, int start, int count)
    {
        if (count == 1)
        {
            return leaves[start];
        }

        var split = Split(count);
        return NodeHash(Subtree(leaves, start, split), Subtree(leaves, start + split, count - split));
    }

    private static void Path(int index, IReadOnlyList<byte[]> leaves, int start, int count, List<byte[]> path)
    {
        if (count == 1)
        {
            return;
        }

        var split = Split(count);
        if (index < split)
        {
            Path(index, leaves, start, split, path);
            path.Add(Subtree(leaves, start + split, count - split));
        }
        else
        {
            Path(index - split, leaves, start + split, count - split, path);
            path.Add(Subtree(leaves, start, split));
        }
    }

    // The largest power of 2 strictly below count (count ≥ 2): the left subtree of RFC 6962 is always complete.
    private static int Split(int count)
    {
        var split = 1;
        while (split << 1 < count)
        {
            split <<= 1;
        }

        return split;
    }

    private static void RequireHash(ReadOnlySpan<byte> hash, string parameter)
    {
        if (hash.Length != LedgerV1.HashLength)
        {
            throw new ArgumentException($"A hash of the tree has {LedgerV1.HashLength} bytes.", parameter);
        }
    }
}
