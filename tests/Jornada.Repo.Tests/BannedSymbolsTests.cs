using System.Text.RegularExpressions;
using System.Xml.Linq;
using Shouldly;

namespace Jornada.Repo.Tests;

/// <summary>
/// Guards the wiring that enforces ADR-015 (no wall-clock APIs) and 05 §3.4 rule 5 (no FromSqlRaw) at compile time.
/// The proof by effect is <see cref="BannedSymbolsEnforcementTests"/> (every project must fail to compile, in Debug and
/// Release, when it reads the wall clock, and no suppression in source may silence RS0030, read from the compiler's SARIF
/// log). These static checks give faster, clearer messages for the usual ways of breaking the wiring and cover what the
/// proof by effect cannot see: an analyzer config that only applies to a subfolder (<c>root = true</c> outside the
/// repository root) with a severity that keeps the compiler from computing the diagnostic.
/// </summary>
public partial class BannedSymbolsTests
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

    [Fact]
    public void No_build_file_or_analyzer_config_can_silence_rs0030_or_remove_the_analyzer()
    {
        var offenders = new List<string>();
        foreach (var path in RepoBuildFiles.All())
        {
            var relative = Path.GetRelativePath(RepoRoot.Directory, path);
            offenders.AddRange(FindRs0030Bypasses(XDocument.Load(path)).Select(reason => $"{relative}: {reason}"));
        }

        foreach (var path in RepoBuildFiles.AnalyzerConfigs())
        {
            var relative = Path.GetRelativePath(RepoRoot.Directory, path).Replace('\\', '/');
            offenders.AddRange(FindAnalyzerConfigBypasses(relative, File.ReadAllLines(path)).Select(reason => $"{relative}: {reason}"));
        }


        offenders.ShouldBeEmpty("RS0030 (símbolos prohibidos, ADR-015) no puede silenciarse ni degradarse");
    }

    [Fact]
    public void Rs0030_bypass_detector_flags_nowarn_warnings_not_as_errors_and_analyzer_removal()
    {
        var project = XDocument.Parse(
            """
            <Project>
              <PropertyGroup>
                <NoWarn>$(NoWarn);CA1822;rs0030</NoWarn>
                <WarningsNotAsErrors>RS0030</WarningsNotAsErrors>
                <GlobalAnalyzerConfigFiles>x.globalconfig</GlobalAnalyzerConfigFiles>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Remove="Microsoft.CodeAnalysis.BannedApiAnalyzers" />
                <PackageReference Update="Microsoft.CodeAnalysis.BannedApiAnalyzers" PrivateAssets="all" />
              </ItemGroup>
            </Project>
            """);

        FindRs0030Bypasses(project).Count.ShouldBe(4);
        FindRs0030Bypasses(XDocument.Parse("<Project><PropertyGroup><NoWarn>CA1822</NoWarn></PropertyGroup></Project>")).ShouldBeEmpty();
    }

    private const string BannedApiRuleId = "RS0030";

    [Theory]
    [InlineData("src/Modulo/.editorconfig", "root = true")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_analyzer_diagnostic.category-ApiDesign.severity = none")]
    [InlineData("tests/X/.editorconfig", "dotnet_analyzer_diagnostic.severity = warning")]
    [InlineData("x.globalconfig", "dotnet_diagnostic." + BannedApiRuleId + ".severity = silent")]
    [InlineData(".editorconfig", "dotnet_analyzer_diagnostic.category-apidesign.severity=suggestion")]
    // Roslyn también acepta ':' como separador y quita el comentario final.
    [InlineData("src/Modulo/Sub/.editorconfig", "dotnet_diagnostic." + BannedApiRuleId + ".severity: none")]
    [InlineData("src/Modulo/Sub/.editorconfig", "dotnet_analyzer_diagnostic.category-ApiDesign.severity: none")]
    [InlineData("src/Modulo/Sub/.editorconfig", "root = true # aislar")]
    [InlineData("src/Modulo/Sub/.editorconfig", "root: true ; aislar")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_diagnostic." + BannedApiRuleId + ".severity = none # temporal")]
    public void Analyzer_config_detector_flags_root_outside_the_repo_root_and_downgrades(string path, string line)
    {
        FindAnalyzerConfigBypasses(path, ["[*.cs]", line]).ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData(".editorconfig", "root = true")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_analyzer_diagnostic.category-Performance.severity = none")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_diagnostic." + BannedApiRuleId + ".severity = error")]
    [InlineData("src/Modulo/.editorconfig", "# root = true")]
    [InlineData("src/Modulo/.editorconfig", "; root = true")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_diagnostic." + BannedApiRuleId + ".severity = error # se mantiene")]
    [InlineData("src/Modulo/.editorconfig", "root = false")]
    public void Analyzer_config_detector_accepts_the_repo_root_and_other_categories(string path, string line)
    {
        FindAnalyzerConfigBypasses(path, ["[*.cs]", line]).ShouldBeEmpty();
    }

    /// <summary>
    /// Ways to silence RS0030 in an .editorconfig/.globalconfig: a non-error severity for RS0030, for its category
    /// (ApiDesign) or for every analyzer, and <c>root = true</c> outside the repository root (it cuts the inheritance of
    /// <c>dotnet_diagnostic.RS0030.severity = error</c> for that subfolder).
    /// </summary>
    private static IEnumerable<string> FindAnalyzerConfigBypasses(string relativePath, IEnumerable<string> lines)
    {
        var isEditorconfig = Path.GetFileName(relativePath).Equals(".editorconfig", StringComparison.OrdinalIgnoreCase);
        var isRepoRoot = relativePath.Equals(".editorconfig", StringComparison.OrdinalIgnoreCase);
        string[] severityKeys =
        [
            $"dotnet_diagnostic.{BannedApiRuleId}.severity",
            "dotnet_analyzer_diagnostic.category-ApiDesign.severity",
            "dotnet_analyzer_diagnostic.severity",
        ];
        foreach (var raw in lines)
        {
            // Misma lectura que Roslyn (AnalyzerConfig): separador '=' o ':', y sin el comentario final '#'/';'.
            var property = AnalyzerConfigProperty().Match(raw);
            if (AnalyzerConfigComment().IsMatch(raw) || !property.Success)
            {
                continue;
            }

            var key = property.Groups["key"].Value;
            var value = property.Groups["value"].Value;
            if (isEditorconfig && !isRepoRoot && key.Equals("root", StringComparison.OrdinalIgnoreCase)
                && value.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                yield return "root = true fuera de la raíz corta la herencia de la severidad error de RS0030";
            }

            if (severityKeys.Any(k => k.Equals(key, StringComparison.OrdinalIgnoreCase))
                && !value.Equals("error", StringComparison.OrdinalIgnoreCase))
            {
                yield return $"{key} = {value} degrada RS0030";
            }
        }
    }

    // Expresiones de Roslyn para los archivos de configuración de analizadores (AnalyzerConfig.cs).
    [GeneratedRegex(@"^\s*(?<key>[\w\.\-_]+)\s*[=:]\s*(?<value>.*?)\s*([#;].*)?$")]
    private static partial Regex AnalyzerConfigProperty();

    [GeneratedRegex(@"^\s*[#;]")]
    private static partial Regex AnalyzerConfigComment();

    private static List<string> FindRs0030Bypasses(XDocument document)
    {
        var found = new List<string>();
        foreach (var element in document.Descendants())
        {
            var kind = element.Name.LocalName;
            var mentionsRs0030 = element.Value.Contains("RS0030", StringComparison.OrdinalIgnoreCase);
            if ((kind.Equals("NoWarn", StringComparison.OrdinalIgnoreCase) || kind.Equals("WarningsNotAsErrors", StringComparison.OrdinalIgnoreCase))
                && mentionsRs0030)
            {
                found.Add($"<{kind}> menciona RS0030");
            }

            if (kind.Equals("GlobalAnalyzerConfigFiles", StringComparison.OrdinalIgnoreCase))
            {
                found.Add("<GlobalAnalyzerConfigFiles> puede degradar RS0030; usa .editorconfig");
            }

            var remove = element.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("Remove", StringComparison.OrdinalIgnoreCase))?.Value;
            if (kind.Equals("PackageReference", StringComparison.OrdinalIgnoreCase)
                && remove is not null && remove.Contains("BannedApiAnalyzers", StringComparison.OrdinalIgnoreCase))
            {
                found.Add("quita Microsoft.CodeAnalysis.BannedApiAnalyzers");
            }
        }

        return found;
    }

    private static void AssertRs0030IsNeverDowngraded(IEnumerable<string> lines)
    {
        var overrides = lines
            .Where(l => l.StartsWith("dotnet_diagnostic.RS0030.severity", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[(l.IndexOf('=', StringComparison.Ordinal) + 1)..].Trim());
        overrides.ShouldAllBe(v => v == "error", "RS0030 no puede degradarse en ningún bloque del .editorconfig");
    }
}
