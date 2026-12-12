using System.Text.RegularExpressions;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>
    /// Folder = namespace in the projects of modules (05 §3.3). Rule 2 finds <c>Domain/</c> by the namespace <c>{assembly}.Domain.</c> and rule 7
    /// finds the integration events by <c>{assembly}.IntegrationEvents</c>; a file under <c>Domain/</c> that declares another namespace would
    /// escape rule 2, and one outside <c>IntegrationEvents/</c> would escape rule 7. So in every <c>.cs</c> file of a module or contracts project the
    /// namespace must be the name of the assembly followed by the folders of the file (what the IDE0130 style rule asks for, but verified here
    /// on the sources so that it does not depend on analyzer severities, a <c>#pragma</c> or a <c>NoWarn</c>).
    /// SUPUESTO: the assembly name is the root namespace, whatever <c>RootNamespace</c> says (the repository names every project after its assembly and
    /// the module projects set <c>RootNamespace</c> to that name); a module that changed it would fail this rule, which is the stricter reading.
    /// The rule reads text (comments and string literals are removed, then <c>namespace X;</c> and <c>namespace X {</c> are matched); it is not a C# parser.
    /// </summary>
    /// <param name="projects">The projects to inspect; those that are not a module or a contracts project are ignored.</param>
    public static IReadOnlyList<string> FolderNamespace(IEnumerable<SourceProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        var violations = new List<string>();
        foreach (var project in projects.Where(p => ModuleAssemblyName.TryParse(p.AssemblyName, out _)))
        {
            var projectDirectory = project.DirectoryPath;
            foreach (var file in CompiledSourceFiles(projectDirectory))
            {
                var pathInProject = Path.GetRelativePath(projectDirectory, file).Replace('\\', '/');
                violations.AddRange(FolderNamespaceOfSource(project.AssemblyName, pathInProject, File.ReadAllText(file)));
            }
        }

        return Normalize(violations);
    }

    /// <summary>
    /// The <c>.cs</c> files that Microsoft.NET.Sdk compiles by default in a project folder: all of them except those under <c>bin/</c> and <c>obj/</c> at the root
    /// of the project (<c>BaseOutputPath</c>, <c>BaseIntermediateOutputPath</c>) and under a folder whose name starts with a dot (<c>DefaultItemExcludes</c>). Not
    /// <see cref="RepoFiles.Walk"/>, which skips <c>bin</c>, <c>obj</c>, <c>TestResults</c> and <c>node_modules</c> at any depth: a <c>Domain/TestResults/X.cs</c> is
    /// compiled, and a walker that skipped it would let it declare another namespace unseen.
    /// </summary>
    internal static IEnumerable<string> CompiledSourceFiles(string projectDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectDirectory);
        foreach (var file in Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories))
        {
            var segments = Path.GetRelativePath(projectDirectory, file).Replace('\\', '/').Split('/');
            var folders = segments[..^1];
            if (folders.Length > 0 && folders[0] is "bin" or "obj")
            {
                continue;
            }

            if (folders.Any(folder => folder.StartsWith('.')))
            {
                continue;
            }

            yield return file;
        }
    }

    /// <summary>The same rule on the text of one file.</summary>
    /// <param name="assemblyName">Assembly name of the project (its root namespace).</param>
    /// <param name="pathInProject">Path of the file inside the project folder, with <c>/</c> separators (<c>Domain/Widget.cs</c>).</param>
    /// <param name="source">The text of the file.</param>
    public static IReadOnlyList<string> FolderNamespaceOfSource(string assemblyName, string pathInProject, string source)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);
        ArgumentNullException.ThrowIfNull(pathInProject);
        ArgumentNullException.ThrowIfNull(source);

        var folders = pathInProject.Split('/')[..^1];
        var expected = string.Join('.', [assemblyName, .. folders.Select(NamespaceSegment)]);
        var code = NonCodeRegex().Replace(source, " ");
        // C# allows spaces around the dots of a name (namespace Jornada .Modules.X); they are removed before the comparison.
        var declared = NamespaceDeclarationRegex().Matches(code).Select(m => WhitespaceRegex().Replace(m.Groups[1].Value, string.Empty)).ToList();

        if (declared.Count == 0)
        {
            return TypeDeclarationRegex().IsMatch(code)
                ? [$"R2 [folder = namespace] {assemblyName}/{pathInProject} declares types but no namespace; it must declare {expected} (05 §3.3: folder and namespace agree, so rules 2 and 7 find their layers by namespace)."]
                : [];
        }

        return Normalize(
            declared.Where(ns => !string.Equals(ns, expected, StringComparison.Ordinal))
                .Select(ns => $"R2 [folder = namespace] {assemblyName}/{pathInProject} declares namespace {ns} but its folder implies {expected} "
                    + "(05 §3.3: folder and namespace agree, so rules 2 and 7 find their layers by namespace)."));
    }

    /// <summary>A folder name as the namespace segment the compiler and the IDE derive from it (invalid identifier characters become <c>_</c>).</summary>
    private static string NamespaceSegment(string folder) =>
        string.Create(folder.Length, folder, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = char.IsLetterOrDigit(source[i]) || source[i] is '_' or '.' ? source[i] : '_';
            }
        });

    // Comments, string literals (regular, verbatim, interpolated and raw) and character literals: the first one that starts wins, so a
    // "//" inside a string is not a comment and a "namespace" inside a comment or a string is not a declaration.
    [GeneratedRegex(""""//[^\r\n]*|/\*[\s\S]*?\*/|\$*"""[\s\S]*?"""|[@$]{1,2}"(?:""|[^"])*"|\$?"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])+'"""")]
    private static partial Regex NonCodeRegex();

    // Comments and literals are gone, so "namespace" in what is left is the keyword wherever it is, whatever token comes before it (the start of a line, ';', the
    // closing brace of a first block-scoped namespace, the ']' of a global attribute on the same line...): only a longer identifier ("mynamespace"), a verbatim
    // identifier ("@namespace") or a member access is not one. Its name may have spaces around the dots.
    [GeneratedRegex(@"(?<![A-Za-z0-9_@.])namespace\s+([A-Za-z_][A-Za-z0-9_]*(?:\s*\.\s*[A-Za-z_][A-Za-z0-9_]*)*)\s*[;{]")]
    private static partial Regex NamespaceDeclarationRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\b(?:class|struct|interface|enum|record|delegate)\b\s+[A-Za-z_@]")]
    private static partial Regex TypeDeclarationRegex();
}
