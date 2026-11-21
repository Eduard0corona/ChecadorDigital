using Shouldly;

namespace Jornada.Repo.Tests;

/// <summary>
/// Guards the wiring that enforces ADR-015 (no wall-clock APIs) and 05 §3.4 rule 5 (no FromSqlRaw) at compile time.
/// The real proof is that a file using DateTime.UtcNow breaks the build; these tests keep the wiring from being removed.
/// </summary>
public class BannedSymbolsTests
{
    [Theory]
    [InlineData("P:System.DateTime.Now;")]
    [InlineData("P:System.DateTime.UtcNow;")]
    [InlineData("P:System.DateTime.Today;")]
    [InlineData("P:System.DateTimeOffset.Now;")]
    [InlineData("P:System.DateTimeOffset.UtcNow;")]
    [InlineData("RelationalQueryableExtensions.FromSqlRaw``1(")]
    public void Banned_symbols_file_forbids_wall_clock_apis_and_raw_sql(string expectedEntryPrefix)
    {
        var entries = File.ReadAllLines(RepoRoot.PathOf("BannedSymbols.txt"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal))
            .ToList();

        entries.ShouldContain(
            entry => entry.Contains(expectedEntryPrefix, StringComparison.Ordinal),
            $"BannedSymbols.txt debe prohibir {expectedEntryPrefix}");
    }

    [Fact]
    public void Directory_build_props_wires_banned_api_analyzers_and_the_symbols_file()
    {
        var props = MsBuildXml.Load(RepoRoot.PathOf("Directory.Build.props"));

        MsBuildXml.Elements(props, "PackageReference")
            .Select(e => (string?)e.Attribute("Include"))
            .ShouldContain("Microsoft.CodeAnalysis.BannedApiAnalyzers");
        MsBuildXml.Elements(props, "AdditionalFiles")
            .Select(e => (string?)e.Attribute("Include"))
            .ShouldContain(include => include != null && include.EndsWith("BannedSymbols.txt", StringComparison.Ordinal));
    }

    [Fact]
    public void Editorconfig_keeps_banned_api_violations_as_errors()
    {
        var lines = File.ReadAllLines(RepoRoot.PathOf(".editorconfig")).Select(line => line.Trim());

        lines.ShouldContain("dotnet_diagnostic.RS0030.severity = error");
        AssertRs0030IsNeverDowngraded(lines);
    }

    [Theory]
    [InlineData("dotnet_diagnostic.RS0030.severity = none")]
    [InlineData("dotnet_diagnostic.rs0030.severity=warning")]
    [InlineData("dotnet_diagnostic.RS0030.severity = suggestion")]
    public void Rs0030_downgrade_detector_flags_any_non_error_override(string line)
    {
        Should.Throw<ShouldAssertException>(() => AssertRs0030IsNeverDowngraded(["dotnet_diagnostic.RS0030.severity = error", line]));
    }

    private static void AssertRs0030IsNeverDowngraded(IEnumerable<string> lines)
    {
        var overrides = lines
            .Where(l => l.StartsWith("dotnet_diagnostic.RS0030.severity", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[(l.IndexOf('=', StringComparison.Ordinal) + 1)..].Trim());
        overrides.ShouldAllBe(v => v == "error", "RS0030 no puede degradarse en ningún bloque del .editorconfig");
    }
}
