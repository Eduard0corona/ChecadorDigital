using ArchUnitNET.Domain;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>
    /// Namespaces (and the assemblies that declare them) that <c>Domain/</c> must not depend on, with the label the report uses
    /// (05 §3.4 rule 2: no EF Core, ASP.NET Core or Azure SDK in the domain). The same list keeps SharedKernel and Application pure
    /// (<see cref="BuildingBlockPurity"/>).
    /// </summary>
    private static readonly (string Namespace, string Label)[] ForbiddenInDomain =
    [
        ("Microsoft.EntityFrameworkCore", "EF Core"),
        ("Microsoft.AspNetCore", "ASP.NET Core"),
        ("Azure", "Azure SDK"),
        ("Microsoft.Azure", "Azure SDK"),
    ];

    /// <summary>
    /// Rule 2 (05 §3.4): the types under <c>Jornada.Modules.{X}.Domain</c> do not depend on EF Core, ASP.NET Core or the Azure SDK. Every
    /// kind of dependency counts (base class, field, signature, call, attribute, generic argument): ArchUnitNET reports them all. The
    /// <c>Domain</c> segment is matched ignoring case: a folder and namespace named <c>domain</c> (easy to create by accident on a
    /// case-insensitive file system) satisfy the folder = namespace rule and would otherwise be invisible to this one.
    /// </summary>
    public static IReadOnlyList<string> DomainPurity(ArchitectureSubject subject)
    {
        var violations = new List<string>();
        foreach (var name in subject.AssemblyNames)
        {
            if (!ModuleAssemblyName.TryParse(name, out var module) || module.IsContracts)
            {
                continue;
            }

            var domainPrefix = name + ".Domain.";
            foreach (var type in subject.TypesOf(name).Where(t => t.FullName.StartsWith(domainPrefix, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var dependency in type.Dependencies)
                {
                    if (ForbiddenDomainLabel(dependency.Target) is { } label)
                    {
                        violations.Add($"R2 {type.FullName} (Domain of {name}) depends on {label}: {dependency.Target.FullName} (05 §3.4 rule 2).");
                    }
                }
            }
        }

        return Normalize(violations);
    }

    private static string? ForbiddenDomainLabel(IType target) =>
        ForbiddenLabel(target.Namespace?.FullName ?? string.Empty, ArchitectureSubject.SimpleAssemblyName(target));

    /// <summary>
    /// The label of the forbidden technology a namespace or an assembly (or package) name belongs to, or <c>null</c> when it is allowed. Compiled
    /// names are exact; the names in a project file are compared ignoring case (<paramref name="comparison"/>), as NuGet and MSBuild do.
    /// </summary>
    private static string? ForbiddenLabel(string namespaceName, string assemblyName, StringComparison comparison = StringComparison.Ordinal)
    {
        foreach (var (forbidden, label) in ForbiddenInDomain)
        {
            if (IsInNamespace(namespaceName, forbidden, comparison) || IsInNamespace(assemblyName, forbidden, comparison))
            {
                return label;
            }
        }

        return null;
    }

    /// <summary>True when <paramref name="name"/> is <paramref name="root"/> or is nested under it (<c>root.</c> prefix).</summary>
    private static bool IsInNamespace(string name, string root, StringComparison comparison = StringComparison.Ordinal) =>
        string.Equals(name, root, comparison) || name.StartsWith(root + ".", comparison);
}
