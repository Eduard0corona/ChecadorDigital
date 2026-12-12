using Jornada.Verifier;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The keys of the signature of the manifests (05 §5.7, ADR-IMP-011; BLK-F1-030 part 30b), from the section <c>Exports:Signing</c> (Bicep:
/// <c>Exports__Signing__ActiveKey</c> and <c>Exports__Signing__PublishedKeys__{n}</c>). Each key is a key of Key Vault named exactly as its <c>kid</c>,
/// <c>export-signing-v{n}</c>; the vault itself is <c>Exports:Signing:KeyVaultUri</c>, read when the host registers its services.
/// </summary>
/// <remarks>
/// SUPUESTO: a new key is a new name, <c>export-signing-v{n+1}</c>, never a new version of a published name (ADR-IMP-011, question 2): the <c>kid</c> of
/// a package names one public key forever. Rotating is publishing the new key first and making it active after; a key that signed is never removed from
/// <see cref="PublishedKeys"/>.
/// </remarks>
internal sealed class ManifestSigningOptions
{
    /// <summary>The section of the configuration.</summary>
    public const string SectionName = "Exports:Signing";

    /// <summary>The configuration key of the active key, for the messages.</summary>
    public const string ActiveKeyName = $"{SectionName}:{nameof(ActiveKey)}";

    /// <summary>The configuration key of the published keys, for the messages.</summary>
    public const string PublishedKeysName = $"{SectionName}:{nameof(PublishedKeys)}";

    /// <summary>The <c>kid</c> of the key that signs new manifests: one of <see cref="PublishedKeys"/>.</summary>
    public string? ActiveKey { get; set; }

    /// <summary>The <c>kid</c> of every key in the JWK Set: the active one and every one that signed a package, none twice.</summary>
    public IList<string> PublishedKeys { get; } = [];

    /// <summary>Why the options cannot sign nor publish, or null when they can. The message names the configuration keys, never a value of a key.</summary>
    /// <param name="options">The options.</param>
    public static string? Problem(ManifestSigningOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.PublishedKeys.Count == 0)
        {
            return $"{PublishedKeysName} is empty: the JWK Set publishes at least the active key.";
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < options.PublishedKeys.Count; index++)
        {
            var kid = options.PublishedKeys[index];
            if (!ManifestSignatureV1.IsKid(kid))
            {
                return $"{PublishedKeysName}:{index} is not a kid of {ManifestSignatureV1.Specification} ({ManifestSignatureV1.KidPrefix}{{n}}, n from 1 without leading zeros).";
            }

            if (!seen.Add(kid))
            {
                return $"{PublishedKeysName} names {kid} twice.";
            }
        }

        if (!ManifestSignatureV1.IsKid(options.ActiveKey))
        {
            return $"{ActiveKeyName} is not a kid of {ManifestSignatureV1.Specification} ({ManifestSignatureV1.KidPrefix}{{n}}, n from 1 without leading zeros).";
        }

        return seen.Contains(options.ActiveKey!)
            ? null
            : $"{ActiveKeyName} ({options.ActiveKey}) is not among {PublishedKeysName}: a manifest is never signed with a key that the JWK Set does not publish.";
    }
}

/// <summary>Fails closed, at the start of the host, when the keys cannot sign nor publish (<see cref="ManifestSigningOptions.Problem"/>).</summary>
internal sealed class ManifestSigningOptionsValidator : IValidateOptions<ManifestSigningOptions>
{
    public ValidateOptionsResult Validate(string? name, ManifestSigningOptions options) =>
        ManifestSigningOptions.Problem(options) is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
}

/// <summary>
/// In Development only, when the section names no key at all, the first key, <c>export-signing-v1</c>, active and published: the local keys of that
/// environment (<see cref="LocalManifestKeys"/>) need a name and nothing else. Any other environment keeps what it configured, so
/// <see cref="ManifestSigningOptionsValidator"/> rejects what is missing.
/// </summary>
/// <param name="environment">The environment of the host.</param>
internal sealed class ManifestSigningOptionsSetup(IHostEnvironment environment) : IPostConfigureOptions<ManifestSigningOptions>
{
    public void PostConfigure(string? name, ManifestSigningOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!environment.IsDevelopment() || !string.IsNullOrEmpty(options.ActiveKey) || options.PublishedKeys.Count > 0)
        {
            return;
        }

        options.ActiveKey = ManifestSignatureV1.KidOf(1);
        options.PublishedKeys.Add(options.ActiveKey);
    }
}
