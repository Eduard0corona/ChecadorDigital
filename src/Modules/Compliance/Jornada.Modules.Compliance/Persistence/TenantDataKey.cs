using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.TenantDataKey</c> (06 ENT-TenantDataKey, ADR-004): a data key of the tenant for one year, wrapped by its KEK; never in the clear.
/// Append-only: the app only reads it and adds it through <c>IKeyRing</c> (<c>DENY UPDATE, DELETE</c> and the trigger); no column ever changes and a key is
/// never deleted while a value may name it. Re-wrapping a key with a new version of the KEK and retiring it (<see cref="RetiredAtUtc"/>) belong to a job
/// with its own permission, never to an <c>UPDATE</c> of the app.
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
