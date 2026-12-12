using Microsoft.Azure.Storage;

namespace Jornada.Modules.FxR2Violator.Domain;

/// <summary>Violates rule 2: a domain type that depends on the older Azure SDK (the <c>Microsoft.Azure</c> namespace, not <c>Azure</c>).</summary>
internal sealed class MicrosoftAzureAwareService
{
    public static string Describe() => StandInBlobClient.Describe();
}
