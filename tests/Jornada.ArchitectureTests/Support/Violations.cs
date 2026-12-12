using Shouldly;

namespace Jornada.ArchitectureTests.Support;

/// <summary>Assertions over the list of violations a rule returns.</summary>
internal static class Violations
{
    /// <summary>Fails with every violation listed when there is any.</summary>
    public static void ShouldBeNone(this IReadOnlyList<string> violations, string rule)
    {
        ArgumentNullException.ThrowIfNull(violations);
        violations.Count.ShouldBe(
            0,
            $"{rule} reported {violations.Count} violation(s):{Environment.NewLine}  - {string.Join($"{Environment.NewLine}  - ", violations)}");
    }

    /// <summary>Fails unless some violation contains every one of the fragments (a violation is a sentence: the fragments pin what it is about).</summary>
    public static void ShouldReport(this IReadOnlyList<string> violations, params string[] fragments)
    {
        ArgumentNullException.ThrowIfNull(violations);
        violations.Any(v => fragments.All(f => v.Contains(f, StringComparison.Ordinal))).ShouldBeTrue(
            $"Expected a violation containing [{string.Join("] [", fragments)}] but the rule reported:{Environment.NewLine}  - "
            + (violations.Count == 0 ? "(nothing)" : string.Join($"{Environment.NewLine}  - ", violations)));
    }

    /// <summary>Fails when some violation contains the fragment (used to prove that a clean part is not reported).</summary>
    public static void ShouldNotReport(this IReadOnlyList<string> violations, string fragment)
    {
        ArgumentNullException.ThrowIfNull(violations);
        var matching = violations.Where(v => v.Contains(fragment, StringComparison.Ordinal)).ToList();
        matching.Count.ShouldBe(
            0,
            $"The rule should not report [{fragment}] but reported:{Environment.NewLine}  - {string.Join($"{Environment.NewLine}  - ", matching)}");
    }
}
