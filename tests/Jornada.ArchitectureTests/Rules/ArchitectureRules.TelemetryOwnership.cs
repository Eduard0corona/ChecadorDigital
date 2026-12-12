using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    private const string MeterTypeName = "System.Diagnostics.Metrics.Meter";
    private const string ActivitySourceTypeName = "System.Diagnostics.ActivitySource";
    private const string MeterFactoryTypeName = "System.Diagnostics.Metrics.IMeterFactory";
    private const string MeterFactoryExtensionsTypeName = "System.Diagnostics.Metrics.MeterFactoryExtensions";

    /// <summary>The assemblies of <c>src/</c> that may create a <c>Meter</c> or an <c>ActivitySource</c>: only the one that owns the platform telemetry.</summary>
    public static IReadOnlyList<string> TelemetryOwners { get; } = ["Jornada.SharedKernel"];

    /// <summary>
    /// Rule R9 (PRV-002, SEC-047; a SUPUESTO of BLK-F0-003, it is not one of rules 1 to 5 of 05 §3.4): the platform has ONE meter and ONE activity
    /// source, <c>JornadaTelemetry.Meter</c> and <c>JornadaTelemetry.ActivitySource</c> of <c>Jornada.SharedKernel.Telemetry</c>, because the pipeline of
    /// <c>Jornada.ServiceDefaults</c> filters what they emit by a closed list of tag names. A module (or Application, or a host) that creates its own
    /// <c>Meter</c> or <c>ActivitySource</c> (even one that is also called <c>Jornada</c>, which the process would happily accept) emits through a gate nobody
    /// reviewed: its tags are not filtered by name, shape or anything. The rule fails for every assembly that is not in <paramref name="allowedAssemblies"/>
    /// and creates one, in any of its forms: <c>new Meter(...)</c> (name, options), a class that derives from <c>Meter</c> (its base constructor call),
    /// <c>new ActivitySource(...)</c> and <c>IMeterFactory.Create</c>. Using the instruments or the source of <c>JornadaTelemetry</c> is what code is meant to do
    /// and is not reported. Not covered: creation through reflection.
    /// </summary>
    /// <param name="subject">The assemblies to inspect.</param>
    /// <param name="allowedAssemblies">The assemblies that may create them (default: <see cref="TelemetryOwners"/>).</param>
    public static IReadOnlyList<string> TelemetryOwnership(ArchitectureSubject subject, IEnumerable<string>? allowedAssemblies = null)
    {
        ArgumentNullException.ThrowIfNull(subject);
        var allowed = (allowedAssemblies ?? TelemetryOwners).ToHashSet(StringComparer.Ordinal);
        var violations = new List<string>();
        foreach (var assemblyName in subject.AssemblyNames.Where(name => !allowed.Contains(name)))
        {
            foreach (var type in subject.TypesOf(assemblyName))
            {
                foreach (var call in type.Dependencies.OfType<MethodCallDependency>())
                {
                    if (call.TargetMember is MethodMember target && CreatedTelemetryObject(target) is { } created)
                    {
                        violations.Add(
                            $"R9 {call.OriginMember.DeclaringType.FullName}.{MemberBaseName(call.OriginMember)} creates {created} with {target.DeclaringType.Name}.{target.Name} in {assemblyName}: "
                            + "the platform has one meter and one activity source, JornadaTelemetry.Meter and JornadaTelemetry.ActivitySource of Jornada.SharedKernel, whose tags the pipeline "
                            + "filters by a closed list; one created anywhere else emits through a gate nobody reviewed (PRV-002, SEC-047, 05 §16).");
                    }
                }
            }
        }

        return Normalize(violations);
    }

    /// <summary>What a call to <paramref name="target"/> creates when it creates a meter or an activity source, or <c>null</c>.</summary>
    private static string? CreatedTelemetryObject(MethodMember target)
    {
        var declaring = target.DeclaringType.FullName;
        var isConstructor = target.MethodForm == MethodForm.Constructor;
        return declaring switch
        {
            MeterTypeName when isConstructor => "a Meter",
            ActivitySourceTypeName when isConstructor => "an ActivitySource",
            MeterFactoryTypeName or MeterFactoryExtensionsTypeName when MemberBaseName(target) == "Create" => "a Meter",
            _ => null,
        };
    }
}
