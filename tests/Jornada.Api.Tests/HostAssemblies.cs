extern alias Identity;
extern alias Worker;

using System.Reflection;
using Shouldly;
using Worker::Jornada.Worker;

namespace Jornada.Api.Tests;

/// <summary>The assemblies of this solution that the three hosts load: each host and every <c>Jornada.*</c> assembly it references, transitively.</summary>
internal static class HostAssemblies
{
    /// <summary>The assemblies, in no particular order; the modules are among them (checked).</summary>
    public static List<Assembly> All()
    {
        var seen = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var pending = new Stack<Assembly>([typeof(WorkerHost).Assembly, typeof(ModuleRegistration).Assembly, typeof(Identity::Program).Assembly]);
        while (pending.TryPop(out var assembly))
        {
            if (!seen.TryAdd(assembly.GetName().Name!, assembly))
            {
                continue;
            }

            foreach (var reference in assembly.GetReferencedAssemblies().Where(static r => r.Name!.StartsWith("Jornada.", StringComparison.Ordinal)))
            {
                pending.Push(Assembly.Load(reference));
            }
        }

        seen.Keys.ShouldContain("Jornada.Modules.Compliance", "control: the modules are reached through the hosts");
        return [.. seen.Values];
    }
}
