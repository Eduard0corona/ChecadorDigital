using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Jornada.Application;

namespace Jornada.Api.Tests;

/// <summary>
/// The integration events some assemblies publish: the types their code passes to <see cref="IOutbox.Add{TEvent}"/>. They come from the table of generic
/// method instantiations (<c>MethodSpec</c>) of each assembly, which lists every closed <c>IOutbox.Add&lt;X&gt;</c> its IL calls, inside lambdas and the state
/// machines of async methods too, without reading the IL itself.
/// </summary>
/// <param name="Types">The event types.</param>
/// <param name="Problems">
/// The calls the scan cannot attribute to one event, or whose wire name can differ from the type it sees: a generic type argument (a helper that forwards
/// its own <c>T</c>), or a type that is not sealed (the outbox writes the name of the runtime type, which could be a derived one).
/// </param>
internal sealed record PublishedIntegrationEvents(IReadOnlySet<Type> Types, IReadOnlyList<string> Problems)
{
    private static readonly MethodInfo OutboxAdd = typeof(IOutbox).GetMethod(nameof(IOutbox.Add))!;

    /// <summary>Scans the assemblies.</summary>
    /// <param name="assemblies">The compiled assemblies, loaded from a file.</param>
    public static PublishedIntegrationEvents Of(IEnumerable<Assembly> assemblies)
    {
        var types = new HashSet<Type>();
        var problems = new List<string>();
        foreach (var assembly in assemblies)
        {
            using var stream = File.OpenRead(assembly.Location);
            using var image = new PEReader(stream);
            var metadata = image.GetMetadataReader();
            var name = assembly.GetName().Name;
            for (var row = 1; row <= metadata.GetTableRowCount(TableIndex.MethodSpec); row++)
            {
                var handle = MetadataTokens.MethodSpecificationHandle(row);
                if (!IsOutboxAdd(metadata, metadata.GetMethodSpecification(handle).Method))
                {
                    continue;
                }

                MethodBase method;
                try
                {
                    method = assembly.ManifestModule.ResolveMethod(MetadataTokens.GetToken(handle))!;
                }
                catch (ArgumentException)
                {
                    // The instantiation names a type parameter, which a token alone cannot resolve.
                    problems.Add($"{name} calls IOutbox.Add with a generic type argument: call it with the record of the event, so this test sees what it publishes.");
                    continue;
                }

                if (method is not MethodInfo { IsGenericMethod: true } closed || closed.GetGenericMethodDefinition() != OutboxAdd)
                {
                    problems.Add($"{name}: the method spec {MetadataTokens.GetToken(handle):X8} named IOutbox.Add but resolved to {method}.");
                    continue;
                }

                var eventType = closed.GetGenericArguments()[0];
                if (!eventType.IsSealed)
                {
                    problems.Add($"{name} calls IOutbox.Add<{eventType.FullName}>, which is not sealed: the outbox writes the name of the runtime type, so publish the sealed record of the event.");
                }

                types.Add(eventType);
            }
        }

        return new PublishedIntegrationEvents(types, problems);
    }

    /// <summary>Whether a method of a <c>MethodSpec</c> is <see cref="IOutbox.Add{TEvent}"/>, by name: a reference from another assembly, or the definition itself.</summary>
    private static bool IsOutboxAdd(MetadataReader metadata, EntityHandle method)
    {
        switch (method.Kind)
        {
            case HandleKind.MemberReference:
                var reference = metadata.GetMemberReference((MemberReferenceHandle)method);
                if (!metadata.StringComparer.Equals(reference.Name, OutboxAdd.Name) || reference.Parent.Kind != HandleKind.TypeReference)
                {
                    return false;
                }

                var parent = metadata.GetTypeReference((TypeReferenceHandle)reference.Parent);
                return IsOutbox(metadata, parent.Namespace, parent.Name);
            case HandleKind.MethodDefinition:
                var definition = metadata.GetMethodDefinition((MethodDefinitionHandle)method);
                var declaring = metadata.GetTypeDefinition(definition.GetDeclaringType());
                return metadata.StringComparer.Equals(definition.Name, OutboxAdd.Name) && IsOutbox(metadata, declaring.Namespace, declaring.Name);
            default:
                return false;
        }
    }

    private static bool IsOutbox(MetadataReader metadata, StringHandle ns, StringHandle name) =>
        metadata.StringComparer.Equals(ns, typeof(IOutbox).Namespace!) && metadata.StringComparer.Equals(name, nameof(IOutbox));
}
