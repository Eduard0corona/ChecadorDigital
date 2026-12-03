using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// Where the wrapped data keys of each tenant live (06 ENT-TenantDataKey, <c>compl.TenantDataKey</c>): the Compliance module owns the table and implements
/// this store. Only the key ring calls it. Every call works in its own connection, outside the unit of work of the scope: a data key is committed before any
/// value uses it, so a command that rolls back never takes with it the key of the values another one wrote.
/// </summary>
public interface ITenantDataKeyStore
{
    /// <summary>The key of a year that new values use: its highest version not retired, or null when the year has none yet.</summary>
    /// <param name="tenant">The tenant (the one of the scope).</param>
    /// <param name="keyYear">The year of the key (0 for the index key).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<TenantDataKeyRecord?> FindCurrentAsync(TenantId tenant, short keyYear, CancellationToken cancellationToken);

    /// <summary>One key by its year and version, retired or not: the one an encrypted value names.</summary>
    /// <param name="tenant">The tenant (the one of the scope).</param>
    /// <param name="keyYear">The year of the key.</param>
    /// <param name="keyVersion">Its version.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<TenantDataKeyRecord?> FindAsync(TenantId tenant, short keyYear, short keyVersion, CancellationToken cancellationToken);

    /// <summary>Adds a new key and commits it; false when that year and version already exist (another instance created it first).</summary>
    /// <param name="tenant">The tenant (the one of the scope).</param>
    /// <param name="key">The key, wrapped.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task<bool> TryAddAsync(TenantId tenant, TenantDataKeyRecord key, CancellationToken cancellationToken);
}

/// <summary>A data key as it is stored: wrapped by the KEK of the tenant, never in the clear.</summary>
/// <param name="KeyYear">The calendar year of the values it encrypts, or 0 for the key of the blind indexes.</param>
/// <param name="KeyVersion">Its version within the year, from 1.</param>
/// <param name="WrappedDek">The 32 bytes of the key wrapped with the KEK (RSA-OAEP-256).</param>
/// <param name="KekKeyVersion">The version of the KEK that wrapped it.</param>
/// <param name="Algorithm">The algorithm of the values (<c>A256GCM</c>).</param>
public sealed record TenantDataKeyRecord(short KeyYear, short KeyVersion, byte[] WrappedDek, string KekKeyVersion, string Algorithm);
