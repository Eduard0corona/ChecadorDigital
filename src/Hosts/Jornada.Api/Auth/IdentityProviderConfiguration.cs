using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OpenIddict.Abstractions;

namespace Jornada.Api.Auth;

/// <summary>
/// The configuration of Jornada.Identity that the validation of its access tokens needs: its issuer and its signing keys, from its discovery document and
/// JWKS (05 §8.1: several keys published during a rotation with overlap). Microsoft's <see cref="ConfigurationManager{T}"/> caches it and refreshes it.
/// </summary>
/// <remarks>
/// OpenIddict.Validation.SystemNetHttp would do the same, but it brings Microsoft.Extensions.Http.Polly, which 05 §3.4 rule 4 does not allow; the
/// <see cref="OpenIdConnectConfigurationRetriever"/> of Microsoft.IdentityModel (already pinned) reads the documents instead.
/// </remarks>
internal sealed class IdentityProviderConfigurationRetriever : IConfigurationRetriever<OpenIddictConfiguration>
{
    public async Task<OpenIddictConfiguration> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        var discovered = await OpenIdConnectConfigurationRetriever.GetAsync(address, retriever, cancel).ConfigureAwait(false);
        var configuration = new OpenIddictConfiguration { Issuer = new Uri(discovered.Issuer, UriKind.Absolute) };
        foreach (var key in discovered.SigningKeys)
        {
            configuration.SigningKeys.Add(key);
        }

        return configuration;
    }
}

/// <summary>Gets the documents of the identity provider over HTTPS with a client of <see cref="IHttpClientFactory"/> (one per request: DNS and handlers rotate).</summary>
internal sealed class IdentityProviderDocumentRetriever(IHttpClientFactory clients) : IDocumentRetriever
{
    /// <summary>The name of the HTTP client of the identity provider.</summary>
    public const string ClientName = "jornada-identity";

    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("The documents of the identity provider are only read over HTTPS.");
        }

        using var client = clients.CreateClient(ClientName);
        using var response = await client.GetAsync(uri, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
    }
}
