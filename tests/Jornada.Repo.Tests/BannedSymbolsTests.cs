using System.Text.RegularExpressions;
using System.Xml.Linq;
using Shouldly;

namespace Jornada.Repo.Tests;

/// <summary>
/// Guards the wiring that enforces ADR-015 (no wall-clock APIs) and 05 §3.4 rule 5 (no FromSqlRaw) at compile time.
/// The proof by effect is <see cref="BannedSymbolsEnforcementTests"/> (every project must fail to compile, in Debug and
/// Release, when it reads the wall clock). These static checks give faster, clearer messages for the usual ways of
/// breaking the wiring and cover what the proof by effect cannot see: <c>#pragma warning disable</c> and
/// <c>SuppressMessage</c> in source files, and analyzer configs that only apply to a subfolder.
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

        foreach (var path in RepoBuildFiles.CSharpSources())
        {
            var relative = Path.GetRelativePath(RepoRoot.Directory, path).Replace('\\', '/');
            offenders.AddRange(FindSourceSuppressions(File.ReadAllText(path)).Select(reason => $"{relative}: {reason}"));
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

    // Los ejemplos se arman con esta constante para que este archivo no contenga literalmente las supresiones que busca
    // (si no, el barrido del repositorio lo marcaría a él mismo).
    private const string BannedApiRuleId = "RS" + "0030";

    [Theory]
    [InlineData("#pragma warning disable " + BannedApiRuleId)]
    [InlineData("    #pragma warning disable CA1822, " + BannedApiRuleId + " // motivo")]
    [InlineData("#pragma warning disable")]
    [InlineData("[assembly: System.Diagnostics.CodeAnalysis." + SuppressAttribute + "(\"ApiDesign\", \"" + BannedApiRuleId + ":Banned\")]")]
    [InlineData("[" + SuppressAttribute + "(\n    \"ApiDesign\",\n    \"" + BannedApiRuleId + "\")]")]
    [InlineData("[Unconditional" + SuppressAttribute + "(\"x\", \"" + BannedApiRuleId + "\")]")]
    // Forma de GlobalSuppressions.cs de Visual Studio: paréntesis dentro de Target.
    [InlineData("[assembly: " + SuppressAttribute + "(\"ApiDesign\", \"" + BannedApiRuleId + ":Do not use banned APIs\", Justification = \"<Pending>\", Scope = \"member\", Target = \"~M:Ns.C.M(System.Int32)\")]")]
    [InlineData("[" + SuppressAttribute + "(\"ApiDesign\", \"" + BannedApiRuleId + "\", Justification = \"excepción (legado\")]")]
    [InlineData("[" + SuppressAttribute + "(\"x\", \"RS\" + \"0030\")]")]
    [InlineData("[" + SuppressAttribute + "(checkId: \"" + BannedApiRuleId + "\", category: \"x\")]")]
    [InlineData("[" + SuppressAttribute + "(@\"x\", @\"" + BannedApiRuleId + "\")]")]
    // checkId no literal (constante, nameof) o sin cierre: no se puede verificar, falla cerrado.
    [InlineData("[" + SuppressAttribute + "(\"x\", \"\"\"" + BannedApiRuleId + "\"\"\")]")]
    [InlineData("[" + SuppressAttribute + "(\"x\", \"\\u0052S0030\")]")]
    [InlineData("[" + SuppressAttribute + "(\"x\", \"RS\\x30030\")]")]
    [InlineData("[" + SuppressAttribute + "(\"x\", $\"RS{0030}\")]")]
    [InlineData("using S = System.Diagnostics.CodeAnalysis." + SuppressAttribute + "Attribute;\n[S(\"x\", \"" + BannedApiRuleId + "\")]")]
    [InlineData("global using S = System.Diagnostics.CodeAnalysis.Unconditional" + SuppressAttribute + "Attribute;")]
    [InlineData("[" + SuppressAttribute + "(\"x\", Ids.Banned)]")]
    [InlineData("[" + SuppressAttribute + "(\"x\", nameof(Banned))]")]
    [InlineData("[" + SuppressAttribute + "(\"x\", \"CA1822\"")]
    public void Source_suppression_detector_flags_pragmas_and_suppress_message(string source)
    {
        FindSourceSuppressions("namespace X;\n" + source + "\n").ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("#pragma warning disable CA1822")]
    [InlineData("#pragma warning restore " + BannedApiRuleId)]
    [InlineData("[" + SuppressAttribute + "(\"Performance\", \"CA1822\")]")]
    [InlineData("[" + SuppressAttribute + "(\"Performance\", \"CA1822:Mark members as static\", Justification = \"usa (estado)\", Target = \"~M:N.C.M(System.Int32)\")]")]
    [InlineData("[" + SuppressAttribute + "(category: \"Performance\", checkId: \"CA1822\")]")]
    [InlineData("var text = \"#pragma warning disable " + BannedApiRuleId + "\";")]
    public void Source_suppression_detector_accepts_other_rules_and_text(string source)
    {
        FindSourceSuppressions("namespace X;\n" + source + "\n").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("src/Modulo/.editorconfig", "root = true")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_analyzer_diagnostic.category-ApiDesign.severity = none")]
    [InlineData("tests/X/.editorconfig", "dotnet_analyzer_diagnostic.severity = warning")]
    [InlineData("x.globalconfig", "dotnet_diagnostic." + BannedApiRuleId + ".severity = silent")]
    [InlineData(".editorconfig", "dotnet_analyzer_diagnostic.category-apidesign.severity=suggestion")]
    public void Analyzer_config_detector_flags_root_outside_the_repo_root_and_downgrades(string path, string line)
    {
        FindAnalyzerConfigBypasses(path, ["[*.cs]", line]).ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData(".editorconfig", "root = true")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_analyzer_diagnostic.category-Performance.severity = none")]
    [InlineData("src/Modulo/.editorconfig", "dotnet_diagnostic." + BannedApiRuleId + ".severity = error")]
    [InlineData("src/Modulo/.editorconfig", "# root = true")]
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
            var line = raw.Trim();
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (line.StartsWith('#') || line.StartsWith(';') || equals < 0)
            {
                continue;
            }

            var key = line[..equals].Trim();
            var value = line[(equals + 1)..].Trim();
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

    /// <summary>
    /// Suppressions in a source file that silence RS0030 for that file: <c>#pragma warning disable</c> of the rule or of
    /// every warning, and <c>SuppressMessage</c>/<c>UnconditionalSuppressMessage</c> with the rule id.
    /// </summary>
    private static List<string> FindSourceSuppressions(string source)
    {
        var found = new List<string>();
        foreach (Match pragma in PragmaDisable().Matches(source))
        {
            var ids = pragma.Groups["ids"].Value.Split("//", 2)[0].Trim();
            if (ids.Length == 0)
            {
                found.Add($"línea {LineOf(source, pragma.Index)}: #pragma warning disable sin lista apaga también RS0030");
            }
            else if (ids.Contains(BannedApiRuleId, StringComparison.OrdinalIgnoreCase))
            {
                found.Add($"línea {LineOf(source, pragma.Index)}: #pragma warning disable de RS0030");
            }
        }

        foreach (Match alias in SuppressMessageAlias().Matches(source))
        {
            // Con un alias, [S("x", "RS0030")] no lleva el nombre del atributo: no se puede seguir textualmente.
            found.Add($"línea {LineOf(source, alias.Index)}: alias de {SuppressAttribute}Attribute (no se puede verificar)");
        }

        foreach (Match attribute in SuppressMessageStart().Matches(source))
        {
            var line = LineOf(source, attribute.Index);
            var arguments = ReadBalancedArguments(source, attribute.Index + attribute.Length);
            var checkId = arguments is null ? null : CheckIdArgument(arguments);
            if (checkId is null)
            {
                // Sin cierre en la ventana, o un checkId que no es un literal (constante, nameof, interpolación): no se
                // puede probar que no sea RS0030, así que falla cerrado.
                found.Add($"línea {line}: {SuppressAttribute} cuyo checkId no se puede verificar (escríbelo como literal)");
            }
            else if (checkId.Split(':', 2)[0].Trim().Equals(BannedApiRuleId, StringComparison.OrdinalIgnoreCase))
            {
                found.Add($"línea {line}: {SuppressAttribute} con RS0030");
            }
        }

        return found;
    }

    private const int MaxAttributeArguments = 4096;

    /// <summary>
    /// Text between the parenthesis at <paramref name="start"/> - 1 and its matching close, skipping string and char
    /// literals (regular, verbatim and raw), or <c>null</c> if it does not close within <see cref="MaxAttributeArguments"/>.
    /// </summary>
    private static string? ReadBalancedArguments(string source, int start)
    {
        var limit = Math.Min(source.Length, start + MaxAttributeArguments);
        var depth = 1;
        var i = start;
        while (i < limit)
        {
            var c = source[i];
            if (c == '"' || c == '\'')
            {
                i = SkipLiteral(source, i, limit);
                continue;
            }

            if (c == '(')
            {
                depth++;
            }
            else if (c == ')' && --depth == 0)
            {
                return source[start..i];
            }

            i++;
        }

        return null;
    }

    /// <summary>Index just after the string or char literal that starts at <paramref name="i"/>.</summary>
    private static int SkipLiteral(string source, int i, int limit)
    {
        var quote = source[i];
        if (quote == '"' && i + 2 < limit && source[i + 1] == '"' && source[i + 2] == '"')
        {
            var close = source.IndexOf("\"\"\"", i + 3, limit - (i + 3), StringComparison.Ordinal);
            return close < 0 ? limit : close + 3;
        }

        var verbatim = quote == '"' && i > 0 && (source[i - 1] == '@' || (i > 1 && source[i - 2] == '@'));
        var j = i + 1;
        while (j < limit)
        {
            if (verbatim)
            {
                if (source[j] == '"')
                {
                    if (j + 1 < limit && source[j + 1] == '"')
                    {
                        j += 2;
                        continue;
                    }

                    return j + 1;
                }
            }
            else if (source[j] == '\\')
            {
                j += 2;
                continue;
            }
            else if (source[j] == quote)
            {
                return j + 1;
            }

            j++;
        }

        return limit;
    }

    /// <summary>
    /// Value of the <c>checkId</c> argument (named, or the second positional one) when it is a string literal or a
    /// concatenation of literals; <c>null</c> otherwise.
    /// </summary>
    private static string? CheckIdArgument(string arguments)
    {
        var parts = SplitTopLevel(arguments);
        var named = parts.FirstOrDefault(p => CheckIdName().IsMatch(p));
        string? value;
        if (named is not null)
        {
            value = CheckIdName().Replace(named, string.Empty, 1);
        }
        else
        {
            // Los argumentos con nombre de propiedad (Justification = ...) o de parámetro (category: ...) no son posicionales.
            var positional = parts.Where(p => !PropertyOrParameterName().IsMatch(p)).ToList();
            value = positional.Count > 1 ? positional[1] : null;
        }

        if (value is null)
        {
            return null;
        }

        // Solo literales simples (o su concatenación), sin escapes, comillas internas, raw ni interpolación: esas formas
        // pueden escribir RS0030 de maneras que este análisis textual no interpreta, así que fallan cerrado (null).
        if (!PlainLiteralConcatenation().IsMatch(value))
        {
            return null;
        }

        return string.Concat(PlainLiteral().Matches(value).Select(m => m.Groups["text"].Value));
    }

    private static List<string> SplitTopLevel(string arguments)
    {
        var parts = new List<string>();
        var depth = 0;
        var from = 0;
        var i = 0;
        while (i < arguments.Length)
        {
            var c = arguments[i];
            if (c == '"' || c == '\'')
            {
                i = SkipLiteral(arguments, i, arguments.Length);
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}')
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                parts.Add(arguments[from..i].Trim());
                from = i + 1;
            }

            i++;
        }

        parts.Add(arguments[from..].Trim());
        return parts;
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    [GeneratedRegex(@"^[ \t]*#[ \t]*pragma[ \t]+warning[ \t]+disable\b(?<ids>[^\r\n]*)$", RegexOptions.Multiline)]
    private static partial Regex PragmaDisable();

    // El nombre del atributo se arma por partes para que este archivo no contenga el patrón que el barrido busca.
    private const string SuppressAttribute = "Suppress" + "Message";

    [GeneratedRegex(@"(?:Unconditional)?" + SuppressAttribute + @"(?:Attribute)?\s*\(")]
    private static partial Regex SuppressMessageStart();

    [GeneratedRegex(@"^checkId\s*:\s*")]
    private static partial Regex CheckIdName();

    [GeneratedRegex(@"^@?[A-Za-z_][A-Za-z0-9_]*\s*(?:=(?!=)|:)")]
    private static partial Regex PropertyOrParameterName();

    [GeneratedRegex(@"^\s*(?:@?""[^""\\]*""\s*\+\s*)*@?""[^""\\]*""\s*$")]
    private static partial Regex PlainLiteralConcatenation();

    [GeneratedRegex(@"@?""(?<text>[^""\\]*)""")]
    private static partial Regex PlainLiteral();

    [GeneratedRegex(@"\busing\s+[A-Za-z_]\w*\s*=\s*[\w.:]*(?:Unconditional)?" + SuppressAttribute + @"(?:Attribute)?\s*;")]
    private static partial Regex SuppressMessageAlias();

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
