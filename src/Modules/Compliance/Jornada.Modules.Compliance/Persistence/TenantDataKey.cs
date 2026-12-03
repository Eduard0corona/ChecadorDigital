using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.TenantDataKey</c> (06 ENT-TenantDataKey, ADR-004): a data key of the tenant for one year, wrapped by its KEK; never in the clear. Content
/// immutable: the annual rotation of the KEK re-wraps it (<see cref="WrappedDek"/> and <see cref="KekKeyVersion"/>) and a retired key stops encrypting new
/// values (<see cref="RetiredAtUtc"/>); year, version and algorithm never change, and a key is never deleted while a value may name it.
/// </summary>
internal sealed class TenantDataKey : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The calendar year (UTC) of the values it encrypts, or 0 for the key of the blind indexes.</summary>
    public short KeyYear { get; set; }

    /// <summary>Its version within the year, from 1.</summary>
    public short KeyVersion { get; set; }

    /// <summary>The key wrapped by the KEK (RSA-OAEP-256 in Key Vault: 384 bytes with RSA 3072).</summary>
    public byte[] WrappedDek { get; set; } = [];

    /// <summary>The version of the KEK that wrapped it.</summary>
    public string KekKeyVersion { get; set; } = string.Empty;

    /// <summary>The algorithm of the values: <c>A256GCM</c>.</summary>
    public string Algorithm { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>When it stopped encrypting new values; it still decrypts the values that name it.</summary>
    public DateTime? RetiredAtUtc { get; set; }
}
