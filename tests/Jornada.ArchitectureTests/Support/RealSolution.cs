using System.Reflection;
using Jornada.ArchitectureTests.Rules;

namespace Jornada.ArchitectureTests.Support;

/// <summary>
/// The compiled assemblies of the real solution: one per project under <c>src/**</c> (modules, contracts, building blocks and hosts).
/// The list comes from the project files, so a project added later is covered without touching the tests; the assemblies are loaded
/// by name from the build output (this test project references every one through a glob).
/// </summary>
internal static class RealSolution
{
    private static readonly Lazy<IReadOnlyList<SourceProject>> LazyProjects = new(ReadProjects);

    private static readonly Lazy<ArchitectureSubject> LazySubject =
        new(() => new ArchitectureSubject(LazyProjects.Value.Select(project => LoadAssembly(project.AssemblyName))));

    private static readonly Lazy<AssemblyGraph> LazyGraph =
        new(() => AssemblyGraph.FromAssemblies(Subject.Assemblies, AppContext.BaseDirectory));

    /// <summary>The projects of <c>src/**</c> (assembly name and path of the project file), in the order of their names.</summary>
    public static IReadOnlyList<SourceProject> Projects => LazyProjects.Value;

    /// <summary>Simple names of the assemblies of <c>src/**</c>, from their project files.</summary>
    public static IReadOnlyList<string> ProjectNames => [.. Projects.Select(project => project.AssemblyName)];

    /// <summary>The real solution as the rules see it.</summary>
    public static ArchitectureSubject Subject => LazySubject.Value;

    /// <summary>The assembly reference graph of the real solution (first-party assemblies and everything they pull in).</summary>
    public static AssemblyGraph Graph => LazyGraph.Value;

    private static List<SourceProject> ReadProjects() =>
    [
        .. RepoFiles.Walk(RepoRoot.PathOf("src"), [".csproj"])
            .Select(SourceProject.FromFile)
            .OrderBy(project => project.AssemblyName, StringComparer.Ordinal),
    ];

    private static Assembly LoadAssembly(string name)
    {
        try
        {
            return Assembly.Load(new AssemblyName(name));
        }
        catch (FileNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"The assembly {name} (a project under src/) is not next to the architecture tests. Jornada.ArchitectureTests references every project "
                + "of src/** with a glob; check that the project builds and that it is not excluded.",
                exception);
        }
    }
}
