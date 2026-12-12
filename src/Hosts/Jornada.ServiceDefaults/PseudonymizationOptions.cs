namespace Jornada.ServiceDefaults;

/// <summary>
/// Configuration of the HMAC pseudonymization of identifiers in telemetry (05 §16, PRV-002), bound from
/// <c>Telemetry:Pseudonymization</c>. The key never lives in the repository: development and tests get an ephemeral
/// in-memory key; production reads it from Key Vault through configuration (BLK-F0-008/009).
/// </summary>
public sealed class PseudonymizationOptions
{
    /// <summary>Configuration section that binds this type.</summary>
    public const string SectionName = "Telemetry:Pseudonymization";

    /// <summary>
    /// HMAC key in base 64 (at least 32 bytes once decoded). Required outside Development/Test; there it falls closed.
    /// </summary>
    public string? Key { get; set; }

    /// <summary>
    /// Identifier of the key, appended to every pseudonym so values produced by different keys are never correlated.
    /// Must be changed together with <see cref="Key"/> on every rotation. Required whenever a key is configured.
    /// </summary>
    public int? KeyId { get; set; }

    /// <summary>True when the key was generated in memory for this process (Development/Test only); never bound from configuration.</summary>
    internal bool IsEphemeral { get; set; }
}
