using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using Jornada.ArchitectureTests.Support;
using Assembly = System.Reflection.Assembly;

namespace Jornada.ArchitectureTests.Rules;

/// <summary>
/// What the architecture rules inspect: a set of compiled assemblies, the ArchUnitNET model of them (built on first use, because most
/// rules read metadata and never need it) and their project files. The real solution and every fixture are described the same way,
/// so a rule cannot tell them apart: that is what lets a fixture prove that the rule really fires.
/// </summary>
internal sealed class ArchitectureSubject
{
    private readonly Lazy<Architecture> architecture;

    public ArchitectureSubject(IEnumerable<Assembly> assemblies)
    {
        Assemblies = [.. assemblies];
        architecture = new Lazy<Architecture>(() => new ArchLoader().LoadAssemblies([.. Assemblies]).Build());
    }

    /// <summary>The assemblies under inspection.</summary>
    public IReadOnlyList<Assembly> Assemblies { get; }

    /// <summary>ArchUnitNET model (types, members and dependencies) of <see cref="Assemblies"/>.</summary>
    public Architecture Architecture => architecture.Value;

    /// <summary>Simple names of the assemblies under inspection.</summary>
    public IEnumerable<string> AssemblyNames => Assemblies.Select(NameOf);

    /// <summary>Simple name of an assembly.</summary>
    public static string NameOf(Assembly assembly) =>
        assembly.GetName().Name ?? throw new InvalidOperationException($"Assembly {assembly.FullName} has no simple name.");

    /// <summary>
    /// The types of the model that belong to the assembly (loaded types only: referenced-only stubs are never returned). Nested and
    /// compiler-generated types are included, with their full name prefixed by the declaring type.
    /// </summary>
    public IEnumerable<IType> TypesOf(string assemblyName) =>
        Architecture.Types.Where(t => !t.IsStub && SimpleAssemblyName(t) == assemblyName);

    /// <summary>Simple assembly name of a type of the model (referenced-only assemblies carry their full name in ArchUnitNET).</summary>
    public static string SimpleAssemblyName(IType type) =>
        type.Assembly is { } assembly ? ModuleAssemblyName.SimpleName(assembly.Name) : string.Empty;
}
