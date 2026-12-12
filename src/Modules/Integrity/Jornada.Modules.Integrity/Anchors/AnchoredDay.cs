using Jornada.Modules.Integrity.Persistence;
using Jornada.Verifier;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The anchor of a UTC day as SQL indexes it, ready to prove leaves (05 §5.6, <c>jornada-anchor/v1</c>): the <c>integ.DailyMerkleRoot</c> rows of the day as
/// the employers of the document (sorted by <see cref="AnchorV1.CompareIds"/>) and the tree of the tenant over them and the audit head of
/// <c>integ.DailyAnchor</c>, whose root must be the <c>tenantRoot</c> of the row. The proof of inclusion of a worker (<c>GET /integrity/proofs</c>, BLK-F1-015
/// part 15f-2) and the proofs of the evidence package (BLK-F1-030 part 30c) are built here, from the leaves the ledger gives (<see cref="DailyLeaves"/>).
/// </summary>
internal sealed class AnchoredDay
{
    private readonly DailyAnchor _anchor;
    private readonly IReadOnlyList<AnchorEmployerV1> _employers;
    private readonly IReadOnlyList<byte[]> _tenantLeaves;

    private AnchoredDay(DailyAnchor anchor, IReadOnlyList<AnchorEmployerV1> employers, IReadOnlyList<byte[]> tenantLeaves)
    {
        _anchor = anchor;
        _employers = employers;
        _tenantLeaves = tenantLeaves;
    }

    /// <summary>The row of the day.</summary>
    public DailyAnchor Anchor => _anchor;

    /// <summary>The day from its row and its roots, or null when the roots and the audit head of the index do not give its <c>tenantRoot</c>.</summary>
    /// <param name="anchor">The row of <c>integ.DailyAnchor</c>.</param>
    /// <param name="roots">The rows of <c>integ.DailyMerkleRoot</c> of that day, in any order.</param>
    public static AnchoredDay? Create(DailyAnchor anchor, IEnumerable<DailyMerkleRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(roots);
        var employers = roots
            .OrderBy(static row => row.EmployerId, Comparer<Guid>.Create(AnchorV1.CompareIds))
            .Select(static row => new AnchorEmployerV1(row.EmployerId, row.LeafCount, row.MerkleRoot))
            .ToList();
        var tenantLeaves = AnchorV1.TenantLeafHashes(employers, new AnchorAuditHeadV1(anchor.AuditSeq, anchor.AuditEntryHash));
        return MerkleTree.Root(tenantLeaves).AsSpan().SequenceEqual(anchor.TenantRoot) ? new AnchoredDay(anchor, employers, tenantLeaves) : null;
    }

    /// <summary>
    /// The tree of <paramref name="employer"/> from the leaves the ledger gives for it that day, or null when the index has no root for it or those leaves
    /// do not give its <c>leafCount</c> and its root: a ledger that no longer gives the anchored root has no proof (the day is a finding of
    /// <c>VerifyIntegrityJob</c>).
    /// </summary>
    /// <param name="employer">The employer.</param>
    /// <param name="leaves">Its leaves that day, in the order of its leaves file (<see cref="DailyLeaves"/>).</param>
    public AnchoredEmployer? Employer(Guid employer, IReadOnlyList<AnchorLeafV1> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        var index = -1;
        for (var position = 0; position < _employers.Count; position++)
        {
            if (_employers[position].Employer == employer)
            {
                index = position;
                break;
            }
        }

        if (index < 0 || leaves.Count != _employers[index].LeafCount)
        {
            return null;
        }

        var tree = MerkleLevels.Build(leaves.Select(static leaf => leaf.Hash()).ToList());
        return tree.Root.AsSpan().SequenceEqual(_employers[index].Root.Span)
            ? new AnchoredEmployer(this, index, leaves, tree, MerkleTree.AuditPath(index, _tenantLeaves))
            : null;
    }

    /// <summary>The tree of an employer of an <see cref="AnchoredDay"/>, whose leaves give the anchored root.</summary>
    internal sealed class AnchoredEmployer
    {
        private readonly AnchoredDay _day;
        private readonly int _employerIndex;
        private readonly IReadOnlyList<AnchorLeafV1> _leaves;
        private readonly MerkleLevels _tree;
        private readonly IReadOnlyList<byte[]> _tenantPath;
        private readonly Dictionary<Guid, int> _positions;

