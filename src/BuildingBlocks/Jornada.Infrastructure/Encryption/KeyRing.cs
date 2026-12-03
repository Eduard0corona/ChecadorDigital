using System.Collections.Concurrent;
using System.Security.Cryptography;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Infrastructure.Encryption;

/// <summary>The data keys of each tenant in the clear, only in memory (06 ENT-TenantDataKey: "inserción por IKeyRing").</summary>
internal interface IKeyRing
{
    /// <summary>The key that new values use: the one of the current calendar year in UTC, created the first time the year needs it.</summary>
    Task<DataKey> CurrentAsync(TenantId tenant, CancellationToken cancellationToken);

    /// <summary>The key that an encrypted value names; a <see cref="CryptographicException"/> when the tenant has no such key.</summary>
    Task<DataKey> FindAsync(TenantId tenant, short keyYear, short keyVersion, CancellationToken cancellationToken);

    /// <summary>The key of the blind indexes (year 0, 06 §6): it does not rotate with the year, so a search keeps finding what an older year indexed.</summary>
    Task<DataKey> IndexKeyAsync(TenantId tenant, CancellationToken cancellationToken);
}

/// <summary>A data key in the clear, with the year and version that every value it encrypts carries.</summary>
/// <param name="Year">The year (0 for the index key).</param>
/// <param name="Version">The version within the year.</param>
/// <param name="Key">The 32 bytes of AES-256.</param>
internal sealed record DataKey(short Year, short Version, byte[] Key);

/// <summary>
/// Reads the data keys of <see cref="ITenantDataKeyStore"/>, unwraps them with the KEK of the tenant and keeps them in memory for an hour (ADR-004), so Key
/// Vault is called once per key, instance and hour. The first value of a year creates its key: a new random DEK, wrapped, proven to unwrap and committed by
/// the store on its own connection before any value uses it; when another instance commits the same year first, its key wins and this one is discarded.
/// </summary>
/// <remarks>
/// The keys in the cache are never zeroed when they expire: a value being encrypted at that moment could otherwise use a zeroed key, and what it wrote would
/// be lost. They stay in the memory of the process, as every key in use does; the expired ones are dropped from the cache at most every
/// <see cref="CacheLifetime"/>.
/// </remarks>
internal sealed class KeyRing(ITenantDataKeyStore store, IKeyEncryptionKeys keyEncryptionKeys, IClock clock) : IKeyRing
{
    /// <summary>The algorithm of the values (06 ENT-TenantDataKey).</summary>
    public const string Algorithm = "A256GCM";

    /// <summary>The year of the key of the blind indexes (06 §6).</summary>
    public const short IndexKeyYear = 0;

    /// <summary>The version of the first key of a year.</summary>
    public const short FirstVersion = 1;

    /// <summary>The size of a data key: AES-256.</summary>
    public const int KeySize = 32;

    /// <summary>How long a key in the clear stays in the cache (ADR-004: 1 h).</summary>
    public static readonly Duration CacheLifetime = Duration.FromHours(1);

    private readonly ConcurrentDictionary<(TenantId Tenant, short Year, short Version), Cached> _keys = new();
    private readonly ConcurrentDictionary<(TenantId Tenant, short Year), Cached> _current = new();
    private long _nextSweepTicks;

