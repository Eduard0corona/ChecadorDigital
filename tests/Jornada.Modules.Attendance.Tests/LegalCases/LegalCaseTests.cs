using System.Text.RegularExpressions;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using Shouldly;
using YamlDotNet.RepresentationModel;

namespace Jornada.Modules.Attendance.Tests.LegalCases;

/// <summary>
/// The runner of the legal cases (11 §3.2): every <c>tests/fixtures/legal/CP-xx.yaml</c>, and each of its variants, goes through the engine of the
/// workday (BLK-F1-016) and its workday has what 03 §15 expects. A key that a block without merge computes is pending: the runner reports it and does
/// not check it, and once the runner checks that key, a fixture that still has it pending fails (11 §3.2, rule 3).
/// </summary>
public sealed partial class LegalCaseTests
{
    /// <summary>The cases of 03 §15 that BLK-F1-016 closes (TST-001, TST-002 and TST-003, in their part of <c>W_d</c> and classification).</summary>
    private static readonly string[] CasesOfThisBlock = ["CP-01", "CP-02", "CP-03"];

    /// <summary>What the runner checks, by key of what is expected: what the engine of BLK-F1-016 computes.</summary>
    private static readonly Dictionary<string, Action<WorkdayResult, YamlNode, string>> Checks = new(StringComparer.Ordinal)
    {
        ["workdayDate"] = static (result, expected, where) => result.WorkdayDate.ShouldBe(LegalFixture.Date(expected, where), where),
        ["classification"] = static (result, expected, where) => result.WorkdayType.ShouldBe(LegalFixture.Enum<WorkdayType>(expected, where), where),
        ["nightMinutes"] = static (result, expected, where) => WorkdayMinutes.Of(result.Actual.Night).ShouldBe(LegalFixture.Int(expected, where), where),
        ["dailyLimitMinutes"] = static (result, expected, where) => result.DailyLimitMinutes.ShouldBe(LegalFixture.Int(expected, where), where),
        ["scheduledMinutes"] = static (result, expected, where) => result.ScheduledMinutes.ShouldBe(LegalFixture.Int(expected, where), where),
        ["computableBreakMinutes"] = static (result, expected, where) =>
            result.Time.ComputableBreakMinutes.ShouldBe(LegalFixture.Int(expected, where), where),
        ["workedMinutes"] = static (result, expected, where) => result.Time.EffectiveMinutes.ShouldBe(LegalFixture.Int(expected, where), where),
    };

    /// <summary>Every scenario of every fixture: its case and its variant.</summary>
    public static TheoryData<string, string> Scenarios()
    {
        var data = new TheoryData<string, string>();
        foreach (var fixture in LegalFixtures.All())
        {
            foreach (var scenario in fixture.Scenarios)
            {
                data.Add(fixture.Id, scenario.Name);
            }
        }

        return data;
    }

    [Theory]
    [Trait("TST", "TST-001")]
    [Trait("TST", "TST-002")]
    [Trait("TST", "TST-003")]
    [MemberData(nameof(Scenarios))]
    public void The_workday_of_a_legal_case_has_what_03_expects_except_what_is_pending(string id, string scenario)
    {
        var fixture = LegalFixtures.Load(id);
        var legal = fixture.Scenarios.Single(candidate => candidate.Name == scenario);

        // A case of 03 §15 is one workday.
        var results = WorkdayCalculator.Calculate(legal.Inputs, legal.RuleSet);
        results.Count.ShouldBe(1, $"{id} · {scenario}");

        foreach (var (key, expected) in legal.Expect)
        {
            var where = $"{id} · {scenario} · {key}";
            if (fixture.Pending.TryGetValue(key, out var block))
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"{where}: pendiente de {block}");
                continue;
            }

