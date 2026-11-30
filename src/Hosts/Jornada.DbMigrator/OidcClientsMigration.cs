using Jornada.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;

namespace Jornada.DbMigrator;

/// <summary>
/// Not a schema change: registers the OpenID Connect clients of the deployment (<see cref="OidcClientsOptions"/>, section <c>Identity:Clients</c>) in the
/// stores of OpenIddict, right after the <c>identity</c> schema. Their redirect URIs change with the environment and the secret of the BFF comes from Key
/// Vault through the configuration of the pipeline. It runs here, once per deployment, and not when the identity host starts: several instances starting
/// together would race to create the same client. A deployment without the section registers nothing.
/// </summary>
internal sealed class OidcClientsMigration(IConfiguration configuration) : ISchemaMigration
{
    /// <summary>Right after the identity schema (order 20).</summary>
    public int Order => 21;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) =>
        OidcClientRegistration.ApplyAsync(
            connectionString,
            configuration.GetSection(OidcClientsOptions.SectionName).Get<OidcClientsOptions>() ?? new OidcClientsOptions(),
            cancellationToken);
}
