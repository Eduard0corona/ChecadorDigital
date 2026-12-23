using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Core;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Jornada.Infrastructure.Exports;
using Jornada.Verifier;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The signature of the manifests of the evidence packages and its public keys (05 §5.7, SEC-054; ADR-IMP-011; BLK-F1-030 part 30b) without Azure: the
/// local keys of Development, the keys of Key Vault behind a vault in memory (the clients of the SDK are its mocking surface), the names of the keys in the
/// configuration and where the keys live in each environment. What the API serves is in <c>JwksEndpointTests</c>.
/// </summary>
public sealed class ManifestSigningTests
{
    private const string Kid1 = "export-signing-v1";
    private const string Kid2 = "export-signing-v2";
    private const string KeyVaultUri = "https://kv-jornada-dev.vault.azure.net/";

    private static readonly byte[] Manifest = Encoding.UTF8.GetBytes("""{"folio":"0199a000-0000-7000-8000-000000000301","v":1}""");

    private static readonly Instant Now = Instant.FromUtc(2026, 12, 11, 15, 0);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_054_a_local_signature_is_a_manifest_jws_that_verifies_with_the_published_jwks()
    {
        using var keys = new LocalManifestKeys(Options(Kid1, Kid1));

        var signature = await keys.SignAsync(Manifest, Cancellation);
        var jws = signature.Canonicalize();
        var jwks = JwksV1.Read((await keys.GetAsync(Cancellation)).Canonicalize());

        signature.Kid.ShouldBe(Kid1);
        Encoding.ASCII.GetString(jws).ShouldStartWith("eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0..", Case.Sensitive, "ES256 with the payload detached");
        jwks.IsValid.ShouldBeTrue();
        jwks.Jwks!.Kids.ShouldBe([Kid1]);
        ManifestSignatureV1.Verify(jws, Manifest, jwks.Jwks).ShouldBe(new SignatureVerification(null, Kid1));

        // RF-AUT-003 CA2: a manifest changed after the signature is detected.
        byte[] changed = [.. Manifest];
        changed[^2] ^= 0x01;
        ManifestSignatureV1.Verify(jws, changed, jwks.Jwks).Break.ShouldBe(SignatureBreak.BadSignature);

        // The keys live only in this process: another set of local keys does not verify it.
        using var other = new LocalManifestKeys(Options(Kid1, Kid1));
        ManifestSignatureV1.Verify(jws, Manifest, await other.GetAsync(Cancellation)).Break.ShouldBe(SignatureBreak.BadSignature);
    }

    [Fact]
    public async Task After_a_rotation_the_local_keys_sign_with_the_active_key_and_publish_every_key()
    {
        using var keys = new LocalManifestKeys(Options(Kid2, Kid2, Kid1));

        var signature = await keys.SignAsync(Manifest, Cancellation);
        var jwks = await keys.GetAsync(Cancellation);

        keys.PublishedKids.ShouldBe([Kid1, Kid2], "in ordinal order");
        jwks.Kids.ShouldBe([Kid1, Kid2]);
        jwks.Keys.Select(static key => key.Kid).ShouldBe([Kid1, Kid2]);
        signature.Kid.ShouldBe(Kid2);
        ManifestSignatureV1.Verify(signature.Canonicalize(), Manifest, jwks).ShouldBe(new SignatureVerification(null, Kid2));
    }

    [Fact]
    public async Task SEC_054_after_a_rotation_in_Key_Vault_what_the_previous_key_signed_still_verifies_with_the_published_jwks()
    {
        using var vault = new MemoryVault();
        vault.Create(Kid1);
        vault.Create(Kid2);
        using var before = new KeyVaultManifestKeys(vault, vault.Client, Options(Kid1, Kid1), new FieldEncryptionTests.MutableClock(Now));
        using var after = new KeyVaultManifestKeys(vault, vault.Client, Options(Kid2, Kid1, Kid2), new FieldEncryptionTests.MutableClock(Now));

        var byV1 = (await before.SignAsync(Manifest, Cancellation)).Canonicalize();
        var byV2 = (await after.SignAsync(Manifest, Cancellation)).Canonicalize();
        var published = JwksV1.Parse((await after.GetAsync(Cancellation)).Canonicalize());

        published.Kids.ShouldBe([Kid1, Kid2]);
        ManifestSignatureV1.Verify(byV1, Manifest, published).ShouldBe(new SignatureVerification(null, Kid1));
        ManifestSignatureV1.Verify(byV2, Manifest, published).ShouldBe(new SignatureVerification(null, Kid2));

        // Before the rotation the set did not have the new key yet: it is published first, and only then active.
        ManifestSignatureV1.Verify(byV2, Manifest, await before.GetAsync(Cancellation)).Break.ShouldBe(SignatureBreak.UnknownKid);
    }

