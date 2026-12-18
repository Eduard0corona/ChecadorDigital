using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>The method of EF Core that switches off the query filters of a query (both overloads: all of them, or the named ones).</summary>
    private const string IgnoreQueryFiltersName = "IgnoreQueryFilters";

    /// <summary>Rule 11 on the real list of reviewed uses (<see cref="ReviewedQueryFilterBypasses.Official"/>).</summary>
    public static IReadOnlyList<string> QueryFilterBypass(ArchitectureSubject subject) => QueryFilterBypass(subject, ReviewedQueryFilterBypasses.Official);

    /// <summary>
    /// Rule 11 (BLK-F0-004; CLAUDE.md invariant 1, 05 §4.1–§4.5): no code of the inspected assemblies calls EF Core's <c>IgnoreQueryFilters</c>, in either overload
    /// (<c>IgnoreQueryFilters()</c>, which drops every filter, and <c>IgnoreQueryFilters(names)</c>, which drops the named ones: the tenant filter of
    /// <c>TenantDbContext</c> is a named filter, <c>"Tenant"</c>). The tenant tables are protected by row-level security and by that filter; a query that drops the
    /// filter keeps only the first, and no other test notices (a mutation of BLK-F1-022 part 22a-2 that added it to a read of <c>time.PunchCorrection</c> passed
    /// every test, because row-level security still isolated the tenant). A use is accepted only when it is in <paramref name="reviewed"/>, by assembly and
    /// method; an entry of <paramref name="reviewed"/> that matches no use is reported too, so the list stays minimal.
    /// <para>
    /// The use is seen where the compiler puts it: a call in a method, in a lambda (its closure) or in an async method (its state machine) counts for the method
    /// that wrote it, as in rule 5; so do a subquery inside an expression tree (<c>Where(row => context.Set&lt;X&gt;().IgnoreQueryFilters().Any(...))</c>, built with
    /// <c>Expression.Call</c> over a method handle) and a method group (<c>Func&lt;...&gt; f = EntityFrameworkQueryableExtensions.IgnoreQueryFilters</c>), which the model
    /// of ArchUnitNET records as uses of the method although no call instruction names it. Not covered, as in rule 5: a call through <c>dynamic</c> and reflection.
    /// </para>
    /// </summary>
    /// <param name="subject">The assemblies under inspection.</param>
    /// <param name="reviewed">The reviewed uses.</param>
    public static IReadOnlyList<string> QueryFilterBypass(ArchitectureSubject subject, IReadOnlyList<ReviewedQueryFilterBypass> reviewed)
    {
        var violations = new List<string>();
        var used = new HashSet<(string Assembly, string Method)>();
        foreach (var assemblyName in subject.AssemblyNames)
        {
            foreach (var type in subject.TypesOf(assemblyName))
            {
                foreach (var dependency in type.Dependencies)
                {
                    if (dependency is not MethodCallDependency { TargetMember: MethodMember target } call || !IsIgnoreQueryFilters(target))
                    {
                        continue;
                    }

                    var origin = $"{call.OriginMember.DeclaringType.FullName}.{MemberBaseName(call.OriginMember)}";
                    if (reviewed.Any(entry => entry.Assembly == assemblyName && entry.Method == origin))
                    {
                        used.Add((assemblyName, origin));
                        continue;
                    }

                    violations.Add(
                        $"R11 {origin} in {assemblyName} calls {target.DeclaringType.Name}.{IgnoreQueryFiltersName} (it drops the tenant filter of EF Core; "
                        + "only row-level security would be left): remove it, or add it to ReviewedQueryFilterBypasses with the reason the query stays in one tenant.");
                }
            }
        }

        violations.AddRange(
            reviewed
                .Where(entry => subject.AssemblyNames.Contains(entry.Assembly, StringComparer.Ordinal) && !used.Contains((entry.Assembly, entry.Method)))
                .Select(entry => $"R11 the reviewed use {entry.Method} in {entry.Assembly} no longer calls {IgnoreQueryFiltersName}: remove it from ReviewedQueryFilterBypasses."));

        return Normalize(violations);
    }

    private static bool IsIgnoreQueryFilters(MethodMember method) =>
        method.DeclaringType.Namespace?.FullName == "Microsoft.EntityFrameworkCore"
        && MemberBaseName(method).Equals(IgnoreQueryFiltersName, StringComparison.Ordinal);
}
