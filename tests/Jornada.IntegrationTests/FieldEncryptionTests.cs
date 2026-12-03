using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Azure.Core;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The envelope encryption of the sensitive columns (ADR-004, 06 §6, SEC-034) without a database: the format and the AAD of every value, the refusal of any
/// value moved or changed, the key of each year, the blind indexes and where the KEK lives. The store of the data keys is in memory here;
/// <see cref="TenantDataKeyStoreTests"/> covers <c>compl.TenantDataKey</c> in SQL.
/// </summary>
public sealed class FieldEncryptionTests
{
    private static readonly EncryptedColumn Curp = new("org", "Employee", "CurpCipher");

    private static readonly EncryptedColumn CurpIndex = new("org", "Employee", "CurpBlindIndex");

    private static readonly Instant MidYear = Instant.FromUtc(2026, 6, 15, 12, 0);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_value_carries_the_format_of_06_and_comes_back_only_from_its_own_place()
    {
        var keys = new Keys(MidYear);
        var row = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);

        var value = await keys.Encryptor.EncryptAsync(Curp, row, "GOMC800101HDFRRR09", Cancellation);
        value.Length.ShouldBe(FieldEncryptor.HeaderSize + FieldEncryptor.NonceSize + 18 + FieldEncryptor.TagSize);
        value[0].ShouldBe((byte)0x01, "the version of the format");
        BinaryPrimitives.ReadUInt16BigEndian(value.AsSpan(1, 2)).ShouldBe((ushort)2026, "the year of the key, big endian");
        BinaryPrimitives.ReadUInt16BigEndian(value.AsSpan(3, 2)).ShouldBe((ushort)1, "the version of the key");
        (await keys.Encryptor.DecryptAsync(Curp, row, value, Cancellation)).ShouldBe("GOMC800101HDFRRR09");
        (await keys.Encryptor.EncryptAsync(Curp, row, "GOMC800101HDFRRR09", Cancellation)).ShouldNotBe(value, "a random nonce for every value");

