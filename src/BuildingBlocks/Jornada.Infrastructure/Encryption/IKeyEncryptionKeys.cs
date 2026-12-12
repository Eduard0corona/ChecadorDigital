using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Encryption;

/// <summary>The key-encryption key (KEK) of each tenant (ADR-004): it wraps and unwraps the data keys and never leaves where it lives.</summary>
internal interface IKeyEncryptionKeys
{
    /// <summary>Wraps a data key with the current version of the KEK of the tenant.</summary>
    Task<WrappedDataKey> WrapAsync(TenantId tenant, byte[] dataKey, CancellationToken cancellationToken);

    /// <summary>Unwraps a data key with the version of the KEK that wrapped it.</summary>
    Task<byte[]> UnwrapAsync(TenantId tenant, WrappedDataKey wrapped, CancellationToken cancellationToken);
}

/// <summary>A data key wrapped by a KEK, with the version of the KEK that unwraps it.</summary>
/// <param name="Key">The wrapped bytes.</param>
/// <param name="KekVersion">The version of the KEK.</param>
internal sealed record WrappedDataKey(byte[] Key, string KekVersion);
