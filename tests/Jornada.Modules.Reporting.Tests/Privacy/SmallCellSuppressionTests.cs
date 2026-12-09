using Jornada.Modules.Reporting.Domain.Privacy;

namespace Jornada.Modules.Reporting.Tests.Privacy;

/// <summary>
/// The minimum aggregation for the direction (D40, 04 §8.3): <c>k = 5</c>, 10 for health, leaves and suspensions, raised only by
/// <c>Reports.min_cell_size</c>, and the complementary suppression. The branch of <c>k = 10</c> lives here: F1 has no category of health yet (32f).
/// </summary>
public sealed class SmallCellSuppressionTests
{
    [Fact]
    public void An_area_of_4_people_is_less_than_5_an_incapacity_of_7_is_less_than_10_and_their_row_and_column_are_protected()
    {
        // The case of TST-081 in its pure part: a work site with an area of 4 people and an incapacity of 7.
        var cells = new[]
        {
            new SuppressionCell("Centro Norte", "Producción", 40),
            new SuppressionCell("Centro Norte", "Almacén", 4),
            new SuppressionCell("Centro Norte", "Incapacidad", 7, Sensitive: true),
            new SuppressionCell("Centro Sur", "Producción", 30),
            new SuppressionCell("Centro Sur", "Almacén", 12),
            new SuppressionCell("Centro Sur", "Incapacidad", 15, Sensitive: true),
        };

        var result = SmallCellSuppression.Apply(cells, minCellSize: 5);

        result.Find("Centro Norte", "Almacén").ShouldBe(new SuppressedCell("Centro Norte", "Almacén", SuppressionReason.Primary, 5));
        result.Find("Centro Norte", "Incapacidad").ShouldBe(new SuppressedCell("Centro Norte", "Incapacidad", SuppressionReason.Primary, 10));
        // Each column with one suppressed cell hides the other one of the column; "Centro Norte" already has two.
        result.Find("Centro Sur", "Almacén")!.Reason.ShouldBe(SuppressionReason.Complementary);
        result.Find("Centro Sur", "Almacén")!.Threshold.ShouldBeNull();
        result.IsSuppressed("Centro Sur", "Incapacidad").ShouldBeTrue();
        result.IsSuppressed("Centro Norte", "Producción").ShouldBeFalse();
        result.IsSuppressed("Centro Sur", "Producción").ShouldBeFalse();
        NoLineHasALonelySuppressedCell(cells, result);
    }

    [Fact]
    public void A_row_with_one_small_cell_hides_also_the_next_smallest_and_a_total_in_the_table_is_protected_the_same_way()
    {
        var cells = new[]
        {
            new SuppressionCell("Centro", "Lunes", 3),
            new SuppressionCell("Centro", "Martes", 9),
            new SuppressionCell("Centro", "Miércoles", 8),
            new SuppressionCell("Centro", "Total", 20),
        };

        var result = SmallCellSuppression.Apply(cells, minCellSize: 5);

        result.Suppressed.Select(static cell => (cell.Column, cell.Reason)).ShouldBe(
            [("Lunes", SuppressionReason.Primary), ("Miércoles", SuppressionReason.Complementary)]);
    }

    [Fact]
    public void Ties_for_the_next_smallest_go_by_key_and_the_suppression_cascades_until_no_line_has_a_lonely_suppressed_cell()
    {
        var cells = new[]
        {
            new SuppressionCell("A", "x", 2), new SuppressionCell("A", "y", 9), new SuppressionCell("A", "z", 9),
            new SuppressionCell("B", "x", 20), new SuppressionCell("B", "y", 30), new SuppressionCell("B", "z", 6),
        };

        var result = SmallCellSuppression.Apply(cells, minCellSize: 5);

        // Row A hides A·y (9 ties with A·z; y goes first); then column x hides B·x and column y hides B·y, which leaves row B with two.
        result.Suppressed.Select(static cell => (cell.Row, cell.Column, cell.Reason)).ShouldBe(
        [
            ("A", "x", SuppressionReason.Primary),
            ("A", "y", SuppressionReason.Complementary),
            ("B", "x", SuppressionReason.Complementary),
            ("B", "y", SuppressionReason.Complementary),
        ]);
        NoLineHasALonelySuppressedCell(cells, result);
    }