        internal AnchoredEmployer(AnchoredDay day, int employerIndex, IReadOnlyList<AnchorLeafV1> leaves, MerkleLevels tree, IReadOnlyList<byte[]> tenantPath)
        {
            _day = day;
            _employerIndex = employerIndex;
            _leaves = leaves;
            _tree = tree;
            _tenantPath = tenantPath;
            _positions = new Dictionary<Guid, int>(leaves.Count);
            for (var index = 0; index < leaves.Count; index++)
            {
                _positions[leaves[index].Employee] = index;
            }
        }

        /// <summary>The root of the tree of the employer: the anchored one.</summary>
        public ReadOnlyMemory<byte> Root => _tree.Root;

        /// <summary>
        /// The <c>jornada-proof/v1</c> proof of the leaf of <paramref name="employee"/>, or null when the employee has no leaf under the employer that day or
        /// its leaf is not the entry <paramref name="seq"/>. It verifies against the <c>anchor.json</c> that the row indexes.
        /// </summary>
        /// <param name="employee">The worker.</param>
        /// <param name="seq">The <c>seq</c> its leaf must have: its last entry of the day.</param>
        public ProofV1? Prove(Guid employee, long seq)
        {
            if (!_positions.TryGetValue(employee, out var index) || _leaves[index].Seq != seq)
            {
                return null;
            }

            var path = _tree.AuditPath(index);

            // The path of the levels is checked with the algorithm of the verifier itself (RFC 9162 §2.1.3.2): a path that would not verify is never given.
            if (!MerkleTree.VerifyInclusion(_tree.Leaf(index), index, _leaves.Count, path, _tree.Root))
            {
                throw new InvalidOperationException("The audit path of a leaf does not give the root of its tree.");
            }

            var anchor = _day._anchor;
            return new ProofV1(
                anchor.TenantId.Value,
                anchor.AnchorDate,
                _day._employers[_employerIndex].Employer,
                _leaves[index],
                index,
                _leaves.Count,
                path,
                _employerIndex,
                _day._tenantLeaves.Count,
                _tenantPath,
                anchor.AnchorSha256);
        }
    }
}

/// <summary>
/// The levels of the RFC 6962 tree of a list of leaf hashes, computed once: level 0 holds the leaves, and each level pairs the nodes of the one below from
/// the left, carrying an unpaired last node up as it is, which gives the tree of <see cref="MerkleTree"/> (its left subtree is the largest power of 2).
/// Each audit path is then read in O(log n), where <see cref="MerkleTree.AuditPath"/> recomputes the subtrees for each leaf: the package proves hundreds
/// of workers of the same employer on the same day.
/// </summary>
internal sealed class MerkleLevels
{
    private readonly List<byte[][]> _levels;

    private MerkleLevels(List<byte[][]> levels) => _levels = levels;

    /// <summary>The root of the tree.</summary>
    public byte[] Root => _levels[^1][0];

    /// <summary>The tree of these leaf hashes, in this order.</summary>
    /// <param name="leafHashes">At least one hash.</param>
    public static MerkleLevels Build(IReadOnlyList<byte[]> leafHashes)
    {
        ArgumentNullException.ThrowIfNull(leafHashes);
        if (leafHashes.Count == 0)
        {
            throw new ArgumentException("A tree of an employer has at least one leaf.", nameof(leafHashes));
        }

        List<byte[][]> levels = [[.. leafHashes]];
        while (levels[^1].Length > 1)
        {
            var below = levels[^1];
            var level = new byte[(below.Length + 1) / 2][];
            for (var index = 0; index < level.Length; index++)
            {
                var left = 2 * index;
                level[index] = left + 1 < below.Length ? MerkleTree.NodeHash(below[left], below[left + 1]) : below[left];
            }

            levels.Add(level);
        }

        return new MerkleLevels(levels);
    }

    /// <summary>The hash of leaf <paramref name="index"/>.</summary>
    public byte[] Leaf(int index) => _levels[0][index];

    /// <summary>The audit path (RFC 6962 §2.1.1) of leaf <paramref name="index"/>, from the leaf up to the root.</summary>
    public IReadOnlyList<byte[]> AuditPath(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _levels[0].Length);
        var path = new List<byte[]>();
        for (var depth = 0; depth < _levels.Count - 1; depth++)
        {
            var level = _levels[depth];
            var sibling = index ^ 1;
            if (sibling < level.Length)
            {
                path.Add(level[sibling]);
            }

            index /= 2;
        }

        return path;
    }
}