            Checks.ShouldContainKey(key, $"{where}: the runner does not check this key and it is not pending");
            Checks[key](results[0], expected, where);
        }
    }

    [Fact]
    [Trait("TST", "TST-001")]
    [Trait("TST", "TST-002")]
    [Trait("TST", "TST-003")]
    public void The_cases_of_this_block_have_their_fixture()
    {
        var ids = LegalFixtures.All().Select(static fixture => fixture.Id).ToArray();
        CasesOfThisBlock.ShouldBeSubsetOf(ids);
    }

    [Fact]
    public void A_fixture_is_a_case_of_03_with_its_title_and_its_rules_and_comes_from_the_frozen_docs()
    {
        var cases = CasesOf03();
        foreach (var path in LegalFixtures.Paths())
        {
            var fixture = LegalFixture.Load(path);
            Path.GetFileNameWithoutExtension(path).ShouldBe(fixture.Id, path);
            cases.ShouldContainKey(fixture.Id, path);
            fixture.Title.ShouldBe(cases[fixture.Id].Title, path);
            fixture.Rules.ShouldBe(cases[fixture.Id].Rules, path);

            // 11 §3.2, rule 2: the version of the docs; the variable until the owner creates the tag (10 §1, docs/development/ajustes-del-repositorio.md §8).
            fixture.Docs.ShouldBe("{{DOCS_TAG}}", path);
        }
    }

    [Fact]
    public void A_key_of_what_is_expected_is_checked_or_pending_on_another_block_that_has_not_merged()
    {
        foreach (var fixture in LegalFixtures.All())
        {
            var expected = fixture.Scenarios.SelectMany(static scenario => scenario.Expect.Keys).ToHashSet(StringComparer.Ordinal);
            foreach (var key in expected)
            {
                (Checks.ContainsKey(key) || fixture.Pending.ContainsKey(key)).ShouldBeTrue($"{fixture.Id} · {key}: neither checked nor pending");
            }

            foreach (var (key, block) in fixture.Pending)
            {
                // 11 §3.2, rule 3: once the runner checks a key, the block that computes it has merged and the key is no longer pending.
                Checks.ShouldNotContainKey(key, $"{fixture.Id} · {key}: the runner checks it, so it is no longer pending on {block}");
                expected.ShouldContain(key, $"{fixture.Id} · {key}: pending but not expected");
                BlockId().IsMatch(block).ShouldBeTrue($"{fixture.Id} · {key}: '{block}' is not a block");
                block.ShouldNotBe("BLK-F1-016", $"{fixture.Id} · {key}: this block has merged with the runner");
            }
        }
    }

    [Fact]
    public void The_policies_that_only_other_blocks_read_are_of_blocks_that_have_not_merged()
    {
        foreach (var block in LegalFixture.PoliciesOfOtherBlocks.Values)
        {
            BlockId().IsMatch(block).ShouldBeTrue(block);
            block.ShouldNotBe("BLK-F1-016");
        }
    }

    [GeneratedRegex("^BLK-F[0-9]-[0-9]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex BlockId();

    /// <summary>The id, the title and the rules of each case of the table of 03 §15.</summary>
    private static Dictionary<string, (string Title, string[] Rules)> CasesOf03()
    {
        var path = Path.Combine(LegalFixtures.RepositoryRoot(), "docs", "normative", LegalFixtures.NormativeVersion, "specs", "03-reglas-de-negocio.md");
        var cases = new Dictionary<string, (string Title, string[] Rules)>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path).Where(static line => line.StartsWith("| CP-", StringComparison.Ordinal)))
        {
            var cells = line.Split('|').Select(static cell => cell.Trim()).ToArray();
            cases.Add(cells[1], (cells[2], [.. cells[^2].Split(',').Select(static rule => $"RN-{rule.Trim()}")]));
        }

        cases.Count.ShouldBeGreaterThan(30, "the table of 03 §15 was read");
        return cases;
    }
}

/// <summary>Where the fixtures are, and reading them.</summary>
internal static class LegalFixtures
{
    /// <summary>The version of the normative package the fixtures come from.</summary>
    public const string NormativeVersion = "v0.4";

    /// <summary>The root of the repository: the folder of <c>Jornada.slnx</c>.</summary>
    public static string RepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Jornada.slnx")))
        {
            root = root.Parent;
        }

        return root.ShouldNotBeNull().FullName;
    }

    /// <summary>The files of the fixtures, in order of id.</summary>
    public static string[] Paths() =>
        [.. Directory.GetFiles(Path.Combine(RepositoryRoot(), "tests", "fixtures", "legal"), "*.yaml").Order(StringComparer.Ordinal)];

    /// <summary>Every fixture.</summary>
    public static IEnumerable<LegalFixture> All() => Paths().Select(LegalFixture.Load);

    /// <summary>The fixture of a case.</summary>
    public static LegalFixture Load(string id) => LegalFixture.Load(Path.Combine(RepositoryRoot(), "tests", "fixtures", "legal", $"{id}.yaml"));
}