    [Fact]
    public void The_policy_only_raises_k_and_the_floors_of_D40_hold_below_them()
    {
        SmallCellSuppression.ThresholdFor(5, sensitive: false).ShouldBe(5);
        SmallCellSuppression.ThresholdFor(1, sensitive: false).ShouldBe(5);
        SmallCellSuppression.ThresholdFor(8, sensitive: false).ShouldBe(8);
        SmallCellSuppression.ThresholdFor(5, sensitive: true).ShouldBe(10);
        SmallCellSuppression.ThresholdFor(12, sensitive: true).ShouldBe(12);

        var result = SmallCellSuppression.Apply([new SuppressionCell("A", "x", 7), new SuppressionCell("A", "y", 9, Sensitive: true)], minCellSize: 8);

        result.Find("A", "x")!.Threshold.ShouldBe(8);
        result.Find("A", "y")!.Threshold.ShouldBe(10);
    }

    [Fact]
    public void A_cell_of_no_people_is_suppressed_too_and_a_table_without_small_cells_shows_everything()
    {
        SmallCellSuppression.Apply([new SuppressionCell("A", "x", 0), new SuppressionCell("A", "y", 50)], 5).Suppressed.Count.ShouldBe(2);
        SmallCellSuppression.Apply([new SuppressionCell("A", "x", 5), new SuppressionCell("A", "y", 50)], 5).Suppressed.ShouldBeEmpty();
    }

    [Fact]
    public void A_repeated_cell_or_a_negative_count_is_refused()
    {
        Should.Throw<ArgumentException>(() => SmallCellSuppression.Apply([new SuppressionCell("A", "x", 9), new SuppressionCell("A", "x", 9)], 5));
        Should.Throw<ArgumentOutOfRangeException>(() => SmallCellSuppression.Apply([new SuppressionCell("A", "x", -1)], 5));
    }

    [Fact]
    public void Over_random_tables_every_cell_below_its_k_is_suppressed_and_no_line_keeps_a_lonely_suppressed_cell()
    {
        for (var seed = 1; seed <= 100; seed++)
        {
            var random = new Random(seed);
            var cells = (
                from row in Enumerable.Range(0, random.Next(1, 6))
                from column in Enumerable.Range(0, random.Next(1, 6))
                select new SuppressionCell($"r{row}", $"c{column}", random.Next(0, 30), random.Next(5) == 0)).ToList();

            var result = SmallCellSuppression.Apply(cells, minCellSize: 5);

            foreach (var cell in cells.Where(cell => cell.People < SmallCellSuppression.ThresholdFor(5, cell.Sensitive)))
            {
                result.Find(cell.Row, cell.Column)!.Reason.ShouldBe(SuppressionReason.Primary, $"seed {seed}");
            }

            NoLineHasALonelySuppressedCell(cells, result, $"seed {seed}");
        }
    }

    /// <summary>A line (row or column) has no suppressed cell, two or more, or only that cell and nothing else to hide.</summary>
    private static void NoLineHasALonelySuppressedCell(IReadOnlyList<SuppressionCell> cells, SuppressionResult result, string because = "")
    {
        var lines = cells.GroupBy(static cell => "row " + cell.Row).Concat(cells.GroupBy(static cell => "column " + cell.Column));
        foreach (var line in lines)
        {
            var hidden = line.Count(cell => result.IsSuppressed(cell.Row, cell.Column));
            (hidden != 1 || line.Count() == 1).ShouldBeTrue($"{line.Key} {because}");
        }
    }
}
