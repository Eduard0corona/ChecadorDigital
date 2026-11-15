namespace Jornada.ArchitectureTests.Support;

/// <summary>
/// The shape of a module assembly name (05 §3.3): <c>Jornada.Modules.{X}</c> is the module and <c>Jornada.Modules.{X}.Contracts</c> its
/// contracts. The rules recognise a module by this name, so fixtures named the same way are treated exactly like real modules. The prefix
/// and the suffix are matched ignoring case (a project file or an assembly reference written <c>jornada.modules.x</c> resolves to the same
/// project on a case-insensitive file system, so it must be recognised as a module too); the name of the module keeps the case it has.
/// </summary>
internal readonly record struct ModuleAssemblyName(string Module, bool IsContracts)
{
    private const string Prefix = "Jornada.Modules.";
    private const string ContractsSuffix = ".Contracts";

    /// <summary>The assembly name of the module's implementation (<c>Jornada.Modules.{X}</c>).</summary>
    public string ImplementationName => Prefix + Module;

    /// <summary>The assembly name of the module's contracts (<c>Jornada.Modules.{X}.Contracts</c>).</summary>
    public string ContractsName => Prefix + Module + ContractsSuffix;

    /// <summary>Parses an assembly simple name; false when it is not a module or contracts assembly.</summary>
    public static bool TryParse(string? assemblyName, out ModuleAssemblyName parsed)
    {
        parsed = default;
        if (assemblyName is null || !assemblyName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = assemblyName[Prefix.Length..];
        var isContracts = rest.EndsWith(ContractsSuffix, StringComparison.OrdinalIgnoreCase);
        var module = isContracts ? rest[..^ContractsSuffix.Length] : rest;
        if (module.Length == 0 || module.Contains('.', StringComparison.Ordinal) || !char.IsLetter(module[0]))
        {
            return false;
        }

        parsed = new ModuleAssemblyName(module, isContracts);
        return true;
    }

    /// <summary>Simple name of an assembly identity: ArchUnitNET reports referenced-only assemblies with their full name.</summary>
    public static string SimpleName(string assemblyNameOrFullName)
    {
        var comma = assemblyNameOrFullName.IndexOf(',', StringComparison.Ordinal);
        return (comma < 0 ? assemblyNameOrFullName : assemblyNameOrFullName[..comma]).Trim();
    }
}
