using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    private const string ModuleAssemblyPrefix = "Jornada.Modules.";

    /// <summary>
    /// Closes the world of modules (05 §3.3). Every module rule recognises a module by its assembly name (<c>Jornada.Modules.{X}</c> and
    /// <c>Jornada.Modules.{X}.Contracts</c>, see <see cref="ModuleAssemblyName"/>), so a project that is named like a module but does not
    /// parse (a third <c>Jornada.Modules.{X}.Infrastructure</c>, say) would be exempt from all of them. This rule fails for:
    /// <list type="bullet">
    /// <item>any project whose assembly name starts with <c>Jornada.Modules.</c> and is neither a module nor a contracts assembly;</item>
    /// <item>any project under <paramref name="modulesDirectory"/> whose assembly name is not that of a module or its contracts, or
    /// whose file is not at <c>{modulesDirectory}{X}/{name}/{name}.csproj</c> (the layout of <c>src/Modules/README.md</c>).</item>
    /// </list>
    /// That a module is one of the ten of the table is not checked here: <see cref="ExpectedModules"/> does it for every module that parses.
    /// </summary>
    /// <param name="projects">The projects to inspect (the projects of <c>src/**</c> for the real solution).</param>
    /// <param name="modulesDirectory">Directory that holds the modules, relative to the repository root and ending in <c>/</c> (<c>src/Modules/</c>).</param>
    public static IReadOnlyList<string> ClosedModuleWorld(IEnumerable<SourceProject> projects, string modulesDirectory)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentException.ThrowIfNullOrEmpty(modulesDirectory);
        var violations = new List<string>();
        foreach (var project in projects)
        {
            var name = project.AssemblyName;
            var parses = ModuleAssemblyName.TryParse(name, out var module);
            var isUnderModules = project.RelativePath.StartsWith(modulesDirectory, StringComparison.Ordinal);

            if (!parses && name.StartsWith(ModuleAssemblyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add(
                    $"Module world: {project.RelativePath} builds assembly {name}, which starts with {ModuleAssemblyPrefix} but is neither {ModuleAssemblyPrefix}{{X}} nor "
                    + $"{ModuleAssemblyPrefix}{{X}}.Contracts; the module rules recognise a module by that name, so this project would be exempt from all of them. "
                    + "A layer of a module (Infrastructure, Domain...) is a folder of its project, not a third project (05 §3.3).");
            }
            else if (!parses && isUnderModules)
            {
                violations.Add(
                    $"Module world: {project.RelativePath} is under {modulesDirectory} but builds assembly {name}; every project there is "
                    + $"{ModuleAssemblyPrefix}{{X}} or {ModuleAssemblyPrefix}{{X}}.Contracts (05 §3.3, src/Modules/README.md).");
            }
            else if (parses && isUnderModules)
            {
                var expected = $"{modulesDirectory}{module.Module}/{name}/{name}.csproj";
                if (!string.Equals(project.RelativePath, expected, StringComparison.Ordinal))
                {
                    violations.Add($"Module world: the project of {name} is at {project.RelativePath} but must be at {expected} (src/Modules/README.md).");
                }
            }
        }

        return Normalize(violations);
    }
}
