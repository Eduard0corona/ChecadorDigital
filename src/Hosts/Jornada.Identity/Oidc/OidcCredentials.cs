using System.Security.Cryptography.X509Certificates;

namespace Jornada.Identity.Oidc;

/// <summary>
/// The signing and encryption credentials of the OpenIddict server (05 §8.1, ADR-008 point 8): X.509 certificates from Key Vault, loaded at start-up and
/// rotated every 90 days with overlap (each section takes several, the current one and the next). Only Development may run with the development
/// certificates of OpenIddict; any other environment without the certificates refuses to start (fail closed).
/// </summary>
internal static class OidcCredentials
{
    /// <summary>The certificates (base64 PFX, as Key Vault exposes them) that sign the tokens; all of them are published in the JWKS.</summary>
    public const string SigningSection = "Identity:Credentials:SigningCertificates";

    /// <summary>The certificates (base64 PFX) that encrypt the tokens other than the access tokens (codes, refresh tokens).</summary>
    public const string EncryptionSection = "Identity:Credentials:EncryptionCertificates";

    public static void Add(OpenIddictServerBuilder server, IConfiguration configuration, IHostEnvironment environment)
    {
        var signing = Load(configuration.GetSection(SigningSection));
        var encryption = Load(configuration.GetSection(EncryptionSection));
        if (signing.Count > 0 && encryption.Count > 0)
        {
            server.AddSigningCertificates(signing).AddEncryptionCertificates(encryption);
            return;
        }

        if (signing.Count > 0 || encryption.Count > 0 || !environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                $"The identity host needs its signing ('{SigningSection}') and encryption ('{EncryptionSection}') certificates from Key Vault; only "
                + "Development runs with the development certificates of OpenIddict.");
        }

        server.AddDevelopmentEncryptionCertificate().AddDevelopmentSigningCertificate();
    }

    private static List<X509Certificate2> Load(IConfigurationSection section) =>
        [
            .. section.GetChildren()
                .Select(static child => child.Value)
                .Where(static value => !string.IsNullOrWhiteSpace(value))
                .Select(static value => X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(value!), password: null, X509KeyStorageFlags.EphemeralKeySet)),
        ];
}
