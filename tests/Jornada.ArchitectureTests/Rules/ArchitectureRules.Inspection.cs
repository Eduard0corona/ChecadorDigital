using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>
    /// What the rules inspect is the list of projects found by walking <c>src/</c> (<see cref="RealSolution.Projects"/>), and that walk skips the folders named <c>bin</c>, <c>obj</c>,
    /// <c>node_modules</c>, <c>TestResults</c>, <c>.vs</c> and <c>.idea</c>: a project in one of them is not read by any rule. This rule compares that list with the projects that
    /// <c>Jornada.slnx</c> (the solution the CI builds and tests) lists under <paramref name="directory"/>, in both directions: a project that the solution lists and the walk did not
    /// find (it would be built and run, and no rule would read it), and a project that the walk found and the solution does not list (it is not part of what the CI builds).
    /// Paths are compared ignoring case, as a case-insensitive file system does.
    /// </summary>
    /// <param name="found">The projects found by the walk of <paramref name="directory"/>.</param>
    /// <param name="solutionProjects">The paths of every project of the solution, relative to the repository root with <c>/</c> separators (<see cref="SolutionFile.Projects"/>).</param>
    /// <param name="directory">The directory that holds the inspected projects, relative to the repository root and ending in <c>/</c> (<c>src/</c>).</param>
    public static IReadOnlyList<string> InspectedProjectsMatchTheSolution(IEnumerable<SourceProject> found, IEnumerable<string> solutionProjects, string directory)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(solutionProjects);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var foundPaths = found.Select(project => project.RelativePath).ToList();
        var listed = solutionProjects.Where(path => path.StartsWith(directory, StringComparison.OrdinalIgnoreCase)).ToList();
        var violations = new List<string>();

        foreach (var path in listed.Where(path => !foundPaths.Contains(path, StringComparer.OrdinalIgnoreCase)))
        {
            violations.Add(
                $"R1 [inspection] {path} is listed in Jornada.slnx under {directory} but the walk of {directory} does not find it (the walk skips the folders bin, obj, node_modules, TestResults, .vs and .idea): "
                + "the CI builds and tests that project and no architecture rule reads it.");
        }

        foreach (var path in foundPaths.Where(path => !listed.Contains(path, StringComparer.OrdinalIgnoreCase)))
        {
            violations.Add(
                $"R1 [inspection] {path} is under {directory} but Jornada.slnx does not list it: the solution is what the CI builds and tests, so a project that is not in it is not part of what the "
                + "rules and the tests are written for; add it to Jornada.slnx.");
        }

        return Normalize(violations);
    }

    /// <summary>
    /// Every project that a project under <c>src/</c> references is one of the projects the rules inspect. The rules read the projects they find under <c>src/</c>; a project referenced
    /// from there that is not one of them (<c>tools/Evil/Evil.csproj</c>, a project in a folder the walk skips such as <c>src/BuildingBlocks/obj/Hidden/Hidden.csproj</c>, a project
    /// outside the repository, one called like a building block but kept somewhere else) is built into the product and no rule reads its code (R5, R8, R9...). The references are
    /// the ones MSBuild resolved (<c>obj/project.assets.json</c>, which also shows wildcards, imports and <c>Directory.Build.props</c>), compared by PATH, because a name says nothing about
    /// where the project is. A project that was not restored fails closed: what it references cannot be read.
    /// </summary>
    /// <param name="projects">The projects under inspection (<see cref="RealSolution.Projects"/>); each one may reference the others and nothing else.</param>
    /// <param name="resolveProjectReferencePaths">
    /// How to read the paths of the projects that MSBuild resolved for a project file, given its absolute path; <c>null</c> when they cannot be read.
    /// Default: <see cref="ProjectAssets.ResolvedProjectReferencePaths"/>. A test passes its own.
    /// </param>
    public static IReadOnlyList<string> ProjectReferencesStayInspected(
        IEnumerable<SourceProject> projects,
        Func<string, IReadOnlyList<string>?>? resolveProjectReferencePaths = null)
    {
        ArgumentNullException.ThrowIfNull(projects);
        var resolve = resolveProjectReferencePaths ?? ProjectAssets.ResolvedProjectReferencePaths;
        var list = projects.ToList();
        var inspected = list.Select(project => project.RelativePath).ToList();
        var violations = new List<string>();
        foreach (var project in list)
        {
            var projectPath = RepoRoot.PathOf(project.RelativePath.Split('/'));
            if (resolve(projectPath) is not { } resolved)
            {
                violations.Add(
                    $"R1 [inspection] {project.RelativePath} has no obj/project.assets.json: the project was not restored, so the projects it references cannot be read and the rule fails closed; "
                    + "run dotnet restore (a build does it) before the tests.");
                continue;
            }

            foreach (var reference in resolved)
            {
                var relative = Path.GetRelativePath(RepoRoot.Directory, reference).Replace('\\', '/');
                if (!inspected.Contains(relative, StringComparer.OrdinalIgnoreCase))
                {
                    violations.Add(
                        $"R1 [inspection] {project.AssemblyName} references the project {relative}, which is not one of the projects that the architecture rules inspect (the projects under src/ that Jornada.slnx lists): "
                        + "its code is built into the product and no rule reads it (R5, R8, R9...). Move it under src/ and list it in Jornada.slnx, or do not reference it.");
                }
            }
        }

        return Normalize(violations);
    }
}