    [Fact]
    public async Task Key_Vault_signs_the_digest_with_the_version_it_publishes_and_is_read_once_per_cache_lifetime()
    {
        using var vault = new MemoryVault();
        var version = vault.Create(Kid1);
        var clock = new FieldEncryptionTests.MutableClock(Now);
        using var keys = new KeyVaultManifestKeys(vault, vault.Client, Options(Kid1, Kid1), clock);

        var first = await keys.GetAsync(Cancellation);
        var signature = await keys.SignAsync(Manifest, Cancellation);
        clock.Now = Now + KeyVaultManifestKeys.CacheLifetime - Duration.FromSeconds(1);
        (await keys.GetAsync(Cancellation)).ShouldBeSameAs(first, "still fresh");
        vault.Reads.ShouldBe(1, "one read of the key for the JWKS and the signature");

        // The vault signs the SHA-256 of the signing input with ES256, named by the version that the JWKS publishes, never by the bare name.
        vault.Signatures.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            call => call.KeyId.AbsoluteUri.ShouldBe($"{KeyVaultUri}keys/{Kid1}/{version}"),
            call => call.Algorithm.ShouldBe(SignatureAlgorithm.ES256),
            call => call.Digest.ShouldBe(ManifestSignatureV1.SigningDigest(Kid1, Manifest)));
        ManifestSignatureV1.Verify(signature.Canonicalize(), Manifest, first).ShouldBe(new SignatureVerification(null, Kid1));
        first.Keys.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            key => key.X.ToArray().ShouldBe(vault.PublicKey(Kid1).X),
            key => key.Y.ToArray().ShouldBe(vault.PublicKey(Kid1).Y));

        clock.Now = Now + KeyVaultManifestKeys.CacheLifetime;
        await keys.GetAsync(Cancellation);
        vault.Reads.ShouldBe(2, "read again once the cache expired");

        // Concurrent requests after the expiry read the vault once: the vault holds the first read open until every request is waiting, so without the
        // single reader each of them would read it too, and without the second look at the cache each would read it again once the first is done.
        clock.Now += KeyVaultManifestKeys.CacheLifetime;
        vault.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = Enumerable.Range(0, 16).Select(_ => keys.GetAsync(Cancellation)).ToList();
        vault.Reads.ShouldBe(3, "one request reads the vault while the others wait");
        pending.ShouldAllBe(request => !request.IsCompleted);
        vault.Gate.SetResult();
        var published = await Task.WhenAll(pending);
        vault.Reads.ShouldBe(3, "the waiting requests take the set that the first one read");
        published.ShouldAllBe(jwks => ReferenceEquals(jwks, published[0]));
    }

    [Fact]
    public async Task SEC_054_a_signature_of_Key_Vault_that_does_not_verify_with_the_published_key_is_refused_and_never_returned()
    {
        using var vault = new MemoryVault();
        vault.Create(Kid1);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var tampers = new Dictionary<string, Func<byte[], byte[]>>
        {
            ["by another key"] = digest => stranger.SignHash(digest, DSASignatureFormat.IeeeP1363FixedFieldConcatenation),
            ["one bit changed"] = signature => [.. signature[..^1], (byte)(signature[^1] ^ 0x01)],
            ["DER instead of r || s"] = signature => DerOf(signature),
            ["empty"] = static _ => [],
        };

        foreach (var (name, tamper) in tampers)
        {
            vault.Tamper = name == "by another key" ? (digest, _) => tamper(digest) : (_, signature) => tamper(signature);
            using var keys = new KeyVaultManifestKeys(vault, vault.Client, Options(Kid1, Kid1), new FieldEncryptionTests.MutableClock(Now));

            var refused = await Should.ThrowAsync<CryptographicException>(() => keys.SignAsync(Manifest, Cancellation), name);
            refused.Message.ShouldContain(Kid1, Case.Sensitive, name);
            refused.Message.ShouldContain("does not verify", Case.Sensitive, name);
        }
    }

    [Fact]
    public void The_DER_of_a_signature_whose_r_or_s_starts_with_zero_bytes_keeps_both_values()
    {
        // The tamper "DER instead of r || s" above takes whatever signature the vault gives: one whose r or s started with 0x00 and then a byte below
        // 0x80 made AsnWriter throw ArgumentException, and the test failed about once in 256 runs instead of seeing the refusal.
        byte[] signature = [0x00, 0x7F, .. Enumerable.Repeat((byte)0x11, 30), 0x00, 0x00, 0x01, .. Enumerable.Repeat((byte)0x22, 29)];

        var sequence = new AsnReader(DerOf(signature), AsnEncodingRules.DER).ReadSequence();

        sequence.ReadInteger().ShouldBe(new BigInteger(signature.AsSpan(0, 32), isUnsigned: true, isBigEndian: true), "r");
        sequence.ReadInteger().ShouldBe(new BigInteger(signature.AsSpan(32, 32), isUnsigned: true, isBigEndian: true), "s");
        sequence.HasData.ShouldBeFalse();
    }

    [Fact]
    public async Task SEC_054_a_key_of_Key_Vault_that_is_not_EC_P256_or_has_more_than_one_version_or_is_exportable_is_neither_published_nor_used()
    {
        using var rsa = RSA.Create(2048);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var vaults = new Dictionary<string, Action<MemoryVault>>
        {
            ["RSA"] = vault => vault.Create(Kid1, new JsonWebKey(rsa, includePrivateParameters: false)),
            ["P-384"] = vault => vault.Create(Kid1, new JsonWebKey(p384, includePrivateParameters: false)),
            ["two versions"] = vault =>
            {
                vault.Create(Kid1);
                vault.Create(Kid1);
            },
            ["exportable"] = vault => vault.Create(Kid1, exportable: true),
            ["missing"] = static _ => { },
        };

        foreach (var (name, create) in vaults)
        {
            using var vault = new MemoryVault();
            create(vault);
            using var keys = new KeyVaultManifestKeys(vault, vault.Client, Options(Kid1, Kid1), new FieldEncryptionTests.MutableClock(Now));

            var refused = await Should.ThrowAsync<Exception>(() => keys.GetAsync(Cancellation), name);
            if (name != "missing")
            {
                refused.ShouldBeOfType<CryptographicException>(name).Message.ShouldContain(Kid1, Case.Sensitive, name);
            }

            await Should.ThrowAsync<Exception>(() => keys.SignAsync(Manifest, Cancellation), name);
            vault.Signatures.ShouldBeEmpty(name + ": nothing is asked to sign with a key that cannot be published");
        }

        // One bad key of the set fails the whole set: a JWKS without a key that signed would make its packages look forged.
        using var mixed = new MemoryVault();
        mixed.Create(Kid1);
        mixed.Create(Kid2, new JsonWebKey(rsa, includePrivateParameters: false));
        using var both = new KeyVaultManifestKeys(mixed, mixed.Client, Options(Kid1, Kid1, Kid2), new FieldEncryptionTests.MutableClock(Now));
        (await Should.ThrowAsync<CryptographicException>(() => both.GetAsync(Cancellation))).Message.ShouldContain(Kid2);
    }

    [Fact]
    public void The_active_key_must_be_published_every_name_a_kid_of_the_profile_and_none_twice()
    {
        ManifestSigningOptions.Problem(Options(Kid1, Kid1)).ShouldBeNull();
        ManifestSigningOptions.Problem(Options(Kid2, Kid1, Kid2)).ShouldBeNull();

        ManifestSigningOptions.Problem(Options(Kid1)).ShouldNotBeNull().ShouldContain("Exports:Signing:PublishedKeys is empty");
        ManifestSigningOptions.Problem(Options(Kid2, Kid1)).ShouldNotBeNull().ShouldContain("is not among Exports:Signing:PublishedKeys");
        ManifestSigningOptions.Problem(Options(Kid1, Kid1, Kid1)).ShouldNotBeNull().ShouldContain("names export-signing-v1 twice");
        ManifestSigningOptions.Problem(Options(null, Kid1)).ShouldNotBeNull().ShouldContain("Exports:Signing:ActiveKey");
        foreach (var kid in new[] { "export-signing-v0", "export-signing-v01", "export-signing-v1000000000", "Export-Signing-v1", "signing-v1", "export-signing-v1 ", "" })
        {
            ManifestSigningOptions.Problem(Options(kid, kid)).ShouldNotBeNull(kid).ShouldContain("Exports:Signing:PublishedKeys:0 is not a kid", Case.Sensitive, kid);
            ManifestSigningOptions.Problem(Options(kid, Kid1)).ShouldNotBeNull(kid).ShouldContain("Exports:Signing:ActiveKey is not a kid", Case.Sensitive, kid);
        }

        Should.Throw<ArgumentException>(() => new LocalManifestKeys(Options(Kid2, Kid1)));
    }

    [Fact]
    public async Task The_names_of_the_keys_come_from_the_configuration_and_wrong_ones_stop_the_host_at_its_start()
    {
        using (var host = Host(Environments.Production, ("Exports:Signing:ActiveKey", Kid2), ("Exports:Signing:PublishedKeys:0", Kid2), ("Exports:Signing:PublishedKeys:1", Kid1)))
        {
            var options = host.Services.GetRequiredService<IOptions<ManifestSigningOptions>>().Value;
            options.ActiveKey.ShouldBe(Kid2);
            options.PublishedKeys.ShouldBe([Kid2, Kid1]);
            host.Services.GetRequiredService<IManifestKeySet>().ShouldBeOfType<KeyVaultManifestKeys>().PublishedKids.ShouldBe([Kid1, Kid2]);
        }

        (string, string)[][] wrong =
        [
            [],
            [("Exports:Signing:ActiveKey", Kid1)],
            [("Exports:Signing:ActiveKey", Kid2), ("Exports:Signing:PublishedKeys:0", Kid1)],
            [("Exports:Signing:ActiveKey", "export-signing-1"), ("Exports:Signing:PublishedKeys:0", "export-signing-1")],
        ];
        foreach (var settings in wrong)
        {
            using var host = Host(Environments.Production, settings);
            (await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync(Cancellation))).Message.ShouldContain("Exports:Signing:");
        }
    }

    [Fact]
    public void SEC_054_outside_Development_the_keys_live_in_Key_Vault_or_the_host_does_not_start()
    {
        ManifestSigningServiceCollectionExtensions.SigningVault(Configuration(), Environment(Environments.Development)).ShouldBeNull("local keys");
        ManifestSigningServiceCollectionExtensions.SigningVault(Configuration(("Exports:Signing:KeyVaultUri", KeyVaultUri)), Environment(Environments.Production))
            .ShouldBe(new Uri(KeyVaultUri));
        ManifestSigningServiceCollectionExtensions.SigningVault(Configuration(("Exports:Signing:KeyVaultUri", KeyVaultUri)), Environment(Environments.Development))
            .ShouldBe(new Uri(KeyVaultUri), "a developer may sign with a real vault");

        foreach (var environment in new[] { Environments.Production, Environments.Staging, "Test", "Testing" })
        {
            Should.Throw<InvalidOperationException>(() => ManifestSigningServiceCollectionExtensions.SigningVault(Configuration(), Environment(environment)), environment)
                .Message.ShouldContain("Exports:Signing:KeyVaultUri is not configured");
            Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJornadaManifestSigning(Configuration(), Environment(environment)), environment);
        }

        // The vault of the KEKs does not stand in for it: each setting is read on its own.
        Should.Throw<InvalidOperationException>(() => ManifestSigningServiceCollectionExtensions.SigningVault(
            Configuration(("Encryption:KeyVaultUri", KeyVaultUri)), Environment(Environments.Production)));
        foreach (var uri in new[] { "http://kv-jornada-dev.vault.azure.net/", "https://kv-jornada-dev.vault.azure.net/keys/export-signing-v1", "kv-jornada-dev", "https://u:p@kv.vault.azure.net/", "https://kv.vault.azure.net/?x=1" })
        {
            Should.Throw<InvalidOperationException>(() => ManifestSigningServiceCollectionExtensions.SigningVault(Configuration(("Exports:Signing:KeyVaultUri", uri)), Environment(Environments.Development)), uri)
                .Message.ShouldContain("Exports:Signing:KeyVaultUri must be the https URI of a Key Vault");
        }
    }

    [Fact]
    public async Task Development_signs_with_local_keys_named_export_signing_v1_and_only_the_host_that_signs_gets_the_signer()
    {
        using var development = Host(Environments.Development);
        var published = development.Services.GetRequiredService<IManifestKeySet>().ShouldBeOfType<LocalManifestKeys>();
        published.ActiveKid.ShouldBe(Kid1);
        published.PublishedKids.ShouldBe([Kid1]);
        development.Services.GetService<IManifestSigner>().ShouldBeNull("the API publishes the keys and never signs");

        var configuration = Configuration();
        var services = new ServiceCollection().AddSingleton(configuration);
        services.AddJornadaManifestSigning(configuration, Environment(Environments.Development));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var signer = provider.GetRequiredService<IManifestSigner>();
        signer.ShouldBeSameAs(provider.GetRequiredService<IManifestKeySet>(), "what signs and what is published are the same keys");
        var signature = await signer.SignAsync(Manifest, Cancellation);
        ManifestSignatureV1.Verify(signature, Manifest, await provider.GetRequiredService<IManifestKeySet>().GetAsync(Cancellation)).IsValid.ShouldBeTrue();

        // Names configured in Development are taken as they are.
        using var configured = Host(Environments.Development, ("Exports:Signing:ActiveKey", Kid2), ("Exports:Signing:PublishedKeys:0", Kid2));
        configured.Services.GetRequiredService<IManifestKeySet>().ShouldBeOfType<LocalManifestKeys>().ActiveKid.ShouldBe(Kid2);

        // Outside Development, with the vault, the keys are those of Key Vault (nothing is read from it until the first use).
        using var production = Host(
            Environments.Production, ("Exports:Signing:KeyVaultUri", KeyVaultUri), ("Exports:Signing:ActiveKey", Kid1), ("Exports:Signing:PublishedKeys:0", Kid1));
        production.Services.GetRequiredService<IManifestKeySet>().ShouldBeOfType<KeyVaultManifestKeys>();
    }

    private static ManifestSigningOptions Options(string? active, params string[] published)
    {
        var options = new ManifestSigningOptions { ActiveKey = active };
        foreach (var kid in published)
        {
            options.PublishedKeys.Add(kid);
        }

        return options;
    }

    /// <summary>A host with only the keys of the signature registered: with the vault configured outside Development unless the settings say otherwise.</summary>
    private static IHost Host(string environment, params (string Key, string Value)[] settings)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environment });
        var withVault = environment == Environments.Development || settings.Any(static setting => setting.Key == "Exports:Signing:KeyVaultUri")
            ? settings
            : [("Exports:Signing:KeyVaultUri", KeyVaultUri), .. settings];
        builder.Configuration.AddInMemoryCollection(withVault.Select(static setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)));
        builder.Services.AddJornadaManifestKeys(builder.Configuration, builder.Environment);
        return builder.Build();
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(static value => new KeyValuePair<string, string?>(value.Key, value.Value))).Build();

    private static HostingEnvironment Environment(string name) => new() { EnvironmentName = name };

    /// <summary>A signature r || s of P-256 in DER (the form of OpenSSL), which ES256 does not accept.</summary>
    /// <remarks>
    /// DER writes an integer in its fewest bytes, and <see cref="AsnWriter"/> refuses a leading <c>0x00</c> that the value does not need: about one
    /// signature in 256 has an r or an s that starts with one, so each half goes without its leading zeros.
    /// </remarks>
    private static byte[] DerOf(byte[] signature)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteIntegerUnsigned(Minimal(signature.AsSpan(0, 32)));
            writer.WriteIntegerUnsigned(Minimal(signature.AsSpan(32, 32)));
        }

        return writer.Encode();

        static ReadOnlySpan<byte> Minimal(ReadOnlySpan<byte> half) => half.TrimStart((byte)0) is { IsEmpty: false } trimmed ? trimmed : half[^1..];
    }

    /// <summary>
    /// The keys of a Key Vault in memory, behind the clients of the SDK: each version of a key is an EC P-256 key (or the public key given), and the client
    /// of a version signs with it as the vault does (ES256 over the digest, r || s). It counts the reads of keys and records every signature asked.
    /// </summary>
    private sealed class MemoryVault : KeyClient, IDisposable
    {
        private readonly Dictionary<string, List<(string Version, ECDsa? Private, JsonWebKey Public, bool Exportable)>> _keys = new(StringComparer.Ordinal);
        private int _reads;

        public static Uri Uri { get; } = new(KeyVaultUri);

        public int Reads => _reads;

        public List<(Uri KeyId, SignatureAlgorithm Algorithm, byte[] Digest)> Signatures { get; } = [];

        /// <summary>Changes what the vault answers to a signature, from the digest and the real signature.</summary>
        public Func<byte[], byte[], byte[]>? Tamper { get; set; }

        public Func<Uri, CryptographyClient> Client => keyId => new VersionClient(this, keyId);

        /// <summary>Creates a new version of the key <paramref name="name"/>: a new P-256 key, or the given public key that signs nothing.</summary>
        public string Create(string name, JsonWebKey? publicKey = null, bool exportable = false)
        {
            var version = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            var key = publicKey is null ? ECDsa.Create(ECCurve.NamedCurves.nistP256) : null;
            if (!_keys.TryGetValue(name, out var versions))
            {
                _keys[name] = versions = [];
            }

            versions.Add((version, key, publicKey ?? new JsonWebKey(key!, includePrivateParameters: false), exportable));
            return version;
        }

        public JsonWebKey PublicKey(string name) => _keys[name][^1].Public;

        /// <summary>When set, each read of a key waits for it: the test sees which reads overlap.</summary>
        public TaskCompletionSource? Gate { get; set; }

        public override async Task<Response<KeyVaultKey>> GetKeyAsync(string name, string? version = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reads);
            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (!_keys.TryGetValue(name, out var versions))
            {
                throw new RequestFailedException(404, "KeyNotFound");
            }

            var (current, _, key, exportable) = version is null ? versions[^1] : versions.Single(entry => entry.Version == version);
            var properties = KeyModelFactory.KeyProperties(new Uri(Uri, $"keys/{name}/{current}"), Uri, name, current, managed: false, null, null, "Recoverable+Purgeable", 90);
            properties.Exportable = exportable;
            return Response.FromValue(KeyModelFactory.KeyVaultKey(properties, key), new StubResponse());
        }

        public override AsyncPageable<KeyProperties> GetPropertiesOfKeyVersionsAsync(string name, CancellationToken cancellationToken = default)
        {
            var versions = _keys.TryGetValue(name, out var found) ? found : [];
            var page = Page<KeyProperties>.FromValues(
                [.. versions.Select(entry => KeyModelFactory.KeyProperties(new Uri(Uri, $"keys/{name}/{entry.Version}"), Uri, name, entry.Version, false, null, null, "Recoverable+Purgeable", 90))],
                continuationToken: null,
                new StubResponse());
            return AsyncPageable<KeyProperties>.FromPages([page]);
        }

        public void Dispose()
        {
            foreach (var key in _keys.Values.SelectMany(static versions => versions).Select(static entry => entry.Private))
            {
                key?.Dispose();
            }
        }

        private byte[] Sign(Uri keyId, SignatureAlgorithm algorithm, byte[] digest)
        {
            Signatures.Add((keyId, algorithm, digest));
            var identifier = new KeyVaultKeyIdentifier(keyId);
            var key = _keys[identifier.Name].Single(entry => entry.Version == identifier.Version).Private
                ?? throw new RequestFailedException(400, "This key cannot sign.");
            var signature = key.SignHash(digest, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return Tamper is { } tamper ? tamper(digest, signature) : signature;
        }

        /// <summary>The client of the operations on one version of a key.</summary>
        private sealed class VersionClient(MemoryVault vault, Uri keyId) : CryptographyClient
        {
            public override Task<SignResult> SignAsync(SignatureAlgorithm algorithm, byte[] digest, CancellationToken cancellationToken = default) =>
                Task.FromResult(CryptographyModelFactory.SignResult(keyId.AbsoluteUri, vault.Sign(keyId, algorithm, digest), algorithm));
        }
    }

    /// <summary>The raw answer of a call to the vault in memory: nothing reads it.</summary>
    private sealed class StubResponse : Response
    {
        public override int Status => 200;

        public override string ReasonPhrase => "OK";

        public override Stream? ContentStream { get; set; }

        public override string ClientRequestId { get; set; } = string.Empty;

        public override void Dispose()
        {
        }

        protected override bool ContainsHeader(string name) => false;

        protected override IEnumerable<HttpHeader> EnumerateHeaders() => [];

        protected override bool TryGetHeader(string name, [NotNullWhen(true)] out string? value)
        {
            value = null;
            return false;
        }

        protected override bool TryGetHeaderValues(string name, [NotNullWhen(true)] out IEnumerable<string>? values)
        {
            values = null;
            return false;
        }
    }
}
