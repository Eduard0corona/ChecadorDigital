using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Jornada.ArchitectureTests.Rules;

/// <summary>
/// The assembly reference graph rule 4 inspects: for each assembly, the simple names of the assemblies it references. It is plain
/// data so a fixture can be a synthetic list of names (a banned package cannot be added to the repository to prove the rule).
/// </summary>
internal sealed class AssemblyGraph
{
    public AssemblyGraph(IReadOnlyDictionary<string, IReadOnlyList<string>> references, IReadOnlySet<string> firstParty)
    {
        References = references;
        FirstParty = firstParty;
    }

    /// <summary>For each assembly, the simple names of the assemblies it references.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> References { get; }

    /// <summary>The assemblies this repository builds (<c>src/**</c>): the ones whose references are "direct".</summary>
    public IReadOnlySet<string> FirstParty { get; }

    /// <summary>
    /// Builds the graph by reading the assembly references from the metadata of the files (no code is loaded or run), starting at the
    /// first-party assemblies and following every reference whose file sits in <paramref name="probeDirectory"/> (the build output).
    /// Framework assemblies are not in that folder, so the walk stops there.
    /// </summary>
    public static AssemblyGraph FromAssemblies(IEnumerable<Assembly> firstParty, string probeDirectory)
    {
        var roots = firstParty.ToDictionary(a => a.GetName().Name ?? string.Empty, a => a.Location, StringComparer.Ordinal);
        var references = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var pending = new Queue<string>(roots.Keys);
        while (pending.Count > 0)
        {
            var name = pending.Dequeue();
            if (references.ContainsKey(name))
            {
                continue;
            }

            var path = roots.TryGetValue(name, out var rootPath) ? rootPath : Path.Combine(probeDirectory, name + ".dll");
            var referenced = File.Exists(path) ? ReadReferences(path) : [];
            references[name] = referenced;
            foreach (var reference in referenced)
            {
                pending.Enqueue(reference);
            }
        }

        return new AssemblyGraph(references, new HashSet<string>(roots.Keys, StringComparer.Ordinal));
    }

    private static List<string> ReadReferences(string path)
    {
        using var stream = File.OpenRead(path);
        using var peReader = new PEReader(stream);
        if (!peReader.HasMetadata)
        {
            return [];
        }

        var metadata = peReader.GetMetadataReader();
        return [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))];
    }
}
