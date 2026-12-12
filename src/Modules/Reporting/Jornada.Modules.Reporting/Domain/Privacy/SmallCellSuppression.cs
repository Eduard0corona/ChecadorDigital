namespace Jornada.Modules.Reporting.Domain.Privacy;

/// <summary>A cell of an aggregated table (D40, 04 §8.3): its row, its column and how many distinct people it counts.</summary>
/// <param name="Row">The key of its row (a unit, for example a work site).</param>
/// <param name="Column">The key of its column (a category, a period or a total).</param>
/// <param name="People">The distinct people the cell counts, not its value: a cell of minutes still protects the people behind it.</param>
/// <param name="Sensitive">Whether it involves health (incapacities), statutory leaves or suspensions, whose threshold is 10.</param>
internal sealed record SuppressionCell(string Row, string Column, int People, bool Sensitive = false);

/// <summary>Why a cell is not shown.</summary>
internal enum SuppressionReason
{
    /// <summary>It counts fewer people than its threshold: shown as "&lt; k" or "Grupo muy pequeño para mostrar".</summary>
    Primary,

    /// <summary>It is large enough, but hidden so that a primary cell of its row or column cannot be worked out from the others.</summary>
    Complementary,
}

/// <summary>A cell that is not shown.</summary>
/// <param name="Row">The key of its row.</param>
/// <param name="Column">The key of its column.</param>
/// <param name="Reason">Why.</param>
/// <param name="Threshold">The <c>k</c> it did not reach, for "&lt; k"; null for a complementary cell, which is not small.</param>
internal sealed record SuppressedCell(string Row, string Column, SuppressionReason Reason, int? Threshold);

/// <summary>The cells of a table that are not shown, in the order they were suppressed.</summary>
internal sealed class SuppressionResult
{
    private readonly Dictionary<(string Row, string Column), SuppressedCell> _cells;

    internal SuppressionResult(IReadOnlyList<SuppressedCell> suppressed)
    {
        Suppressed = suppressed;
        _cells = suppressed.ToDictionary(static cell => (cell.Row, cell.Column));
    }

    /// <summary>The suppressed cells, primary first.</summary>
    public IReadOnlyList<SuppressedCell> Suppressed { get; }

    /// <summary>The cell of <paramref name="row"/> and <paramref name="column"/> if it is suppressed; null if it is shown.</summary>
    public SuppressedCell? Find(string row, string column) => _cells.GetValueOrDefault((row, column));

    /// <summary>Whether the cell of <paramref name="row"/> and <paramref name="column"/> is suppressed.</summary>
    public bool IsSuppressed(string row, string column) => _cells.ContainsKey((row, column));
}

/// <summary>
/// The minimum aggregation for the direction (<c>ExecutiveViewer</c>, D40, 04 §8.3, PRV-038): every cell with fewer than <c>k</c> distinct people is
/// suppressed, and if a row or a column is left with exactly one suppressed cell, the next smallest cell of that row or column is suppressed too, until
/// no row or column has a lonely suppressed cell.
/// </summary>
/// <remarks>
/// SUPUESTO: <c>k = max(5, Reports.min_cell_size)</c> and, for a sensitive cell, <c>max(10, Reports.min_cell_size)</c>: the policy only raises the floors of
/// D40, which are decisions of privacy, not legal parameters. A cell of 0 people is suppressed too (04: "menos de k"). A total that a table shows goes in as
/// one more column (or row), so the complementary suppression protects it as well; the ties of "the next smallest" go by key, ordinal.
/// </remarks>
internal static class SmallCellSuppression
{
    /// <summary>The floor of <c>k</c> that D40 fixes; <c>Reports.min_cell_size</c> can only raise it.</summary>
    public const int MinimumCellSize = 5;

    /// <summary>The floor of <c>k</c> for health, statutory leaves and suspensions (D40, 04 §8.3).</summary>
    public const int SensitiveMinimumCellSize = 10;

    /// <summary>The <c>k</c> of a cell.</summary>
    /// <param name="minCellSize"><c>Reports.min_cell_size</c> of the tenant.</param>
    /// <param name="sensitive">Whether the cell involves health, statutory leaves or suspensions.</param>
    public static int ThresholdFor(int minCellSize, bool sensitive) => Math.Max(sensitive ? SensitiveMinimumCellSize : MinimumCellSize, minCellSize);

    /// <summary>The cells of <paramref name="cells"/> that are not shown.</summary>
    /// <param name="cells">Every cell of the table, each (row, column) once.</param>
    /// <param name="minCellSize"><c>Reports.min_cell_size</c> of the tenant.</param>
    /// <exception cref="ArgumentException">A (row, column) repeats, or a cell counts fewer than 0 people.</exception>
    public static SuppressionResult Apply(IEnumerable<SuppressionCell> cells, int minCellSize)
    {
        ArgumentNullException.ThrowIfNull(cells);

        var table = cells.ToList();
        var keys = new HashSet<(string, string)>();
        foreach (var cell in table)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(cell.People, nameof(cells));
            if (!keys.Add((cell.Row, cell.Column)))
            {
                throw new ArgumentException($"The cell of row {cell.Row} and column {cell.Column} repeats.", nameof(cells));
            }
        }

        var suppressed = new List<SuppressedCell>();
        var hidden = new HashSet<SuppressionCell>(ReferenceEqualityComparer.Instance);
        foreach (var cell in table)
        {
            var threshold = ThresholdFor(minCellSize, cell.Sensitive);
            if (cell.People < threshold)
            {
                hidden.Add(cell);
                suppressed.Add(new SuppressedCell(cell.Row, cell.Column, SuppressionReason.Primary, threshold));
            }
        }

        var lines = table.GroupBy(static cell => cell.Row, StringComparer.Ordinal).OrderBy(static line => line.Key, StringComparer.Ordinal)
            .Select(static line => line.OrderBy(static cell => cell.Column, StringComparer.Ordinal).ToList())
            .Concat(table.GroupBy(static cell => cell.Column, StringComparer.Ordinal).OrderBy(static line => line.Key, StringComparer.Ordinal)
                .Select(static line => line.OrderBy(static cell => cell.Row, StringComparer.Ordinal).ToList()))
            .ToList();

        bool changed;
        do
        {
            changed = false;
            foreach (var line in lines)
            {
                if (line.Count(hidden.Contains) != 1)
                {
                    continue;
                }

                // The line is ordered by its other key, so the first of the smallest is the tie-break by key.
                var next = line.Where(cell => !hidden.Contains(cell)).OrderBy(static cell => cell.People).FirstOrDefault();
                if (next is not null)
                {
                    hidden.Add(next);
                    suppressed.Add(new SuppressedCell(next.Row, next.Column, SuppressionReason.Complementary, null));
                    changed = true;
                }
            }
        }
        while (changed);

        return new SuppressionResult(suppressed);
    }
}
