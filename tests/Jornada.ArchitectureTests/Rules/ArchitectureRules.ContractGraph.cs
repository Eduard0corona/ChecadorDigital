using System.Xml.Linq;
using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>
    /// Rule 6 (05 §3.4, TST-089): the graph of references to <c>*.Contracts</c> matches the table of the section and has no cycles; and a
    /// consumer that may use only a port (the approvals port of ADR-020) references only the types of that port and, of a type the port narrows to some
    /// methods (<see cref="ContractWhitelist.PortMethods"/>), calls only those. The edges come from the
    /// project files (the literal <c>ProjectReference</c> items, and the direct references MSBuild resolved, from <c>obj/project.assets.json</c>, which also show a
    /// wildcard or an imported reference) and from the assembly metadata of every module and contracts assembly in <paramref name="subject"/>; an edge
    /// <c>X -&gt; Y</c> means module X references <c>Jornada.Modules.Y.Contracts</c>. A project file whose text hides references (a wildcard, an <c>&lt;Import&gt;</c>,
    /// another SDK: <see cref="ProjectFileBlindSpots"/>) or that was not restored is reported too: the rule fails closed on what it cannot read.
    /// Not covered yet: "every <c>subjectType</c> of <c>ApprovalStep</c> has an <c>IApprovalSubjectProvider</c>" (the last clause of rule 6)
    /// needs <c>Requests</c> to exist; it arrives with BLK-F2-004 (TST-089).
    /// </summary>
    /// <param name="subject">The assemblies to inspect.</param>
    /// <param name="whitelist">The table of allowed edges (<see cref="ContractWhitelist.Official"/> for the real solution).</param>
    /// <param name="resolveProjectReferences">
    /// How to read the direct project references that MSBuild resolved for a project file, given its absolute path; <c>null</c> when they cannot be read.
    /// Default: <see cref="ProjectAssets.ResolvedProjectReferences"/> (<c>obj/project.assets.json</c>). A test passes its own to prove the rule fails closed.
    /// </param>
    public static IReadOnlyList<string> ContractGraph(
        ArchitectureSubject subject,
        ContractWhitelist whitelist,
        Func<string, IReadOnlyList<string>?>? resolveProjectReferences = null)
    {
        ArgumentNullException.ThrowIfNull(whitelist);
        var violations = new List<string>();
        var edges = ActualContractEdges(subject, violations, resolveProjectReferences ?? ProjectAssets.ResolvedProjectReferences);

        foreach (var ((consumer, provider), evidence) in edges)
        {
            var allowed = whitelist.Find(consumer, provider);
            if (allowed is null)
            {
                violations.Add($"R6 module {consumer} references {provider}.Contracts, which the table of 05 §3.4 does not allow ({evidence}).");
            }
            else if (allowed.Kind == ContractEdgeKind.Port)
            {
                violations.AddRange(PortViolations(subject, consumer, provider, allowed));
            }
        }

        var cycleEdges = edges.Keys.Where(edge => whitelist.Find(edge.Consumer, edge.Provider)?.Kind is null or ContractEdgeKind.Core);
        foreach (var component in CyclicComponents(cycleEdges))
        {
            violations.Add($"R6 the contracts of modules {string.Join(", ", component)} reference each other in a cycle; the graph of 05 §3.4 must be acyclic.");
        }

        return Normalize(violations);
    }

    /// <summary>The acyclicity of the <see cref="ContractEdgeKind.Core"/> edges of a table (a guard against editing the table into a cycle).</summary>
    public static IReadOnlyList<string> CyclesOf(ContractWhitelist whitelist)
    {
        ArgumentNullException.ThrowIfNull(whitelist);
        return Normalize(
            CyclicComponents(whitelist.All.Where(e => e.Edge.Kind == ContractEdgeKind.Core).Select(e => (e.Consumer, e.Provider)))
                .Select(component => $"R6 the table of 05 §3.4 has a cycle among modules {string.Join(", ", component)}."));
    }

    private static Dictionary<(string Consumer, string Provider), string> ActualContractEdges(
        ArchitectureSubject subject,
        List<string> violations,
        Func<string, IReadOnlyList<string>?> resolveReferences)
    {
        var edges = new Dictionary<(string Consumer, string Provider), string>();
        foreach (var assembly in subject.Assemblies)
        {
            var name = ArchitectureSubject.NameOf(assembly);
            if (!ModuleAssemblyName.TryParse(name, out var source))
            {
                continue;
            }

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                AddEdge(source.Module, reference.Name, $"assembly reference of {name}");
            }

            if (RepoFiles.FindProject(name) is { } projectPath)
            {
                var project = XDocument.Load(projectPath);
                foreach (var reference in RepoFiles.ProjectReferencesOf(project))
                {
                    AddEdge(source.Module, reference, $"project reference of {name}");
                }

                violations.AddRange(ProjectFileBlindSpots(project).Select(reason =>
                    $"R6 the project file of {name} {reason}: its references to *.Contracts cannot be compared with the table of 05 §3.4."));

                // What MSBuild resolved: a wildcard or an imported file adds edges that no literal item shows.
                if (resolveReferences(projectPath) is { } resolved)
                {
                    foreach (var reference in resolved)
                    {
                        AddEdge(source.Module, reference, $"resolved project reference of {name} (obj/project.assets.json)");
                    }
                }
                else
                {
                    violations.Add(NotRestoredText("R6", name, projectPath));
                }
            }
        }

        return edges;

        void AddEdge(string consumer, string? targetAssembly, string evidence)
        {
            if (ModuleAssemblyName.TryParse(targetAssembly, out var target) && target.IsContracts
                && !string.Equals(target.Module, consumer, StringComparison.OrdinalIgnoreCase))
            {
                edges.TryAdd((consumer, target.Module), evidence);
            }
        }
    }

    /// <summary>
    /// The types of the consumer that depend on the provider's contracts outside the namespaces of the port, and the calls of the consumer to a method of
    /// a type the port narrows (<see cref="ContractEdge.PortMethods"/>) that is not one of its methods. A dependency on the type is not enough: a port
    /// that names an interface would let the consumer call any of its methods (review of #442, thread 4958576360).
    /// </summary>
    private static IEnumerable<string> PortViolations(ArchitectureSubject subject, string consumer, string provider, ContractEdge port)
    {
        var providerContracts = new ModuleAssemblyName(provider, IsContracts: true);
        var portPrefixes = port.PortNamespaces.Select(portNamespace => $"{providerContracts.ContractsName}.{portNamespace}").ToList();
        var portPrefix = string.Join(" or ", portPrefixes);
        var narrowed = port.PortMethods.ToDictionary(
            pair => $"{providerContracts.ContractsName}.{pair.Key}", static pair => pair.Value, StringComparer.Ordinal);
        foreach (var assembly in subject.Assemblies)
        {
            var name = ArchitectureSubject.NameOf(assembly);
            if (!ModuleAssemblyName.TryParse(name, out var source) || source.Module != consumer)
            {
                continue;
            }

            foreach (var type in subject.TypesOf(name))
            {
                foreach (var dependency in type.Dependencies)
                {
                    var target = dependency.Target;
                    if (ArchitectureSubject.SimpleAssemblyName(target) == providerContracts.ContractsName
                        && !portPrefixes.Any(prefix => IsInNamespace(target.FullName, prefix)))
                    {
                        yield return $"R6 {type.FullName} (module {consumer}) uses {target.FullName}, but {consumer} may use only the types under {portPrefix} of {provider}.Contracts (05 §3.4 rule 6, ADR-020).";
                    }

                    if (dependency is MethodCallDependency { TargetMember: MethodMember method } call
                        && narrowed.TryGetValue(target.FullName, out var allowedMethods)
                        && !allowedMethods.Contains(MemberBaseName(method), StringComparer.Ordinal))
                    {
                        yield return $"R6 {call.OriginMember.DeclaringType.FullName}.{MemberBaseName(call.OriginMember)} (module {consumer}) calls "
                            + $"{target.FullName}.{MemberBaseName(method)}, but {consumer} may call only {string.Join(", ", allowedMethods)} of it (05 §3.4 rule 6, ADR-020).";
                    }
                }
            }
        }
    }

    /// <summary>Groups of two or more modules that reach each other (strongly connected components, Tarjan), each sorted by name.</summary>
    private static IEnumerable<IReadOnlyList<string>> CyclicComponents(IEnumerable<(string Consumer, string Provider)> edges)
    {
        var graph = edges.GroupBy(e => e.Consumer).ToDictionary(g => g.Key, g => g.Select(e => e.Provider).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var nodes = graph.Keys.Concat(graph.Values.SelectMany(v => v)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var index = 0;
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        var lowLinks = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        var onStack = new HashSet<string>(StringComparer.Ordinal);
        var components = new List<IReadOnlyList<string>>();

        foreach (var node in nodes.Where(n => !indices.ContainsKey(n)))
        {
            Visit(node);
        }

        return components.Where(c => c.Count > 1 || (graph.TryGetValue(c[0], out var next) && next.Contains(c[0], StringComparer.Ordinal)));

        void Visit(string node)
        {
            indices[node] = lowLinks[node] = index++;
            stack.Push(node);
            onStack.Add(node);
            foreach (var next in graph.TryGetValue(node, out var successors) ? successors : [])
            {
                if (!indices.TryGetValue(next, out var nextIndex))
                {
                    Visit(next);
                    lowLinks[node] = Math.Min(lowLinks[node], lowLinks[next]);
                }
                else if (onStack.Contains(next))
                {
                    lowLinks[node] = Math.Min(lowLinks[node], nextIndex);
                }
            }

            if (lowLinks[node] != indices[node])
            {
                return;
            }

            var component = new List<string>();
            string member;
            do
            {
                member = stack.Pop();
                onStack.Remove(member);
                component.Add(member);
            }
            while (member != node);

            components.Add([.. component.Order(StringComparer.Ordinal)]);
        }
    }
}
