// The namespace is the one of the older Azure SDK libraries (Microsoft.Azure.Storage, Microsoft.Azure.Cosmos...) on purpose: rule 2 forbids the Azure SDK by the namespaces
// "Azure" (the new libraries) and "Microsoft.Azure" (the older ones). A package of the second kind cannot be added to prove the rule (it would be a dependency the repository does
// not want), so this local stand-in declares a type in its namespace; the rule recognises it by the namespace of the type it depends on.
namespace Microsoft.Azure.Storage;

/// <summary>A local stand-in for a client of the older Azure SDK. Never executed.</summary>
public sealed class StandInBlobClient
{
    public static string Describe() => "stand-in";
}
