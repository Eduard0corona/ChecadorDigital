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
            foreach (var file in RepoFiles.Walk(projectDirectory, [".cs"]))
            {
                var pathInProject = Path.GetRelativePath(projectDirectory, file).Replace('\\', '/');
                violations.AddRange(FolderNamespaceOfSource(project.AssemblyName, pathInProject, File.ReadAllText(file)));
            }
        }

        return Normalize(violations);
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
        var declared = NamespaceDeclarationRegex().Matches(code).Select(m => m.Groups[1].Value).ToList();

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

    [GeneratedRegex(@"^[ \t]*namespace[ \t\r\n]+([A-Za-z_][A-Za-z0-9_.]*)[ \t\r\n]*[;{]", RegexOptions.Multiline)]
    private static partial Regex NamespaceDeclarationRegex();

    [GeneratedRegex(@"\b(?:class|struct|interface|enum|record|delegate)\b\s+[A-Za-z_@]")]
    private static partial Regex TypeDeclarationRegex();
}