        // The AAD binds the value to its tenant, table, column and row (06 §6): copied anywhere else, it does not decrypt.
        await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, Guid.CreateVersion7(), value, Cancellation));
        await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(new EncryptedColumn("org", "Employee", "RfcCipher"), row, value, Cancellation));
        await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(new EncryptedColumn("org", "Kiosk", "CurpCipher"), row, value, Cancellation));
        await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(new EncryptedColumn("req", "Employee", "CurpCipher"), row, value, Cancellation));
        FieldEncryptor.Aad(TestDatabase.TenantA, Curp, row).ShouldBe(Encoding.UTF8.GetBytes($"0199a000-0000-7000-8000-00000000000a|org.Employee|CurpCipher|{row:D}"));
    }

    [Fact]
    public async Task Another_tenant_never_decrypts_a_value_not_even_with_a_copy_of_the_wrapped_key()
    {
        var keys = new Keys(MidYear);
        var row = Guid.CreateVersion7();
        byte[] value;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            value = await keys.Encryptor.EncryptAsync(Curp, row, "GOMC800101HDFRRR09", Cancellation);
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            (await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, row, value, Cancellation))).Message.ShouldContain("no data key");

            // The wrapped key of tenant A copied to tenant B: the KEK of B does not unwrap it.
            var copied = keys.Store.Keys.Single(entry => entry.Tenant == TestDatabase.TenantA).Key;
            (await keys.Store.TryAddAsync(TestDatabase.TenantB, copied, Cancellation)).ShouldBeTrue();
            await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, row, value, Cancellation));
        }
    }

    [Fact]
    public async Task Any_change_to_the_bytes_of_a_value_is_refused()
    {
        var keys = new Keys(MidYear);
        var row = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        var value = await keys.Encryptor.EncryptAsync(Curp, row, "GOMC800101HDFRRR09", Cancellation);

        // Every byte: the version, the year and version of the key, the nonce, the ciphertext and the tag.
        for (var index = 0; index < value.Length; index++)
        {
            var changed = (byte[])value.Clone();
            changed[index] ^= 0x01;
            await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, row, changed, Cancellation), $"byte {index}");
        }

        await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, row, value[..^1], Cancellation));
        await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, row, value[..20], Cancellation));
        await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, row, [], Cancellation));
    }

    [Fact]
    public async Task The_new_year_takes_a_new_key_and_the_values_of_the_old_one_keep_reading()
    {
        var keys = new Keys(Instant.FromUtc(2026, 12, 31, 23, 59, 59));
        var row = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        var old = await keys.Encryptor.EncryptAsync(Curp, row, "old", Cancellation);

        // SUPUESTO: the year of the key is the calendar year in UTC. 02:00 UTC of January 1st is still December 31st, 20:00, in Mexico City.
        keys.Clock.Now = Instant.FromUtc(2027, 1, 1, 2, 0);
        var @new = await keys.Encryptor.EncryptAsync(Curp, row, "new", Cancellation);

        BinaryPrimitives.ReadUInt16BigEndian(old.AsSpan(1, 2)).ShouldBe((ushort)2026);
        BinaryPrimitives.ReadUInt16BigEndian(@new.AsSpan(1, 2)).ShouldBe((ushort)2027);
        (await keys.Encryptor.DecryptAsync(Curp, row, old, Cancellation)).ShouldBe("old");
        (await keys.Encryptor.DecryptAsync(Curp, row, @new, Cancellation)).ShouldBe("new");
        keys.Store.Keys.Select(static entry => (entry.Key.KeyYear, entry.Key.KeyVersion)).Order().ToList().ShouldBe(new (short, short)[] { (2026, 1), (2027, 1) });
    }

    [Fact]
    public async Task The_key_ring_unwraps_each_key_once_an_hour()
    {
        var keys = new Keys(MidYear);
        var row = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        var values = new List<byte[]>();
        for (var i = 0; i < 3; i++)
        {
            values.Add(await keys.Encryptor.EncryptAsync(Curp, row, $"value {i}", Cancellation));
        }

        foreach (var value in values)
        {
            await keys.Encryptor.DecryptAsync(Curp, row, value, Cancellation);
        }

        keys.Kek.Wraps.ShouldBe(1, "the key of the year is created once");
        keys.Kek.Unwraps.ShouldBe(1, "the new key is proven to unwrap before it is stored, and then served from memory");

        keys.Clock.Now += KeyRing.CacheLifetime + Duration.FromSeconds(1);
        (await keys.Encryptor.DecryptAsync(Curp, row, values[0], Cancellation)).ShouldBe("value 0");
        await keys.Encryptor.EncryptAsync(Curp, row, "later", Cancellation);
        keys.Kek.Unwraps.ShouldBe(2, "after an hour the key is unwrapped again, once");
        keys.Kek.Wraps.ShouldBe(1);
    }

    [Fact]
    public async Task Two_instances_that_create_the_key_of_a_year_at_once_both_use_the_one_stored_first()
    {
        var clock = new MutableClock(MidYear);
        var kek = new CountingKeys(new LocalKeyEncryptionKeys());
        var store = new MemoryDataKeyStore();
        var first = new FieldEncryptor(new KeyRing(store, kek, clock), new AmbientTenantContext());
        var second = new FieldEncryptor(new KeyRing(store, kek, clock), new AmbientTenantContext());
        var row = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);

        // The second instance stores its key while the first is about to store its own: the first loses the insert and uses the stored one.
        byte[]? ofSecond = null;
        store.BeforeFirstAdd = async () => ofSecond = await second.EncryptAsync(Curp, row, "second", Cancellation);
        var ofFirst = await first.EncryptAsync(Curp, row, "first", Cancellation);

        store.Keys.Count.ShouldBe(1, "one key for the year");
        (await second.DecryptAsync(Curp, row, ofFirst, Cancellation)).ShouldBe("first", "the first instance encrypted with the stored key");
        (await first.DecryptAsync(Curp, row, ofSecond.ShouldNotBeNull(), Cancellation)).ShouldBe("second");
    }

    [Fact]
    public async Task A_blind_index_finds_the_same_value_in_one_tenant_and_one_column_only()
    {
        var keys = new Keys(MidYear);
        byte[] curp, again, other, rfc;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            curp = await keys.Encryptor.BlindIndexAsync(CurpIndex, "GOMC800101HDFRRR09", Cancellation);
            again = await keys.Encryptor.BlindIndexAsync(CurpIndex, "GOMC800101HDFRRR09", Cancellation);
            other = await keys.Encryptor.BlindIndexAsync(CurpIndex, "GOMC800101HDFRRR08", Cancellation);
            rfc = await keys.Encryptor.BlindIndexAsync(new EncryptedColumn("org", "Employee", "RfcBlindIndex"), "GOMC800101HDFRRR09", Cancellation);

            // The index key is the one of year 0: it does not change with the year, so a search still finds what was indexed before.
            keys.Clock.Now = Instant.FromUtc(2031, 2, 1, 0, 0);
            (await keys.Encryptor.BlindIndexAsync(CurpIndex, "GOMC800101HDFRRR09", Cancellation)).ShouldBe(curp);
        }

        byte[] ofB;
        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            ofB = await keys.Encryptor.BlindIndexAsync(CurpIndex, "GOMC800101HDFRRR09", Cancellation);
        }

        curp.Length.ShouldBe(32);
        again.ShouldBe(curp);
        other.ShouldNotBe(curp);
        rfc.ShouldNotBe(curp, "another column derives another index key");
        ofB.ShouldNotBe(curp, "another tenant has another index key");
        keys.Store.Keys.Where(static entry => entry.Key.KeyYear == KeyRing.IndexKeyYear).Select(static entry => entry.Tenant.Value).Order().ToList()
            .ShouldBe([TestDatabase.TenantA.Value, TestDatabase.TenantB.Value]);
    }

    [Fact]
    public async Task The_index_key_never_decrypts_a_value()
    {
        var keys = new Keys(MidYear);
        var row = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        await keys.Encryptor.BlindIndexAsync(CurpIndex, "GOMC800101HDFRRR09", Cancellation);
        var value = await keys.Encryptor.EncryptAsync(Curp, row, "GOMC800101HDFRRR09", Cancellation);

        var namingTheIndexKey = (byte[])value.Clone();
        BinaryPrimitives.WriteUInt16BigEndian(namingTheIndexKey.AsSpan(1, 2), 0);
        (await Should.ThrowAsync<CryptographicException>(() => keys.Encryptor.DecryptAsync(Curp, row, namingTheIndexKey, Cancellation))).Message.ShouldContain("0/1");
    }

    [Fact]
    public async Task Without_a_tenant_nothing_is_encrypted_decrypted_or_indexed()
    {
        var keys = new Keys(MidYear);
        await Should.ThrowAsync<InvalidOperationException>(() => keys.Encryptor.EncryptAsync(Curp, Guid.CreateVersion7(), "x", Cancellation));
        await Should.ThrowAsync<InvalidOperationException>(() => keys.Encryptor.DecryptAsync(Curp, Guid.CreateVersion7(), new byte[40], Cancellation));
        await Should.ThrowAsync<InvalidOperationException>(() => keys.Encryptor.BlindIndexAsync(CurpIndex, "x", Cancellation));
        keys.Store.Keys.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("org", "Employee|x", "CurpCipher")]
    [InlineData("org.x", "Employee", "CurpCipher")]
    [InlineData("org", "Employee", "Curp Cipher")]
    [InlineData("org", "Employee", "")]
    [InlineData("1org", "Employee", "CurpCipher")]
    public void A_column_is_named_by_plain_identifiers(string schema, string table, string column) =>
        Should.Throw<ArgumentException>(() => new EncryptedColumn(schema, table, column));

    [Fact]
    public async Task A_local_KEK_unwraps_only_what_its_own_root_wrapped()
    {
        var root = RandomNumberGenerator.GetBytes(LocalKeyEncryptionKeys.RootKeySize);
        var one = new LocalKeyEncryptionKeys(root);
        var same = new LocalKeyEncryptionKeys(root);
        var other = new LocalKeyEncryptionKeys();
        var dataKey = RandomNumberGenerator.GetBytes(KeyRing.KeySize);

        var wrapped = await one.WrapAsync(TestDatabase.TenantA, dataKey, Cancellation);
        wrapped.KekVersion.ShouldStartWith(LocalKeyEncryptionKeys.VersionPrefix);
        wrapped.KekVersion.ShouldBe(same.Version);
        wrapped.Key.ShouldNotBe(dataKey);
        (await same.UnwrapAsync(TestDatabase.TenantA, wrapped, Cancellation)).ShouldBe(dataKey, "the same root key in another process");
        (await Should.ThrowAsync<CryptographicException>(() => other.UnwrapAsync(TestDatabase.TenantA, wrapped, Cancellation))).Message.ShouldContain("another root key");
        await Should.ThrowAsync<CryptographicException>(() => same.UnwrapAsync(TestDatabase.TenantB, wrapped, Cancellation));
        Should.Throw<ArgumentException>(() => new LocalKeyEncryptionKeys(new byte[16]));
    }

    [Fact]
    public void Outside_Development_the_KEK_lives_in_Key_Vault_or_the_host_does_not_start()
    {
        EncryptionServiceCollectionExtensions.KeyEncryptionKeys(Configuration(), Environment(Environments.Development)).ShouldBeOfType<LocalKeyEncryptionKeys>();
        EncryptionServiceCollectionExtensions.KeyEncryptionKeys(Configuration(("Encryption:KeyVaultUri", "https://kv-jornada-dev.vault.azure.net/")), Environment(Environments.Production))
            .ShouldBeOfType<KeyVaultKeyEncryptionKeys>();
        EncryptionServiceCollectionExtensions.KeyEncryptionKeys(
                Configuration(("Encryption:KeyVaultUri", "https://kv-jornada-dev.vault.azure.net/"), ("AZURE_CLIENT_ID", Guid.NewGuid().ToString())), Environment(Environments.Production))
            .ShouldBeOfType<KeyVaultKeyEncryptionKeys>();

        Should.Throw<InvalidOperationException>(() => EncryptionServiceCollectionExtensions.KeyEncryptionKeys(Configuration(), Environment(Environments.Production)))
            .Message.ShouldContain("Encryption:KeyVaultUri");
        Should.Throw<InvalidOperationException>(() => EncryptionServiceCollectionExtensions.KeyEncryptionKeys(Configuration(), Environment(Environments.Staging)));
        foreach (var uri in new[] { "http://kv-jornada-dev.vault.azure.net/", "https://kv-jornada-dev.vault.azure.net/keys/x", "kv-jornada-dev", "https://u:p@kv.vault.azure.net/" })
        {
            Should.Throw<InvalidOperationException>(() => EncryptionServiceCollectionExtensions.KeyEncryptionKeys(Configuration(("Encryption:KeyVaultUri", uri)), Environment(Environments.Development)), uri);
        }

        Should.Throw<InvalidOperationException>(() => EncryptionServiceCollectionExtensions.KeyEncryptionKeys(
            Configuration(("Encryption:LocalRootKey", Convert.ToBase64String(new byte[16]))), Environment(Environments.Development)));
        Should.Throw<InvalidOperationException>(() => EncryptionServiceCollectionExtensions.KeyEncryptionKeys(
            Configuration(("Encryption:LocalRootKey", "not base64!")), Environment(Environments.Development)));
    }

    [Fact]
    public async Task The_configured_local_root_key_survives_a_restart_of_the_host()
    {
        var configuration = Configuration(("Encryption:LocalRootKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
        var first = EncryptionServiceCollectionExtensions.KeyEncryptionKeys(configuration, Environment(Environments.Development));
        var second = EncryptionServiceCollectionExtensions.KeyEncryptionKeys(configuration, Environment(Environments.Development));
        var dataKey = RandomNumberGenerator.GetBytes(KeyRing.KeySize);

        var wrapped = await first.WrapAsync(TestDatabase.TenantA, dataKey, Cancellation);
        (await second.UnwrapAsync(TestDatabase.TenantA, wrapped, Cancellation)).ShouldBe(dataKey);
    }

    [Fact]
    public void The_registration_resolves_the_encryptor_over_the_store_of_the_module()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ITenantDataKeyStore>(new MemoryDataKeyStore());
        services.AddJornadaEncryption(Configuration(), Environment(Environments.Development));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        provider.GetRequiredService<IFieldEncryptor>().ShouldBeOfType<FieldEncryptor>();
    }

    [Fact]
    public async Task The_KEK_of_Key_Vault_is_named_by_its_tenant_and_a_stored_version_never_names_another_path()
    {
        KeyVaultKeyEncryptionKeys.KeyName(TestDatabase.TenantA).ShouldBe("tenant-0199a00000007000800000000000000a");
        var vault = new KeyVaultKeyEncryptionKeys(new Uri("https://kv-jornada-dev.vault.azure.net/"), new NoCredential());
        foreach (var version in new[] { "../../secrets/sql", "abc/def", "abc?api-version=1", string.Empty, new string('a', 65) })
        {
            await Should.ThrowAsync<CryptographicException>(() => vault.UnwrapAsync(TestDatabase.TenantA, new WrappedDataKey(new byte[384], version), Cancellation), version);
        }
    }

    [Fact]
    public async Task Each_tenant_wraps_and_unwraps_with_its_own_KEK_of_Key_Vault_at_the_version_the_vault_names()
    {
        const string Version = "0123456789abcdef0123456789abcdef";
        var vault = new Uri("https://kv-jornada-dev.vault.azure.net/");
        var clients = new List<VaultClient>();
        var keys = new KeyVaultKeyEncryptionKeys(vault, keyId =>
        {
            var client = new VaultClient(keyId, Version);
            clients.Add(client);
            return client;
        });

        var dataKey = RandomNumberGenerator.GetBytes(32);
        var wrappedA = await keys.WrapAsync(TestDatabase.TenantA, dataKey, Cancellation);
        var wrappedB = await keys.WrapAsync(TestDatabase.TenantB, dataKey, Cancellation);
        (await keys.UnwrapAsync(TestDatabase.TenantA, wrappedA, Cancellation)).ShouldBe(dataKey);
        (await keys.UnwrapAsync(TestDatabase.TenantB, wrappedB, Cancellation)).ShouldBe(dataKey);

        // Wrapping names the key without a version (the vault wraps with the current one and names it in the result); unwrapping names that version.
        // Each tenant its own key: destroying the KEK of one leaves the others readable (crypto-shredding, ADR-004).
        var nameA = KeyVaultKeyEncryptionKeys.KeyName(TestDatabase.TenantA);
        var nameB = KeyVaultKeyEncryptionKeys.KeyName(TestDatabase.TenantB);
        nameA.ShouldNotBe(nameB);
        clients.Select(static client => (client.Key.AbsoluteUri, client.Operation)).ShouldBe(
        [
            ($"https://kv-jornada-dev.vault.azure.net/keys/{nameA}", "wrap"),
            ($"https://kv-jornada-dev.vault.azure.net/keys/{nameB}", "wrap"),
            ($"https://kv-jornada-dev.vault.azure.net/keys/{nameA}/{Version}", "unwrap"),
            ($"https://kv-jornada-dev.vault.azure.net/keys/{nameB}/{Version}", "unwrap"),
        ]);
        wrappedA.KekVersion.ShouldBe(Version, "the version comes from the kid of the result");
        wrappedA.Key.ShouldNotBe(dataKey);

        // A result that does not name a version of the key is refused: the data key could not be unwrapped later.
        var unnamed = new KeyVaultKeyEncryptionKeys(vault, keyId => new VaultClient(keyId, version: null));
        await Should.ThrowAsync<CryptographicException>(() => unnamed.WrapAsync(TestDatabase.TenantA, dataKey, Cancellation));
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(static value => new KeyValuePair<string, string?>(value.Key, value.Value))).Build();

    private static HostingEnvironment Environment(string name) => new() { EnvironmentName = name };

    /// <summary>A clock that the test moves.</summary>
    internal sealed class MutableClock(Instant now) : IClock
    {
        public Instant Now { get; set; } = now;

        public Instant GetCurrentInstant() => Now;
    }

    /// <summary>The data keys of the tenants in memory, with a hook that runs once before the first insert (another instance that wins the race).</summary>
    internal sealed class MemoryDataKeyStore : ITenantDataKeyStore
    {
        private readonly ConcurrentDictionary<(TenantId Tenant, short Year, short Version), TenantDataKeyRecord> _keys = new();

        public Func<Task>? BeforeFirstAdd { get; set; }

        public IReadOnlyList<(TenantId Tenant, TenantDataKeyRecord Key)> Keys => [.. _keys.Select(static entry => (entry.Key.Tenant, entry.Value))];

        public Task<TenantDataKeyRecord?> FindCurrentAsync(TenantId tenant, short keyYear, CancellationToken cancellationToken) =>
            Task.FromResult(_keys.Where(entry => entry.Key.Tenant == tenant && entry.Key.Year == keyYear).OrderByDescending(static entry => entry.Key.Version)
                .Select(static entry => entry.Value).FirstOrDefault());

        public Task<TenantDataKeyRecord?> FindAsync(TenantId tenant, short keyYear, short keyVersion, CancellationToken cancellationToken) =>
            Task.FromResult(_keys.GetValueOrDefault((tenant, keyYear, keyVersion)));

        public async Task<bool> TryAddAsync(TenantId tenant, TenantDataKeyRecord key, CancellationToken cancellationToken)
        {
            if (BeforeFirstAdd is { } before)
            {
                BeforeFirstAdd = null;
                await before();
            }

            return _keys.TryAdd((tenant, key.KeyYear, key.KeyVersion), key);
        }
    }

    /// <summary>A KEK that counts the calls that would reach Key Vault.</summary>
    internal sealed class CountingKeys(IKeyEncryptionKeys inner) : IKeyEncryptionKeys
    {
        private int _wraps;
        private int _unwraps;

        public int Wraps => _wraps;

        public int Unwraps => _unwraps;

        public Task<WrappedDataKey> WrapAsync(TenantId tenant, byte[] dataKey, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _wraps);
            return inner.WrapAsync(tenant, dataKey, cancellationToken);
        }

        public Task<byte[]> UnwrapAsync(TenantId tenant, WrappedDataKey wrapped, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _unwraps);
            return inner.UnwrapAsync(tenant, wrapped, cancellationToken);
        }
    }

    /// <summary>The encryptor over a key ring with a local KEK, a store in memory and a clock of its own.</summary>
    private sealed class Keys
    {
        public Keys(Instant now)
        {
            Clock = new MutableClock(now);
            Kek = new CountingKeys(new LocalKeyEncryptionKeys());
            Encryptor = new FieldEncryptor(new KeyRing(Store, Kek, Clock), new AmbientTenantContext());
        }

        public MutableClock Clock { get; }

        public CountingKeys Kek { get; }

        public MemoryDataKeyStore Store { get; } = new();

        public FieldEncryptor Encryptor { get; }
    }

    /// <summary>A credential that is never asked for a token: the refusal comes before any call to the vault.</summary>
    /// <summary>
    /// The client of one key of the vault, without the vault: it records the key and the operation it is called for, "wraps" by XOR with a mask and names
    /// the version of the key in the result as Key Vault does (the <c>kid</c>), or names no version.
    /// </summary>
    private sealed class VaultClient(Uri keyId, string? version) : CryptographyClient
    {
        private const byte Mask = 0x5A;

        public Uri Key { get; } = keyId;

        public string? Operation { get; private set; }

        public override Task<WrapResult> WrapKeyAsync(KeyWrapAlgorithm algorithm, byte[] key, CancellationToken cancellationToken = default)
        {
            algorithm.ShouldBe(KeyWrapAlgorithm.RsaOaep256);
            Operation = "wrap";
            var kid = version is null ? Key.AbsoluteUri : $"{Key.AbsoluteUri}/{version}";
            return Task.FromResult(CryptographyModelFactory.WrapResult(kid, [.. key.Select(static value => (byte)(value ^ Mask))], algorithm));
        }

        public override Task<UnwrapResult> UnwrapKeyAsync(KeyWrapAlgorithm algorithm, byte[] encryptedKey, CancellationToken cancellationToken = default)
        {
            algorithm.ShouldBe(KeyWrapAlgorithm.RsaOaep256);
            Operation = "unwrap";
            return Task.FromResult(CryptographyModelFactory.UnwrapResult(Key.AbsoluteUri, [.. encryptedKey.Select(static value => (byte)(value ^ Mask))], algorithm));
        }
    }

    private sealed class NoCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No call to Key Vault was expected.");

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No call to Key Vault was expected.");
    }
}
