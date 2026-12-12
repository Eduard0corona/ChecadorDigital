using System.Reflection;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>
    /// The shape of the modules (05 §3.3, ADR-001): each module assembly exposes exactly one public type, the static class
    /// <c>{X}Module</c> with <c>Add{X}Module</c>, <c>Map{X}Endpoints</c> and the internal constant <c>Schema</c>; everything else is
    /// <c>internal</c>. Each contracts assembly has the public static marker <c>{X}Contracts</c> (the contracts themselves will be public).
    /// A module of the table of 05 §3.2 must also have the schema of the table.
    /// </summary>
    public static IReadOnlyList<string> ModuleSurface(ArchitectureSubject subject, IReadOnlyList<ExpectedModule> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var violations = new List<string>();
        foreach (var assembly in subject.Assemblies)
        {
            var name = ArchitectureSubject.NameOf(assembly);
            if (!ModuleAssemblyName.TryParse(name, out var module))
            {
                continue;
            }

            if (module.IsContracts)
            {
                CheckContractsMarker(assembly, module, violations);
            }
            else
            {
                CheckModuleSurface(assembly, module, catalog, violations);
            }
        }

        return Normalize(violations);
    }

    /// <summary>
    /// The modules present in the subject against the table of 05 §3.2: exactly the expected ones, each with its two assemblies
    /// (a module is the implementation plus its contracts).
    /// </summary>
    public static IReadOnlyList<string> ExpectedModules(ArchitectureSubject subject, IReadOnlyList<ExpectedModule> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var present = subject.AssemblyNames
            .Select(n => (Ok: ModuleAssemblyName.TryParse(n, out var parsed), Parsed: parsed))
            .Where(p => p.Ok)
            .Select(p => p.Parsed)
            .ToList();
        var violations = new List<string>();
        foreach (var expected in catalog)
        {
            if (!present.Any(p => p.Module == expected.Name && !p.IsContracts))
            {
                violations.Add($"Module {expected.Name} (05 §3.2) has no implementation assembly Jornada.Modules.{expected.Name}.");
            }

            if (!present.Any(p => p.Module == expected.Name && p.IsContracts))
            {
                violations.Add($"Module {expected.Name} (05 §3.2) has no contracts assembly Jornada.Modules.{expected.Name}.Contracts.");
            }
        }

        foreach (var unexpected in present.Select(p => p.Module).Distinct(StringComparer.Ordinal).Where(m => catalog.All(c => c.Name != m)))
        {
            violations.Add($"Module {unexpected} is not in the table of 05 §3.2; a new module starts with a documentation PR (ADR-001, src/Modules/README.md).");
        }

        return Normalize(violations);
    }

    private static void CheckContractsMarker(Assembly assembly, ModuleAssemblyName module, List<string> violations)
    {
        var markerName = $"{module.ContractsName}.{module.Module}Contracts";
        var marker = assembly.GetType(markerName);
        if (marker is not { IsPublic: true, IsAbstract: true, IsSealed: true })
        {
            violations.Add($"{module.ContractsName} has no public static marker class {markerName} (05 §3.3).");
        }
    }

    private static void CheckModuleSurface(Assembly assembly, ModuleAssemblyName module, IReadOnlyList<ExpectedModule> catalog, List<string> violations)
    {
        var name = module.ImplementationName;
        var moduleTypeName = $"{name}.{module.Module}Module";
        foreach (var exported in assembly.GetExportedTypes().Where(t => t.FullName != moduleTypeName))
        {
            violations.Add($"{name} exposes the public type {exported.FullName}; only {moduleTypeName} may be public, everything else is internal (05 §3.3).");
        }

        var moduleType = assembly.GetType(moduleTypeName);
        if (moduleType is not { IsPublic: true, IsAbstract: true, IsSealed: true })
        {
            violations.Add($"{name} has no public static class {moduleTypeName} (05 §3.3).");
            return;
        }

        CheckEntryPoint(moduleType, $"Add{module.Module}Module", "Microsoft.Extensions.DependencyInjection.IServiceCollection", violations);
        CheckEntryPoint(moduleType, $"Map{module.Module}Endpoints", "Microsoft.AspNetCore.Routing.IEndpointRouteBuilder", violations);

        var schemaField = moduleType.GetField("Schema", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        var schema = schemaField is { IsLiteral: true } ? schemaField.GetRawConstantValue() as string : null;
        if (schema is null)
        {
            violations.Add($"{moduleTypeName} has no constant string Schema (the single source of truth of the schema of the module, 05 §3.2).");
        }
        else if (schemaField is { IsPublic: true })
        {
            violations.Add($"{moduleTypeName}.Schema must be internal, not public (05 §3.3).");
        }

        if (catalog.FirstOrDefault(c => c.Name == module.Module) is { } expected && schema != expected.Schema)
        {
            violations.Add($"{moduleTypeName}.Schema is '{schema}' but 05 §3.2 assigns '{expected.Schema}' to module {module.Module}.");
        }
    }

    private static void CheckEntryPoint(Type moduleType, string methodName, string parameterTypeName, List<string> violations)
    {
        var method = moduleType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        var parameters = method?.GetParameters();
        var isExtensionOfExpected = method is not null
            && parameters is [{ } first]
            && first.ParameterType.FullName == parameterTypeName
            && method.ReturnType.FullName == parameterTypeName
            && method.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), inherit: false);
        if (!isExtensionOfExpected)
        {
            violations.Add($"{moduleType.FullName} has no public static extension method {methodName}({parameterTypeName}) returning {parameterTypeName} (05 §3.3).");
        }
    }
}
