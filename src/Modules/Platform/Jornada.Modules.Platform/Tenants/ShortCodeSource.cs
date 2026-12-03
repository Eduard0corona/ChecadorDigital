namespace Jornada.Modules.Platform.Tenants;

/// <summary>
/// Where the onboarding draws the candidate short codes of a new tenant. The host uses <see cref="RandomShortCodeSource"/>; the tests of the onboarding
/// replace it to draw a code that is taken on purpose, which a random source of 32⁴ codes almost never does.
/// </summary>
internal interface IShortCodeSource
{
    /// <summary>The next candidate: a short code of the alphabet and length of <see cref="TenantVocabulary"/>, free or not.</summary>
    string Next();
}

/// <summary>The candidates of the product: random codes from a cryptographic source (<see cref="TenantVocabulary.NewShortCode"/>).</summary>
internal sealed class RandomShortCodeSource : IShortCodeSource
{
    public string Next() => TenantVocabulary.NewShortCode();
}