    /// <inheritdoc />
    public Task<DataKey> CurrentAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var year = clock.GetCurrentInstant().InUtc().Year;
        return CurrentOfYearAsync(tenant, checked((short)year), cancellationToken);
    }

    /// <inheritdoc />
    public Task<DataKey> IndexKeyAsync(TenantId tenant, CancellationToken cancellationToken) => CurrentOfYearAsync(tenant, IndexKeyYear, cancellationToken);

    /// <inheritdoc />
    public async Task<DataKey> FindAsync(TenantId tenant, short keyYear, short keyVersion, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        if (_keys.TryGetValue((tenant, keyYear, keyVersion), out var cached) && cached.ExpiresAt > now)
        {
            return cached.Key;
        }

        var record = await store.FindAsync(tenant, keyYear, keyVersion, cancellationToken).ConfigureAwait(false)
            ?? throw new CryptographicException($"The tenant has no data key {keyYear}/{keyVersion}: the value cannot be decrypted.");
        return await KeyOfAsync(tenant, record, now, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DataKey> CurrentOfYearAsync(TenantId tenant, short year, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        if (_current.TryGetValue((tenant, year), out var cached) && cached.ExpiresAt > now)
        {
            return cached.Key;
        }

        var key = await store.FindCurrentAsync(tenant, year, cancellationToken).ConfigureAwait(false) is { } record
            ? await KeyOfAsync(tenant, record, now, cancellationToken).ConfigureAwait(false)
            : await CreateAsync(tenant, year, now, cancellationToken).ConfigureAwait(false);
        _current[(tenant, year)] = new Cached(key, now + CacheLifetime);
        return key;
    }

    private async Task<DataKey> CreateAsync(TenantId tenant, short year, Instant now, CancellationToken cancellationToken)
    {
        var dataKey = RandomNumberGenerator.GetBytes(KeySize);
        var wrapped = await keyEncryptionKeys.WrapAsync(tenant, dataKey, cancellationToken).ConfigureAwait(false);

        // A key whose wrapped form does not unwrap would lose every value it encrypts once it leaves the cache: prove it before storing it.
        var unwrapped = await keyEncryptionKeys.UnwrapAsync(tenant, wrapped, cancellationToken).ConfigureAwait(false);
        var sameKey = CryptographicOperations.FixedTimeEquals(unwrapped, dataKey);
        CryptographicOperations.ZeroMemory(unwrapped);
        if (!sameKey)
        {
            CryptographicOperations.ZeroMemory(dataKey);
            throw new CryptographicException("The KEK of the tenant did not unwrap the data key it had just wrapped: nothing was stored.");
        }

        var record = new TenantDataKeyRecord(year, FirstVersion, wrapped.Key, wrapped.KekVersion, Algorithm);
        if (await store.TryAddAsync(tenant, record, cancellationToken).ConfigureAwait(false))
        {
            return Remember(tenant, new DataKey(year, FirstVersion, dataKey), now);
        }

        // Another instance stored the key of this year first: every value uses that one.
        CryptographicOperations.ZeroMemory(dataKey);
        var winner = await store.FindCurrentAsync(tenant, year, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException(
                $"The data key {year}/{FirstVersion} of the tenant exists but is retired, and the rotation of data keys within a year is not implemented yet.");
        return await KeyOfAsync(tenant, winner, now, cancellationToken).ConfigureAwait(false);
    }

    // The key of a stored record: from the cache when a value already needed it within the hour, unwrapped by the KEK otherwise.
    private async Task<DataKey> KeyOfAsync(TenantId tenant, TenantDataKeyRecord record, Instant now, CancellationToken cancellationToken)
    {
        if (_keys.TryGetValue((tenant, record.KeyYear, record.KeyVersion), out var cached) && cached.ExpiresAt > now)
        {
            return cached.Key;
        }

        if (!string.Equals(record.Algorithm, Algorithm, StringComparison.Ordinal))
        {
            throw new CryptographicException($"The data key {record.KeyYear}/{record.KeyVersion} of the tenant is for {record.Algorithm}, not {Algorithm}.");
        }

        var key = await keyEncryptionKeys.UnwrapAsync(tenant, new WrappedDataKey(record.WrappedDek, record.KekKeyVersion), cancellationToken).ConfigureAwait(false);
        if (key.Length != KeySize)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new CryptographicException($"The data key {record.KeyYear}/{record.KeyVersion} of the tenant is not {KeySize} bytes long.");
        }

        return Remember(tenant, new DataKey(record.KeyYear, record.KeyVersion, key), now);
    }

    private DataKey Remember(TenantId tenant, DataKey key, Instant now)
    {
        _keys[(tenant, key.Year, key.Version)] = new Cached(key, now + CacheLifetime);
        Sweep(now);
        return key;
    }

    private void Sweep(Instant now)
    {
        var next = Interlocked.Read(ref _nextSweepTicks);
        if (now.ToUnixTimeTicks() < next || Interlocked.CompareExchange(ref _nextSweepTicks, (now + CacheLifetime).ToUnixTimeTicks(), next) != next)
        {
            return;
        }

        foreach (var entry in _keys.Where(entry => entry.Value.ExpiresAt <= now))
        {
            _keys.TryRemove(entry);
        }

        foreach (var entry in _current.Where(entry => entry.Value.ExpiresAt <= now))
        {
            _current.TryRemove(entry);
        }
    }

    private sealed record Cached(DataKey Key, Instant ExpiresAt);
}
