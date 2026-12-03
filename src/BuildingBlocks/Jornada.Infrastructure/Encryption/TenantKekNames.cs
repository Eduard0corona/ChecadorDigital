using System.Globalization;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// The name of the KEK of each tenant in Key Vault (ADR-004, 06 §6): <c>tenant-</c> and the id of the tenant in 32 hexadecimal digits (Key Vault accepts
/// letters, digits and hyphens). The tenant keeps it in <c>plat.Tenant.KekKeyName</c> (06 ENT-Tenant) from its onboarding (BLK-F1-002 part 2f), and
/// <see cref="KeyVaultKeyEncryptionKeys"/> wraps and unwraps with the key of that name.
/// </summary>
public static class TenantKekNames
{
    /// <summary>The prefix of the name.</summary>
    public const string Prefix = "tenant-";

    /// <summary>The name of the KEK of a tenant.</summary>
    public static string Of(TenantId tenant) => Prefix + tenant.Value.ToString("N", CultureInfo.InvariantCulture);
}
