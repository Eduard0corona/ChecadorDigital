using Azure.Core;

namespace Jornada.Modules.FxR2Violator.Domain;

/// <summary>Violates rule 2: a domain type that depends on the Azure SDK.</summary>
internal sealed class CloudAwareService(TokenCredential credential)
{
    public TokenCredential Credential => credential;
}
